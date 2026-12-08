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

    public GetDemandesByManagerHandler(
        IDemandeCongeRepository demandeRepo,
        IEmployeSnapshotRepository employeRepo,
        CongeValidationFinalizer finalizer,
        IRebacClient? rebac = null)
    {
        _demandeRepo = demandeRepo;
        _employeRepo = employeRepo;
        _finalizer = finalizer;
        _rebac = rebac;
    }

    public async Task<IEnumerable<DemandeCongeDto>> Handle(
        GetDemandesByManagerQuery request,
        CancellationToken ct)
    {
        var manager = await _employeRepo.GetByEmployeIdAsync(request.ManagerId, ct);
        if (manager is null)
            return Array.Empty<DemandeCongeDto>();

        IEnumerable<Domain.Entities.DemandeConge> demandes;
        if (IsRhOrAdmin(manager.Role))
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
            IReadOnlyList<string>? managedNodes = null;
            if (_rebac is not null)
            {
                try
                {
                    // Kind = OrgAssignmentKind (Superviseur → cellules, ReferentTechnique → services, …).
                    var superviseurNodes = await _rebac.GetManagedNodeIdsAsync(request.ManagerId, "Superviseur", ct);
                    var referentNodes = await _rebac.GetManagedNodeIdsAsync(request.ManagerId, "ReferentTechnique", ct);
                    managedNodes = superviseurNodes.Concat(referentNodes)
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                catch
                {
                    managedNodes = null;
                }
            }

            var all = await _demandeRepo.GetByManagerIdAsync(
                request.ManagerId,
                managedNodes is { Count: > 0 } ? managedNodes : null,
                ct);
            // v143 : la file garde aussi les demandes déjà décidées (validées, refusées, transmises à la RH,
            // annulées, suspendues) de l'année en cours et de la précédente : après « Valider », la demande
            // passe dans l'onglet « Validées » au lieu de disparaître. Seules les demandes en attente restent
            // actionnables (l'écran ne propose Valider / Refuser que sur elles ; le serveur le vérifie aussi).
            var annee = DateTime.UtcNow.Year;
            demandes = all.Where(d => FileSuivi.Garder(d.Statut, d.DateDebut, d.DateFin, annee)).ToList();

            // v118 — Chef de projet (RP) : ses pôles n'apparaissent ni comme cellules ni comme services ; ses
            // demandes à valider étaient donc absentes de sa file alors que le serveur l'autorisait à les
            // valider. La file reprend toutes les demandes en attente des collaborateurs de son périmètre
            // (Organisation RH : pôles, contrats dont il est responsable, cellules, services) — le même
            // périmètre que le contrôle de la validation.
            if (_rebac is not null)
            {
                try
                {
                    var equipe = (await _rebac.GetManagedEmployeeIdsAsync(request.ManagerId, ct)).ToHashSet();
                    equipe.Remove(request.ManagerId);
                    if (equipe.Count > 0)
                    {
                        var deja = demandes.Select(d => d.Id).ToHashSet();
                        var duPerimetre = (await _demandeRepo.GetByStatutAsync(StatutDemande.EnAttente, ct))
                            .Where(d => equipe.Contains(d.EmployeId) && !deja.Contains(d.Id))
                            .ToList();
                        // v143 : et les demandes décidées récentes de ce périmètre (onglets Validées / Refusées).
                        var annee = DateTime.UtcNow.Year;
                        foreach (var a in new[] { annee, annee - 1 })
                        {
                            foreach (var d in await _demandeRepo.GetByAnneeAsync(a, ct))
                            {
                                if (d.Statut == StatutDemande.EnAttente || !equipe.Contains(d.EmployeId)
                                    || deja.Contains(d.Id) || duPerimetre.Any(x => x.Id == d.Id)) continue;
                                if (FileSuivi.Garder(d.Statut, d.DateDebut, d.DateFin, annee)) duPerimetre.Add(d);
                            }
                        }
                        demandes = demandes.Concat(duPerimetre).ToList();
                    }
                }
                catch
                {
                    // Organisation RH indisponible : file habituelle.
                }
            }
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
