using EmployeeDirectory.Application.Abstractions;
using EmployeeDirectory.Application.Dtos;
using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Domain.Enums;
using EmployeeDirectory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EmployeeDirectory.Infrastructure.Services;

/// <summary>
/// Source d'autorité pour l'habilitation multi-responsables : lit OrgAssignment uniquement.
/// ParentId n'est jamais consulté ici.
/// </summary>
public sealed class OrgResponsibilityResolver(DirectoryDbContext db) : IOrgResponsibilityResolver
{
    public async Task<IReadOnlyList<ResponsibleEmployeeDto>> GetResponsiblesAsync(
        string kind,
        string nodeId,
        CancellationToken ct = default)
    {
        if (!Enum.TryParse<OrgAssignmentKind>(kind, true, out var k))
            return [];

        var trimmed = nodeId.Trim();
        return await (
            from a in db.OrgAssignments.AsNoTracking()
            join e in db.Employees.AsNoTracking() on a.EmployeeId equals e.Id
            where a.Kind == k && a.NodeId == trimmed && a.EffectiveTo == null && e.IsActive
            orderby a.EffectiveFrom, a.Id
            select new ResponsibleEmployeeDto(
                e.Id.ToString(),
                e.FirstName,
                e.LastName,
                e.Email,
                k.ToString(),
                trimmed)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ManagedNodeDto>> GetManagedNodesDetailedAsync(
        Guid employeeId,
        string? kind = null,
        CancellationToken ct = default)
    {
        var q = db.OrgAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.EffectiveTo == null);

        if (!string.IsNullOrWhiteSpace(kind) && Enum.TryParse<OrgAssignmentKind>(kind, true, out var k))
            q = q.Where(a => a.Kind == k);

        var rows = await q
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.EffectiveFrom)
            .Select(a => new { a.Kind, a.NodeId, a.NodeLevel })
            .ToListAsync(ct);

        var result = new List<ManagedNodeDto>();
        foreach (var row in rows)
        {
            var label = await ResolveNodeLabelAsync(row.Kind, row.NodeId, ct);
            result.Add(new ManagedNodeDto(
                row.Kind.ToString(),
                row.NodeId,
                row.NodeLevel.ToString(),
                label));
        }

        return result;
    }

    public async Task<IReadOnlyList<Guid>> GetManagedEmployeeIdsAsync(
        Guid actorId,
        CancellationToken ct = default)
    {
        var assignments = await db.OrgAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == actorId && a.EffectiveTo == null)
            .Select(a => new { a.Kind, a.NodeId })
            .ToListAsync(ct);

        // v57 : chef de projet = les pôles inscrits + ceux des contrats dont il est responsable.
        // Plus d'élargissement automatique aux autres contrats de la même activité.
        var polesActivite = await PerimetreActivite.PolesChefDeProjetAsync(db, actorId, ct);
        assignments = assignments
            .Where(a => a.Kind != OrgAssignmentKind.ChefDeProjet)
            .Concat(polesActivite.Select(p => new { Kind = OrgAssignmentKind.ChefDeProjet, NodeId = p }))
            .ToList();

        // v126 : agents dont la fiche désigne l'acteur comme responsable ajouté (chef de projet, superviseur ou
        // référent technique en plus du principal) : il les voit et agit sur eux, en plus de son périmètre.
        var cle = actorId.ToString();
        var set = (await db.Employees.AsNoTracking()
                .Where(e => e.IsActive && e.ResponsablesSupplementaires != null && e.ResponsablesSupplementaires.Contains(cle))
                .Select(e => new { e.Id, e.ResponsablesSupplementaires })
                .ToListAsync(ct))
            .Where(e => ResponsablesSupplementaires.Lire(e.ResponsablesSupplementaires).Contient(actorId))
            .Select(e => e.Id)
            .ToHashSet();
        // v138 : et ceux dont la fiche le désigne comme responsable principal (liste des collaborateurs) : chacun
        // voit tous les agents que le fichier lui confie, même hors de ses pôles / cellules / unités inscrits.
        // v139 : jamais vers le haut ni entre égaux (une fiche de chef de projet qui nomme son superviseur ne donne
        // pas à ce superviseur la main sur son chef de projet). Le v126 (responsables ajoutés) reste inchangé.
        var rangActeur = global::Kyntus.Messaging.Contracts.KyntusRoleNames.RangHierarchique(await db.Employees.AsNoTracking()
            .Where(e => e.Id == actorId)
            .Select(e => e.Role)
            .FirstOrDefaultAsync(ct));
        if (rangActeur > 0)
            set.UnionWith((await db.Employees.AsNoTracking()
                    .Where(e => e.IsActive && (e.ChefDeProjetId == actorId || e.SuperviseurId == actorId || e.ReferentTechniqueId == actorId))
                    .Select(e => new { e.Id, e.Role })
                    .ToListAsync(ct))
                .Where(e => global::Kyntus.Messaging.Contracts.KyntusRoleNames.RangHierarchique(e.Role) < rangActeur)
                .Select(e => e.Id));

