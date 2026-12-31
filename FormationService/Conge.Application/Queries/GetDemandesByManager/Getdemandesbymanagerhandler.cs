using Conge.Application.DTOs;
using Conge.Application.Services;
using Conge.Domain.Enums;
using Conge.Domain.Interfaces;
using Kyntus.Iam;
using MediatR;

namespace Conge.Application.Queries.GetDemandesByManager;

public class GetDemandesByManagerHandler
    : IRequestHandler<GetDemandesByManagerQuery, IEnumerable<DemandeCongeDto>>
{
    private readonly IDemandeCongeRepository _demandeRepo;
    private readonly IEmployeSnapshotRepository _employeRepo;
    private readonly IRebacClient? _rebac;
    private readonly CongeValidationFinalizer _finalizer;
    private readonly IExceptionCongeRepository? _exceptions;

    public GetDemandesByManagerHandler(
        IDemandeCongeRepository demandeRepo,
        IEmployeSnapshotRepository employeRepo,
        CongeValidationFinalizer finalizer,
        IRebacClient? rebac = null,
        IExceptionCongeRepository? exceptions = null)
    {
        _demandeRepo = demandeRepo;
        _employeRepo = employeRepo;
        _finalizer = finalizer;
        _rebac = rebac;
        _exceptions = exceptions;
    }

    public async Task<IEnumerable<DemandeCongeDto>> Handle(
        GetDemandesByManagerQuery request,
        CancellationToken ct)
    {
        var manager = await _employeRepo.GetByEmployeIdAsync(request.ManagerId, ct);
        var annee = DateTime.UtcNow.Year;

        IEnumerable<Domain.Entities.DemandeConge> demandes;
        if (request.ToutVoir)
        {
            // v166 — Admin : toutes les demandes de l'entreprise, quelle que soit l'étape (en attente du
            // superviseur, en attente RH) et les décisions récentes (onglets Validées / Refusées / Annulées).
            await _finalizer.CollapsePendingRhIfDisabledAsync(ct);
            var toutes = await ToutesAsync(annee, ct);
            demandes = toutes.Where(d => FileValidation.PourAdmin(d.Statut, d.DateDebut, d.DateFin, annee)).ToList();
        }
        else if (request.EstRh || (manager is not null && IsRhOrAdmin(manager.Role)))
        {
            var rhStep = await _finalizer.CollapsePendingRhIfDisabledAsync(ct);
            // Demandes adressées au service RH : congé d'un responsable, cellule sans
            // superviseur actif, ou deuxième étape RH quand le circuit à deux étapes est actif.
            var attenteRh = await _demandeRepo.GetByStatutAsync(StatutDemande.EnAttenteRh, ct);
            if (rhStep)
            {
                demandes = attenteRh;
            }
            else
            {
                // Suivi : demandes en cours chez les superviseurs + congés validés récents.
                var year = DateTime.UtcNow.Year;
                var enAttente = await _demandeRepo.GetByStatutAsync(StatutDemande.EnAttente, ct);
                var validees = await _demandeRepo.GetByStatutAsync(StatutDemande.Validee, ct);
                demandes = attenteRh
                    .Concat(enAttente)
                    .Concat(validees.Where(d => d.DateDemande.Year >= year - 1 || d.DateDebut.Year >= year));
            }
        }
        else
        {
            // v166 — Superviseur, chef de projet (RP), référent : la file est EXACTEMENT son périmètre
            // (Organisation RH : cellules, services, pôles et contrats, fiches), le même que le contrôle de la
            // validation (CanActOn). Ce qui est affiché est donc toujours validable, et réciproquement ; ses
            // propres demandes n'y sont jamais (elles se valident par son responsable ou la RH).
            // v215 : chef de projet = son contrat ; superviseur et référent = leurs pôles et cellules.
            IReadOnlySet<Guid>? perimetre = null;
            if (_rebac is not null)
            {
                try
                {
                    perimetre = (await _rebac.GetManagedEmployeeIdsCongesAsync(request.ManagerId, ct)).ToHashSet();
                }
                catch
                {
                    perimetre = null; // Organisation RH indisponible : file habituelle ci-dessous.
                }
            }

            if (perimetre is not null)
            {
                var toutes = await ToutesAsync(annee, ct);
                demandes = toutes
                    .Where(d => FileValidation.PourResponsable(
                        d.EmployeId, d.Statut, d.DateDebut, d.DateFin, perimetre, request.ManagerId, annee))
                    .ToList();
            }
            else
            {
                // Repli (Annuaire injoignable) : demandes adressées à ce responsable, comme avant la v166.
                var all = await _demandeRepo.GetByManagerIdAsync(request.ManagerId, null, ct);
                demandes = all.Where(d => d.EmployeId != request.ManagerId
                    && FileSuivi.Garder(d.Statut, d.DateDebut, d.DateFin, annee)).ToList();
            }
        }

        // v194 — Collaborateur qui valide lui-même ses congés : ses propres demandes sont aussi dans sa file.
        if (_exceptions is not null
            && (await _exceptions.GetAsync(request.ManagerId, ct))?.ValideSesConges == true)
        {
            var dejaLa = demandes.Select(d => d.Id).ToHashSet();
            var siennes = (await _demandeRepo.GetByEmployeIdAsync(request.ManagerId, ct))
                .Where(d => !dejaLa.Contains(d.Id) && FileSuivi.Garder(d.Statut, d.DateDebut, d.DateFin, annee));
            demandes = demandes.Concat(siennes).ToList();
        }

        var result = new List<DemandeCongeDto>();
        foreach (var d in demandes)
        {
            var employe = await _employeRepo.GetByEmployeIdAsync(d.EmployeId, ct);
            string? supNom = null;
            string? rhNom = null;
            if (d.SuperviseurDecideurId is { } sid)
            {
                var s = await _employeRepo.GetByEmployeIdAsync(sid, ct);
                supNom = s?.NomComplet;
            }
            if (d.RhDecideurId is { } rid)
            {
                var r = await _employeRepo.GetByEmployeIdAsync(rid, ct);
                rhNom = r?.NomComplet;
            }

            result.Add(Map(d, employe, supNom, rhNom));
        }

        return result.OrderByDescending(r => r.DateDemande);
    }

    internal static DemandeCongeDto Map(
        Domain.Entities.DemandeConge d,
        Domain.Entities.EmployeSnapshot? employe,
        string? superviseurDecideurNom = null,
        string? rhDecideurNom = null)
        => new(
            d.Id,
            d.EmployeId,
            d.ManagerId,
            d.TypeConge,
            d.TypeExceptionnel,
            d.DateDebut,
            d.DateFin,
            d.NombreJours,
            d.Statut,
            d.Motif,
            d.CommentaireManager,
            d.DateDemande,
            d.DateDecision,
            employe?.Nom,
            employe?.Prenom,
            d.CommentaireRh,
            d.DateValidationSuperviseur,
            d.SuperviseurDecideurId,
            d.RhDecideurId,
            superviseurDecideurNom,
            rhDecideurNom,
            d.ValidationNodeId,
            d.Decisions.Count == 0
                ? null
                : d.Decisions
                    .OrderBy(x => x.At)
                    .Select(x => new DemandeCongeDecisionDto(
                        x.Id,
                        x.ActeurId,
                        x.ActeurNom,
                        x.ActeurRole,
                        x.Action,
                        x.StatutAvant,
                        x.StatutApres,
                        x.Commentaire,
                        x.At))
                    .ToList());

    /// <summary>
    /// v166 — Demandes utiles à une file : toutes celles en attente (superviseur ou RH), quel que soit leur âge,
    /// et celles des années N-1, N et N+1 (décisions récentes, congés de l'an prochain déjà décidés).
    /// </summary>
    private async Task<List<Domain.Entities.DemandeConge>> ToutesAsync(int annee, CancellationToken ct)
    {
        var parId = new Dictionary<Guid, Domain.Entities.DemandeConge>();
        foreach (var d in await _demandeRepo.GetByStatutAsync(StatutDemande.EnAttente, ct)) parId[d.Id] = d;
        foreach (var d in await _demandeRepo.GetByStatutAsync(StatutDemande.EnAttenteRh, ct)) parId[d.Id] = d;
        foreach (var a in new[] { annee - 1, annee, annee + 1 })
            foreach (var d in await _demandeRepo.GetByAnneeAsync(a, ct))
                parId.TryAdd(d.Id, d);
        return parId.Values.ToList();
    }

    private static bool IsRhOrAdmin(string? role)
    {
        var r = role?.Trim() ?? string.Empty;
        return r.Equals("RH", StringComparison.OrdinalIgnoreCase)
            || r.Equals("Admin", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// v143 — File de validation d'un responsable (superviseur, référent, chef de projet) : les demandes en
/// attente, plus les demandes déjà décidées de l'année en cours et de la précédente (suivi « Validées »,
/// « Refusées »…). Fonction pure, testée.
/// </summary>
public static class FileSuivi
{
    public static bool Garder(StatutDemande statut, DateTime debut, DateTime fin, int anneeCourante) =>
        statut == StatutDemande.EnAttente
        || debut.Year >= anneeCourante - 1 || fin.Year >= anneeCourante - 1;
}

/// <summary>
/// v166 — Qui voit quoi dans « Validation des congés ». Fonctions pures, testées.
/// </summary>
public static class FileValidation
{
    /// <summary>Admin : toute l'entreprise — demandes à décider (superviseur ou RH), quel que soit leur âge,
    /// et décisions de l'année en cours et de la précédente.</summary>
    public static bool PourAdmin(StatutDemande statut, DateTime debut, DateTime fin, int anneeCourante) =>
        statut == StatutDemande.EnAttenteRh || FileSuivi.Garder(statut, debut, fin, anneeCourante);

    /// <summary>Superviseur, chef de projet, référent : les demandes des collaborateurs de son périmètre
    /// (le même que le contrôle de la validation), jamais les siennes.</summary>
    public static bool PourResponsable(
        Guid employeId, StatutDemande statut, DateTime debut, DateTime fin,
        IReadOnlySet<Guid> perimetre, Guid soi, int anneeCourante) =>
        employeId != soi && perimetre.Contains(employeId) && FileSuivi.Garder(statut, debut, fin, anneeCourante);

    /// <summary>Personne ne valide sa propre demande (sauf l'Admin, contrôlé par l'appelant).</summary>
    public static bool EstSaPropreDemande(Guid demandeEmployeId, Guid acteurId, Guid? acteurEmployeId) =>
        demandeEmployeId == acteurId || (acteurEmployeId is { } e && demandeEmployeId == e);
}
