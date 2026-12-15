using EmployeeDirectory.Application.Abstractions;
using EmployeeDirectory.Application.Org;
using EmployeeDirectory.Domain.Enums;
using EmployeeDirectory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EmployeeDirectory.Infrastructure.Services;

/// <summary>v117 — Voir <see cref="IPerimetreOrganisationService"/>.</summary>
public sealed class PerimetreOrganisationService(DirectoryDbContext db) : IPerimetreOrganisationService
{
    public async Task<PerimetreOrganisation> CalculerAsync(Guid? subjectId, CancellationToken ct = default)
    {
        var vide = new PerimetreOrganisation(false, new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), null);
        if (subjectId is not Guid subject || subject == Guid.Empty) return vide;
        var employe = await db.Employees.AsNoTracking()
            .Where(e => e.AuthSubjectId == subject || e.Id == subject)
            .Select(e => (Guid?)e.Id)
            .FirstOrDefaultAsync(ct);
        if (employe is not Guid id) return vide;

        // Responsabilités en cours (chef de projet, superviseur, référent technique) ; l'affectation d'agent
        // (pilote) n'ouvre aucun périmètre.
        var lignes = await db.OrgAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == id && a.EffectiveTo == null && a.Kind != OrgAssignmentKind.Pilote)
            .Select(a => new { a.NodeId, a.NodeLevel, a.Kind })
            .ToListAsync(ct);
        var poles = lignes.Where(l => l.NodeLevel == OrgNodeLevel.Pole).Select(l => l.NodeId).ToHashSet(StringComparer.Ordinal);
        var cellules = lignes.Where(l => l.NodeLevel == OrgNodeLevel.Cellule).Select(l => l.NodeId).ToHashSet(StringComparer.Ordinal);
        var services = lignes.Where(l => l.NodeLevel == OrgNodeLevel.Service).Select(l => l.NodeId).ToHashSet(StringComparer.Ordinal);

        // Contrats (départements) : ceux dont il est responsable, ou désignés par une responsabilité.
        var departements = lignes.Select(l => Guid.TryParse(l.NodeId, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        var contrats = await db.BusinessDepartments.AsNoTracking()
            .Where(b => b.ManagerEmployeeId == id || departements.Contains(b.Id))
            .Select(b => b.Id)
            .ToListAsync(ct);
        if (contrats.Count > 0)
        {
            poles.UnionWith(await db.DepartmentPoleAssignments.AsNoTracking()
                .Where(d => contrats.Contains(d.BusinessDepartmentId)).Select(d => d.PoleId).ToListAsync(ct));
            poles.UnionWith(await db.OrgPoles.AsNoTracking()
                .Where(p => p.BusinessDepartmentId != null && contrats.Contains(p.BusinessDepartmentId.Value)).Select(p => p.Id).ToListAsync(ct));
        }

        // v152 — Un chef de projet voit tout le contrat de ses pôles (comme partout ailleurs).
        poles.UnionWith(await PerimetreActivite.PolesDesContratsDeAsync(
            db,
            lignes.Where(l => l.Kind == OrgAssignmentKind.ChefDeProjet && l.NodeLevel == OrgNodeLevel.Pole).Select(l => l.NodeId).ToList(),
            ct));

        var poleDeCellule = await db.OrgCellules.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.PoleId, StringComparer.Ordinal, ct);
        var celluleDeService = await db.OrgServices.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.CelluleId, StringComparer.Ordinal, ct);
        return FiltreOrganisation.Etendre(
            new PerimetreOrganisation(false, poles, cellules, services, id.ToString()),
            poleDeCellule,
            celluleDeService);
    }
}