        if (assignments.Count == 0)
        {
            set.Remove(actorId);
            return set.ToList();
        }

        // v152 — Agents couverts par les pôles / cellules / unités : jamais vers le haut ni entre égaux (un
        // superviseur ne « gère » pas un autre superviseur ni le RP placés dans sa cellule). Rang inconnu de
        // l'acteur : comportement inchangé.
        var parNoeuds = new HashSet<Guid>();
        var fiches = set;
        set = parNoeuds;

        foreach (var a in assignments)
        {
            switch (a.Kind)
            {
                case OrgAssignmentKind.ChefDeProjet:
                {
                    var celluleIds = await db.OrgCellules.AsNoTracking()
                        .Where(c => c.PoleId == a.NodeId)
                        .Select(c => c.Id)
                        .ToListAsync(ct);
                    var serviceIds = await db.OrgServices.AsNoTracking()
                        .Where(s => celluleIds.Contains(s.CelluleId))
                        .Select(s => s.Id)
                        .ToListAsync(ct);
                    var ids = await db.Employees.AsNoTracking()
                        .Where(e => e.IsActive && (
                            e.PoleId == a.NodeId
                            || (e.CelluleId != null && celluleIds.Contains(e.CelluleId))
                            || (e.ServiceId != null && serviceIds.Contains(e.ServiceId))))
                        .Select(e => e.Id)
                        .ToListAsync(ct);
                    foreach (var id in ids) set.Add(id);
                    break;
                }
                case OrgAssignmentKind.Superviseur:
                {
                    var serviceIds = await db.OrgServices.AsNoTracking()
                        .Where(s => s.CelluleId == a.NodeId)
                        .Select(s => s.Id)
                        .ToListAsync(ct);
                    var ids = await db.Employees.AsNoTracking()
                        .Where(e => e.IsActive && (
                            e.CelluleId == a.NodeId
                            || (e.ServiceId != null && serviceIds.Contains(e.ServiceId))))
                        .Select(e => e.Id)
                        .ToListAsync(ct);
                    foreach (var id in ids) set.Add(id);
                    break;
                }
                case OrgAssignmentKind.ReferentTechnique:
                case OrgAssignmentKind.Pilote:
                {
                    var ids = await db.Employees.AsNoTracking()
                        .Where(e => e.IsActive && e.ServiceId == a.NodeId)
                        .Select(e => e.Id)
                        .ToListAsync(ct);
                    foreach (var id in ids) set.Add(id);
                    break;
                }
            }
        }

        if (rangActeur > 0 && parNoeuds.Count > 0)
        {
            var ids = parNoeuds.ToList();
            var roles = await db.Employees.AsNoTracking()
                .Where(e => ids.Contains(e.Id))
                .Select(e => new { e.Id, e.Role })
                .ToListAsync(ct);
            parNoeuds.ExceptWith(roles
                .Where(e => global::Kyntus.Messaging.Contracts.KyntusRoleNames.RangHierarchique(e.Role) >= rangActeur)
                .Select(e => e.Id));
        }

        fiches.UnionWith(parNoeuds);
        fiches.Remove(actorId);
        return fiches.ToList();
    }

    public async Task<bool> CanActOnAsync(
        Guid actorId,
        Guid targetEmployeeId,
        CancellationToken ct = default)
    {
        if (actorId == Guid.Empty || targetEmployeeId == Guid.Empty)
            return false;
        if (actorId == targetEmployeeId)
            return true;

        var managed = await GetManagedEmployeeIdsAsync(actorId, ct);
        return managed.Contains(targetEmployeeId);
    }

    public async Task<bool> CanActOnNodeAsync(
        Guid actorId,
        string kind,
        string nodeId,
        CancellationToken ct = default)
    {
        if (!Enum.TryParse<OrgAssignmentKind>(kind, true, out var k))
            return false;

        if (k == OrgAssignmentKind.ChefDeProjet)
            return (await PerimetreActivite.PolesChefDeProjetAsync(db, actorId, ct)).Contains(nodeId.Trim());

        return await db.OrgAssignments.AsNoTracking()
            .AnyAsync(a =>
                a.EmployeeId == actorId
                && a.Kind == k
                && a.NodeId == nodeId.Trim()
                && a.EffectiveTo == null, ct);
    }

    private async Task<string?> ResolveNodeLabelAsync(OrgAssignmentKind kind, string nodeId, CancellationToken ct) =>
        kind switch
        {
            OrgAssignmentKind.ChefDeProjet => await db.OrgPoles.AsNoTracking()
                .Where(p => p.Id == nodeId).Select(p => p.Name).FirstOrDefaultAsync(ct),
            OrgAssignmentKind.Superviseur => await db.OrgCellules.AsNoTracking()
                .Where(c => c.Id == nodeId).Select(c => c.Name).FirstOrDefaultAsync(ct),
            OrgAssignmentKind.ReferentTechnique or OrgAssignmentKind.Pilote => await db.OrgServices.AsNoTracking()
                .Where(s => s.Id == nodeId).Select(s => s.Name).FirstOrDefaultAsync(ct),
            _ => null,
        };
}
