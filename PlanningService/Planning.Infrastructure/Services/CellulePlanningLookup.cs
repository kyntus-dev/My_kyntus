using Microsoft.EntityFrameworkCore;
using Planning.Application.Abstractions;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>v115 — Voir <see cref="ICellulePlanningLookup"/>.</summary>
public sealed class CellulePlanningLookup(AppDbContext db) : ICellulePlanningLookup
{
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
