using Kyntus.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v152 — Périmètre des réclamations (« Qualité › Traiter les demandes »). Admin, RH et Audit voient toutes les
/// demandes ; un encadrant (RP, superviseur, référent technique) voit celles des agents de son périmètre
/// (RP : tout le contrat de ses pôles ; superviseur : ses cellules et les agents que leur fiche lui confie ;
/// référent : ses unités et sa fiche), de rang inférieur au sien, plus celles qui lui sont assignées.
/// </summary>
public interface IReclamationPerimetre
{
    /// <summary>Identifiants d'auteurs autorisés (id Auth et Guid, en texte) ; null = toutes les demandes.</summary>
    Task<IReadOnlyCollection<string>?> AuteursAsync(int? authUserId, Guid? subjectId, string? role, bool global, CancellationToken ct = default);
}

public sealed class ReclamationPerimetre(AppDbContext db, IPlanningPerimeterResolver perimeter) : IReclamationPerimetre
{
    public static bool VoitTout(string? role) =>
        string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Audit, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyCollection<string>?> AuteursAsync(int? authUserId, Guid? subjectId, string? role, bool global, CancellationToken ct = default)
    {
        if (global || VoitTout(role)) return null;

        var me = authUserId is > 0
            ? await db.Users.AsNoTracking().Where(u => u.AuthUserId == authUserId).Select(u => new { u.Id, u.RoleId }).FirstOrDefaultAsync(ct)
            : null;
        if (me is null && subjectId is Guid g && g != Guid.Empty)
            me = await db.Users.AsNoTracking().Where(u => u.Guid == g).Select(u => new { u.Id, u.RoleId }).FirstOrDefaultAsync(ct);
        if (me is null) return [];

        var scope = await perimeter.GetManagedSubServiceIdsAsync(me.Id, ct);
        if (scope.Count == 0) return [];

        var rang = KyntusRoleNames.RangHierarchique(
            await db.Roles.AsNoTracking().Where(r => r.Id == me.RoleId).Select(r => r.Name).FirstOrDefaultAsync(ct) ?? role);
        var agents = await db.Users.AsNoTracking()
            .Where(u => u.Id != me.Id && u.SubServiceId != null && scope.Contains(u.SubServiceId.Value))
            .Select(u => new { u.AuthUserId, u.Guid, Role = u.Role != null ? u.Role.Name : null })
            .ToListAsync(ct);
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in agents.Where(a => rang == 0 || KyntusRoleNames.RangHierarchique(a.Role) < rang))
        {
            if (a.AuthUserId is int id && id > 0) res.Add(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (a.Guid != Guid.Empty) res.Add(a.Guid.ToString());
        }
        return res;
    }
}
