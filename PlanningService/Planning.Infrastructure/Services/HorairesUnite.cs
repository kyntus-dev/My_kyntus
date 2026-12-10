using Microsoft.EntityFrameworkCore;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services.PlanningManuel;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v133 — Une unité créée par la réorganisation (liste des collaborateurs, nouvelle cellule) n'a pas d'horaires :
/// pas de génération du planning, pas de demande exceptionnelle, absente de « Planning de l'équipe » et des
/// renforts samedi. Quand un agent y arrive depuis une unité qui en a, les horaires modèles de celle-ci y sont
/// recopiés (une seule fois : jamais si l'unité en a déjà ; jamais pour un planning saisi à la main).
/// Seuls les horaires sans mode (mono-mode) sont recopiés ; ils restent modifiables dans « Configuration des horaires ».
/// </summary>
public static class HorairesUnite
{
    public static async Task<int> CopierSiVideAsync(AppDbContext db, int? source, int? cible, CancellationToken ct = default)
    {
        if (source is not int s || cible is not int c || s == c) return 0;
        if (await db.SubServiceShiftConfigs.AnyAsync(x => x.SubServiceId == c && x.IsTemplate, ct)) return 0;
        if (!await db.SubServices.AnyAsync(x => x.Id == c && !x.IsArchived, ct)) return 0;
        if (await PlanningManuelEquipes.EstManuelAsync(db, c, ct)) return 0;

        var modeles = await db.SubServiceShiftConfigs.AsNoTracking()
            .Where(x => x.SubServiceId == s && x.IsTemplate && x.ShiftModeProfileId == null)
            .ToListAsync(ct);
        if (modeles.Count == 0) return 0;

        foreach (var m in modeles)
        {
            db.SubServiceShiftConfigs.Add(new SubServiceShiftConfig
            {
                SubServiceId = c,
                ShiftModeProfileId = null,
                WeekCode = null,
                WeekStartDate = null,
                IsTemplate = true,
                AppliesToSaturday = m.AppliesToSaturday,
                Label = m.Label,
                StartTime = m.StartTime,
                WorkHours = m.WorkHours,
                ShiftKind = m.ShiftKind,
                BreakRangeStart = m.BreakRangeStart,
                BreakRangeEnd = m.BreakRangeEnd,
                BreakDurationMinutes = m.BreakDurationMinutes,
                BreakSlotsJson = m.BreakSlotsJson,
                IsCriticalCell = m.IsCriticalCell,
                RequiredCount = m.RequiredCount,
                Percentage = m.Percentage,
                MinPresencePercent = m.MinPresencePercent,
                DisplayOrder = m.DisplayOrder,
                CreatedAt = DateTime.UtcNow,
            });
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Rien de partiel ne doit être réenregistré par l'appelant.
            foreach (var e in db.ChangeTracker.Entries<SubServiceShiftConfig>().Where(e => e.State == EntityState.Added).ToList())
                e.State = EntityState.Detached;
            throw;
        }
        return modeles.Count;
    }
}
