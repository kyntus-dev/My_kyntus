using Conge.Application.Abstractions;
using Conge.Application.Commands.ModifierConge;
using Conge.Application.Contracts;
using Conge.Application.Services;
using Conge.Domain.Entities;
using Conge.Domain.Enums;
using Conge.Domain.Exceptions;
using Conge.Domain.Interfaces;
using Kyntus.Messaging.Contracts;
using MediatR;

namespace Conge.Application.Commands.ChangerStatutConge;

/// <summary>
/// v111 — voir <see cref="ChangerStatutCongeCommand"/>. Mêmes règles de solde que la validation et
/// l'annulation : seul le congé annuel touche le solde ; la réactivation refait les contrôles d'une
/// validation (mois interdits, quota de la cellule, chevauchement, solde suffisant).
/// Le planning suit par les messages existants : « refus » (absence retirée) et « validé » (absence posée).
/// </summary>
public sealed class ChangerStatutCongeHandler(
    IDemandeCongeRepository demandeRepo,
    ISoldeCongeRepository soldeRepo,
    IEmployeSnapshotRepository employeRepo,
    IUnitOfWork unitOfWork,
    ICongeEventPublisher publisher,
    CongeReglesService regles,
    CongeValidationFinalizer finalizer) : IRequestHandler<ChangerStatutCongeCommand, ChangerStatutCongeResult>
{
    /// <summary>Préfixes des motifs envoyés au Planning (titre de la notification de l'agent).</summary>
    public const string MotifSuspension = "Suspension";
    public const string MotifAConfirmer = "À confirmer";
    public const string MotifAnnulation = "Annulation après validation";

    public async Task<ChangerStatutCongeResult> Handle(ChangerStatutCongeCommand request, CancellationToken ct)
    {
        var demande = await demandeRepo.GetByIdAsync(request.DemandeId, ct)
            ?? throw new CongeNotFoundException(request.DemandeId);
        var avant = demande.Statut;
        if (request.NouveauStatut == avant)
            throw new InvalidOperationException("Le congé a déjà ce statut : rien à modifier.");

        var employe = await employeRepo.GetByEmployeIdAsync(demande.EmployeId, ct);
        var acteur = await employeRepo.GetByEmployeIdAsync(request.ActeurId, ct);
        var acteurRole = ModifierCongeHandler.NormaliserRole(request.ActeurRole ?? acteur?.Role);
        var acteurNom = acteur?.NomComplet;
        var annuel = demande.TypeConge == TypeConge.Annuel;
        double rendus = 0, decomptes = 0;

        switch (request.NouveauStatut)
        {
            case StatutDemande.Suspendue:
                demande.Suspendre(request.ActeurId, acteurNom, acteurRole, request.Commentaire);
                if (annuel) rendus = await RestituerAsync(demande, ct);
                break;

            case StatutDemande.Validee:
                demande.Reactiver(request.ActeurId, acteurNom, acteurRole, request.Commentaire);
                // Le congé reprend sa place : mêmes contrôles qu'à la validation (rien n'est enregistré sinon).
                await regles.AssertHorsPeriodeInterditeAsync(demande.DateDebut, demande.DateFin, employe, ct);
                if (employe is not null)
                    await regles.AssertQuotaForEmployeAsync(employe, demande.DateDebut, demande.DateFin, demande.Id, ct);
                var autres = await demandeRepo.GetByEmployeIdAsync(demande.EmployeId, ct);
                if (ModifierCongeHandler.ChevaucheAutreDemande(autres, demande))
                    throw new InvalidOperationException("Une autre demande de congé existe déjà sur cette période : réactivation impossible.");
                if (annuel)
                {
                    var solde = await finalizer.ResolveSoldeForDeductionAsync(demande, ct);
                    solde.DeduireSolde(demande.NombreJours);
                    soldeRepo.Update(solde);
                    decomptes = demande.NombreJours;
                }
                break;

            case StatutDemande.EnAttente:
            case StatutDemande.EnAttenteRh:
                demande.RemettreEnAttente(request.ActeurId, acteurNom, acteurRole, request.Commentaire);
                if (annuel && avant == StatutDemande.Validee) rendus = await RestituerAsync(demande, ct);
                break;

            case StatutDemande.Annulee:
                demande.AnnulerParResponsable(request.ActeurId, acteurNom, acteurRole, request.Commentaire);
                if (annuel && avant == StatutDemande.Validee) rendus = await RestituerAsync(demande, ct);
                break;

            default:
                throw new InvalidOperationException("Statut demandé non pris en charge : Validé, Suspendu, À confirmer plus tard ou Annulé.");
        }

        demandeRepo.Update(demande);
        await unitOfWork.SaveChangesAsync(ct);
        demande.ClearDomainEvents();

        // Planning et notification de l'agent, par les messages existants.
        if (demande.Statut == StatutDemande.Validee)
        {
            await publisher.PublishCongeValideAsync(
                demande.EmployeId, demande.Id, demande.DateDebut, demande.DateFin, demande.NombreJours,
                demande.TypeConge.ToString(), demande.TypeExceptionnel?.ToString(), request.ActeurId, acteurNom, ct);
        }
        else
        {
            var prefixe = demande.Statut switch
            {
                StatutDemande.Suspendue => MotifSuspension,
                StatutDemande.Annulee => MotifAnnulation,
                _ => MotifAConfirmer,
            };
            var motif = $"{prefixe} — congé du {demande.DateDebut:dd/MM/yyyy} au {demande.DateFin:dd/MM/yyyy}.";
            if (!string.IsNullOrWhiteSpace(request.Commentaire))
                motif += " " + request.Commentaire.Trim();
            await publisher.PublishCongeRefuseAsync(demande.EmployeId, demande.Id, motif, request.ActeurId, acteurNom, ct);
            // « À confirmer plus tard » : le responsable est prévenu qu'une demande attend de nouveau sa décision.
            if (demande.Statut is StatutDemande.EnAttente or StatutDemande.EnAttenteRh && demande.ManagerId != Guid.Empty)
                await publisher.PublishCongeDemandeAsync(demande.EmployeId, demande.Id, demande.ManagerId, demande.DateDebut, demande.DateFin, ct);
        }

        await JournalAsync(request, demande, employe, avant, acteurRole, ct);
        return new ChangerStatutCongeResult(demande.Id, avant, demande.Statut, rendus, decomptes);
    }

    /// <summary>Jours rendus au solde de l'année du congé (à défaut l'année courante), comme à l'annulation.</summary>
    private async Task<double> RestituerAsync(DemandeConge demande, CancellationToken ct)
    {
        var solde = await soldeRepo.GetByEmployeAndAnneeAsync(demande.EmployeId, demande.DateDebut.Year, ct)
                    ?? await soldeRepo.GetByEmployeAndAnneeAsync(demande.EmployeId, DateTime.Today.Year, ct);
        if (solde is null || demande.NombreJours <= 0) return 0;
        solde.RestituerSolde(demande.NombreJours);
        soldeRepo.Update(solde);
        return demande.NombreJours;
    }

    public static string Libelle(StatutDemande s) => s switch
    {
        StatutDemande.Validee => "Validée",
        StatutDemande.Suspendue => "Suspendue",
        StatutDemande.Annulee => "Annulée",
        StatutDemande.Refusee => "Refusée",
        StatutDemande.EnAttente or StatutDemande.EnAttenteRh => "À confirmer (en attente)",
        _ => s.ToString(),
    };

    private async Task JournalAsync(
        ChangerStatutCongeCommand request, DemandeConge demande, EmployeSnapshot? employe,
        StatutDemande avant, string? acteurRole, CancellationToken ct)
    {
        if (request.ActeurSuperAdmin) return;
        try
        {
            var nom = employe?.NomComplet;
            await publisher.PublishJournalAsync(new JournalActionMessage
            {
                ActeurGuid = request.ActeurId,
                ActeurEmail = request.ActeurEmail,
                ActeurRole = acteurRole,
                Module = "Congés et arrêts maladie",
                Operation = "Changement de statut de la demande de congé",
                Entite = "DemandeConge",
                EntiteId = demande.Id.ToString(),
                Element = string.IsNullOrWhiteSpace(nom) ? "Demande de congé" : $"Demande de congé — {nom}",
                AnciennesValeurs = new Dictionary<string, string?> { ["Statut"] = Libelle(avant) },
                NouvellesValeurs = new Dictionary<string, string?> { ["Statut"] = Libelle(demande.Statut) },
                Details = string.IsNullOrWhiteSpace(request.Commentaire) ? null : request.Commentaire.Trim(),
                Source = "Congés",
            }, ct);
        }
        catch
        {
            // Le journal ne doit jamais faire échouer un changement déjà enregistré.
        }
    }
}
