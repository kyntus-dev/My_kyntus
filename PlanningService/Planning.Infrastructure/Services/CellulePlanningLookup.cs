using Microsoft.EntityFrameworkCore;
using Planning.Application.Abstractions;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>v115 — Voir <see cref="ICellulePlanningLookup"/>.</summary>
public sealed class CellulePlanningLookup(AppDbContext db, IPlanningPerimeterResolver perimetre) : ICellulePlanningLookup
{
    public async Task<Dictionary<int, int?>> DesAgentsAsync(IReadOnlyCollection<int> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<int, int?>()
            : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.SubServiceId, ct);
    }

    public async Task<(int Id, HashSet<int> Perimetre)?> PerimetreDuCompteAsync(int authUserId, CancellationToken ct = default)
    {
        if (authUserId <= 0) return null;
        var moi = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.AuthUserId == authUserId, ct);
        if (moi is null) return null;
        return (moi.Id, await perimetre.GetManagedSubServiceIdsAsync(moi, ct));
    }

    public async Task<int?> DuPlanningAsync(int planningId, CancellationToken ct = default) =>
        planningId <= 0 ? null : await db.WeeklyPlannings.AsNoTracking()
            .Where(p => p.Id == planningId).Select(p => (int?)p.SubServiceId).FirstOrDefaultAsync(ct);

    public async Task<int?> DeLAffectationAsync(int shiftAssignmentId, CancellationToken ct = default) =>
        shiftAssignmentId <= 0 ? null : await db.ShiftAssignments.AsNoTracking()
            .Where(a => a.Id == shiftAssignmentId).Select(a => (int?)a.WeeklyPlanning.SubServiceId).FirstOrDefaultAsync(ct);

    public async Task<int?> DeLAgentAsync(int userId, CancellationToken ct = default) =>
        userId <= 0 ? null : await db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => u.SubServiceId).FirstOrDefaultAsync(ct);
}
