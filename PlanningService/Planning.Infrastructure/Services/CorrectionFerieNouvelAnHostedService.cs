using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Planning.Domain.Enums;
using Planning.Infrastructure.Helpers;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v193 — Correction unique des plannings déjà générés : jusqu'à la v192, une semaine à cheval sur deux années
/// (ex. lundi 28/12) ne voyait pas le 1er janvier comme férié, et les agents y étaient planifiés.
/// Au démarrage, les cases à venir d'un jour férié de l'année suivante (semaine commencée en décembre),
/// générées automatiquement, passent en « Férié » comme le fait la génération. Les cases modifiées à la main
/// (responsable, mode forcé) ne sont pas touchées. Sans effet une fois corrigé (idempotent).
/// </summary>
public sealed class CorrectionFerieNouvelAnHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<CorrectionFerieNouvelAnHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(90), stoppingToken); }
        catch (OperationCanceledException) { return; }
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
            // Seuls les jours de janvier d'une semaine commencée en décembre sont concernés.
            var candidates = await db.ShiftAssignments
                .Include(a => a.WeeklyPlanning)
                .Where(a => a.AssignedDate >= aujourdhui
                            && a.AssignedDate.Month == 1 && a.AssignedDate.Day <= 6
                            && !a.IsHoliday
                            && a.WeeklyPlanning.Status != PlanningStatus.Archived
                            && a.WeeklyPlanning.WeekStartDate.Month == 12)
                .ToListAsync(stoppingToken);
            var corrigees = 0;
            foreach (var a in candidates)
            {
                if (!FrenchHolidayHelper.FerieOublieEnDebutDAnnee(a.AssignedDate, a.WeeklyPlanning.WeekStartDate, a.IsHoliday, a.IsManagerOverride, a.IsModeOverride, aujourdhui))
                    continue;
                // Même case que la génération pour un jour férié.
                a.IsHoliday = true;
                a.IsOnLeave = false;
                a.SubServiceShiftConfigId = null;
                a.SubServiceShiftConfig = null;
                a.ShiftId = null;
                a.BreakTime = null;
                a.HeureDebutManuelle = null;
                a.HeureFinManuelle = null;
                corrigees++;
            }
            if (corrigees > 0)
            {
                await db.SaveChangesAsync(stoppingToken);
                logger.LogInformation("v193 : {Nombre} case(s) du 1er janvier passée(s) en Férié.", corrigees);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "v193 : correction des jours fériés de début d'année non faite (sera retentée au prochain démarrage).");
        }
    }
}
