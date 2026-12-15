using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Planning.Infrastructure.Persistence;
using Planning.Application.DTOs.Planning;
using Planning.Domain.Enums;
using Planning.Infrastructure.Helpers;
using Planning.Infrastructure.Hubs;
using Planning.Application.Abstractions;
using Planning.Application.Exceptions;
using Planning.Application.PilotPlanning;
using Planning.Domain.Entities;
using Shared.Kernel.Push;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.Infrastructure.Services;

// Lot 4 (v165) : partie « VueSemaine » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // VUE SEMAINE + AUTO-GÉNÉRATION
    // ----------------------------------------------------
    public Task<PlanningWeekListDto> GetWeekOverviewAsync(string weekCode, int? viewerUserId = null) =>
        GetWeekOverviewCoreAsync(weekCode, viewerUserId, explicitScope: null);

    public async Task<PlanningWeekListDto> GetWeekOverviewForManagedCellsAsync(
        string weekCode,
        int viewerUserId,
        IReadOnlyCollection<string> primeCelluleIds)
    {
        var cells = primeCelluleIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var scope = cells.Count == 0
            ? []
            : (await _context.SubServices
                .AsNoTracking()
                .Where(ss => ss.Service != null
                    && ss.Service.PrimeCelluleId != null
                    && cells.Contains(ss.Service.PrimeCelluleId))
                .Select(ss => ss.Id)
                .ToListAsync()).ToHashSet();

        return await GetWeekOverviewCoreAsync(weekCode, viewerUserId, scope);
    }

    private async Task<PlanningWeekListDto> GetWeekOverviewCoreAsync(
        string weekCode,
        int? viewerUserId,
        HashSet<int>? explicitScope)
    {
        var weekStart = ParseWeekCodeToMonday(weekCode);
        var subServices = await _context.SubServices
            .Include(s => s.Service)
            .OrderBy(s => s.Name)
            .ToListAsync();

        var scoped = explicitScope ?? await ResolveViewerSubServiceScopeAsync(viewerUserId);
        if (scoped is not null)
            subServices = subServices.Where(s => scoped.Contains(s.Id)).ToList();

        // v31 : services de la cellule IT (des membres Ingénieur / Support IT et aucun poste planifiable,
        // l'encadrement éventuel mis à part) : ils ont leur propre planning (Planning IT) et ne
        // figurent pas dans le suivi des plannings.
        var rolesParService = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.SubServiceId != null)
            .Select(u => new { SubServiceId = u.SubServiceId!.Value, Role = u.Role != null ? u.Role.Name : null })
            .ToListAsync();
        var servicesIt = rolesParService
            .GroupBy(x => x.SubServiceId)
            .Where(g => g.Any(x => global::Kyntus.Messaging.Contracts.KyntusRoleNames.IsEquipeIt(x.Role))
                        && g.All(x => PostesProduction.EstHorsProduction(x.Role)))
            .Select(g => g.Key)
            .ToHashSet();
        subServices = subServices.Where(s => !servicesIt.Contains(s.Id)).ToList();

        var plannings = await _context.WeeklyPlannings
            .Where(p => p.WeekCode == weekCode)
            .ToListAsync();

        var templateSubIds = await _context.SubServiceShiftConfigs
            .Where(c => c.IsTemplate)
            .Select(c => c.SubServiceId)
            .Distinct()
            .ToListAsync();

        var consultedIds = new HashSet<int>();
        if (viewerUserId.HasValue)
        {
            var planningIds = plannings.Select(p => p.Id).ToList();
            consultedIds = (await _context.PlanningConsultations
                .Where(c => c.UserId == viewerUserId.Value && planningIds.Contains(c.PlanningId))
                .Select(c => c.PlanningId)
                .ToListAsync()).ToHashSet();
        }

        var liveBySub = (await _context.Users
                .AsNoTracking()
                .Where(u => u.IsActive && u.SubServiceId != null)
                .GroupBy(u => u.SubServiceId!.Value)
                .Select(g => new { SubServiceId = g.Key, Count = g.Count() })
                .ToListAsync())
            .ToDictionary(x => x.SubServiceId, x => x.Count);

        // v51 : effectif planifiable (référence unique : celle du générateur).
        var planifiableBySub = (await _context.Users
                .AsNoTracking()
                .Where(u => u.IsActive && u.SubServiceId != null)
                .Where(PostesProduction.Planifiable)
                .GroupBy(u => u.SubServiceId!.Value)
                .Select(g => new { SubServiceId = g.Key, Count = g.Count() })
                .ToListAsync())
            .ToDictionary(x => x.SubServiceId, x => x.Count);

        var assignedByPlanning = new Dictionary<int, List<int>>();
        var manualModsByPlanning = new Dictionary<int, int>();
        if (plannings.Count > 0)
        {
            var pIds = plannings.Select(p => p.Id).ToList();
            var rows = await _context.ShiftAssignments
                .AsNoTracking()
                .Where(a => pIds.Contains(a.WeeklyPlanningId))
                .Select(a => new { a.WeeklyPlanningId, a.UserId })
                .Distinct()
                .ToListAsync();
            assignedByPlanning = rows
                .GroupBy(r => r.WeeklyPlanningId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.UserId).Distinct().ToList());

            // Aligné sur le badge planning-view : override manuel hors DE / renfort.
            var manualRows = await _context.ShiftAssignments
                .AsNoTracking()
                .Where(a => pIds.Contains(a.WeeklyPlanningId)
                    && a.IsManagerOverride
                    && !a.IsExceptionalRequest
                    && !a.IsReinforcement)
                .GroupBy(a => a.WeeklyPlanningId)
                .Select(g => new { WeeklyPlanningId = g.Key, Count = g.Count() })
                .ToListAsync();
            manualModsByPlanning = manualRows.ToDictionary(x => x.WeeklyPlanningId, x => x.Count);
        }

        var items = new List<PlanningWeekItemDto>();
        foreach (var ss in subServices)
        {
            var planning = plannings.FirstOrDefault(p => p.SubServiceId == ss.Id);
            var hasTemplate = templateSubIds.Contains(ss.Id);
            // SubService = plus petite entité orga (= « service » métier pour le planning)
            var orgLabel = ss.Service != null
                ? $"{ss.Name} · {ss.Service.Name}"
                : ss.Name;

            items.Add(new PlanningWeekItemDto
            {
                SubServiceId = ss.Id,
                PrimeServiceId = ss.PrimeServiceId,
                SubServiceName = ss.Name,
                OrgLabel = orgLabel,
                PlanningId = planning?.Id,
                Status = planning?.Status.ToString(),
                TotalEffectif = planning is { TotalEffectif: > 0 }
                    ? planning.TotalEffectif
                    : liveBySub.GetValueOrDefault(ss.Id),
                HasTemplate = hasTemplate,
                CoverageOk = true,
                HasConsulted = planning != null && consultedIds.Contains(planning.Id),
                ManualModificationCount = planning != null
                    ? manualModsByPlanning.GetValueOrDefault(planning.Id)
                    : 0,
                AssignedUserIds = planning != null
                    ? assignedByPlanning.GetValueOrDefault(planning.Id) ?? []
                    : [],
                PlanifiableEmployeeCount = planifiableBySub.GetValueOrDefault(ss.Id),
                GenerationErreur = planning?.GenerationErreur
            });
        }

        return new PlanningWeekListDto
        {
            WeekCode = weekCode,
            WeekStartDate = weekStart,
            Items = items
        };
    }

    public async Task<AutoGenerateSettingsDto> GetAutoGenerateSettingsAsync()
    {
        var settings = await EnsureAutoGenerateSettingsEntityAsync();
        return MapAutoGenerateSettings(settings);
    }

    public async Task<AutoGenerateSettingsDto> SaveAutoGenerateSettingsAsync(
        AutoGenerateSettingsDto dto, int? updatedByUserId)
    {
        var settings = await EnsureAutoGenerateSettingsEntityAsync();
        settings.Enabled = dto.Enabled;
        settings.DayOfWeek = dto.DayOfWeek;
        settings.HourLocal = Math.Clamp(dto.HourLocal, 0, 23);
        settings.MinuteLocal = Math.Clamp(dto.MinuteLocal, 0, 59);
        settings.TimeZone = string.IsNullOrWhiteSpace(dto.TimeZone) ? "Africa/Casablanca" : dto.TimeZone.Trim();
        settings.Target = string.Equals(dto.Target, "CurrentWeek", StringComparison.OrdinalIgnoreCase)
            ? "CurrentWeek"
            : "NextWeek";
        settings.SenderFromEmail = PlanningSenderAddress.NormalizeEmailForSave(dto.SenderFromEmail);
        settings.SenderDisplayName = PlanningSenderAddress.NormalizeDisplayName(dto.SenderDisplayName);
        PlanningSmtpSettings.ApplyToEntity(settings, dto);
        PlanningMailApiSettings.ApplyToEntity(settings, dto);
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedByUserId = updatedByUserId;
        await _context.SaveChangesAsync();
        return MapAutoGenerateSettings(settings);
    }

    public async Task EnsureViewerCanManageSubServiceAsync(int viewerUserId, int subServiceId)
    {
        var scoped = await ResolveViewerSubServiceScopeAsync(viewerUserId);
        if (scoped is null) return;
        if (scoped.Contains(subServiceId)) return;
        throw new UnauthorizedAccessException("Hors périmètre.");
    }

    /// <summary>null = pas de filtre (Admin/RH). Ensemble vide = aucune cellule.</summary>
    private async Task<HashSet<int>?> ResolveViewerSubServiceScopeAsync(int? viewerUserId)
    {
        if (viewerUserId is not > 0) return null;

        var viewer = await _context.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.ManagedSubServices)
            .Include(u => u.ManagedServices)
            .Include(u => u.SubService)
            .FirstOrDefaultAsync(u => u.Id == viewerUserId.Value);
        if (viewer is null) return [];

        var role = viewer.Role?.Name ?? string.Empty;
        if (string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase))
            return null;

        var scoped = await _perimeter.GetManagedSubServiceIdsAsync(viewer);
        if (scoped.Count > 0) return scoped;

        // L'affectation personnelle n'est pas une responsabilité de supervision.
        // Aucun miroir de responsabilité = aucun périmètre, jamais la cellule d'appartenance.
        return [];
    }

    public async Task<AutoGenerateWeekResultDto> AutoGenerateWeekAsync(
        string? weekCode = null, bool forceDraftRefresh = false, int? actorUserId = null)
    {
        DateOnly weekStart;
        string code;
        if (!string.IsNullOrWhiteSpace(weekCode))
        {
            code = weekCode!;
            weekStart = ParseWeekCodeToMonday(code);
        }
        else
        {
            var settings = await EnsureAutoGenerateSettingsEntityAsync();
            weekStart = GetTargetWeekMonday(settings.Target);
            code = FormatWeekCode(weekStart);
        }

        var result = new AutoGenerateWeekResultDto { WeekCode = code };

        var templateSubIds = await _context.SubServiceShiftConfigs
            .Where(c => c.IsTemplate)
            .Select(c => c.SubServiceId)
            .Distinct()
            .ToListAsync();

        var scoped = await ResolveViewerSubServiceScopeAsync(actorUserId);
        if (scoped is not null)
            templateSubIds = templateSubIds.Where(scoped.Contains).ToList();

        // v131 — Équipes à planning saisi à la main (Facturation) : jamais générées automatiquement.
        var manuels = await Planning.Infrastructure.Services.PlanningManuel.PlanningManuelEquipes.SousServicesAsync(_context);
        foreach (var subId in templateSubIds.Where(manuels.Contains))
        {
            result.Skipped++;
            result.Messages.Add($"SubService {subId}: planning saisi à la main — ignoré.");
        }
        templateSubIds = templateSubIds.Where(id => !manuels.Contains(id)).ToList();

        var allSubs = await _context.SubServices.Select(s => s.Id).ToListAsync();
        if (scoped is not null)
            allSubs = allSubs.Where(scoped.Contains).ToList();
        foreach (var subId in allSubs.Where(id => !templateSubIds.Contains(id)))
        {
            result.Skipped++;
            result.Messages.Add($"SubService {subId}: config shifts manquante (template).");
        }

        foreach (var subId in templateSubIds)
        {
            try
            {
                var existing = await _context.WeeklyPlannings
                    .FirstOrDefaultAsync(p => p.SubServiceId == subId && p.WeekCode == code);

                if (existing != null)
                {
                    if (existing.Status == PlanningStatus.Published)
                    {
                        result.Skipped++;
                        result.Messages.Add($"SubService {subId}: déjà publié — ignoré.");
                        continue;
                    }

                    // v51 : un brouillon resté vide (génération précédente en échec) est retenté à
                    // chaque passage ; seul un brouillon déjà rempli est laissé tel quel.
                    var brouillonVide = !string.IsNullOrEmpty(existing.GenerationErreur)
                        || !await _context.ShiftAssignments.AnyAsync(a => a.WeeklyPlanningId == existing.Id);
                    if (!forceDraftRefresh && !brouillonVide)
                    {
                        result.Skipped++;
                        result.Messages.Add($"SubService {subId}: brouillon existant — ignoré.");
                        continue;
                    }

                    await GeneratePlanningFromConfigAsync(new GeneratePlanningFromConfigDto
                    {
                        SubServiceId = subId,
                        WeekCode = code,
                        WeeklyPlanningId = existing.Id
                    });
                    result.Created++;
                    result.Messages.Add($"SubService {subId}: brouillon régénéré.");
                    continue;
                }

                // v51 : même règle que le générateur (encadrement exclu).
                var employeesCount = await _context.Users
                    .Where(u => u.SubServiceId == subId && u.IsActive)
                    .Where(PostesProduction.Planifiable)
                    .CountAsync();

                var created = await CreatePlanningAsync(new CreateWeeklyPlanningDto
                {
                    SubServiceId = subId,
                    WeekCode = code,
                    WeekStartDate = weekStart,
                    TotalEffectif = Math.Max(1, employeesCount)
                });

                await GeneratePlanningFromConfigAsync(new GeneratePlanningFromConfigDto
                {
                    SubServiceId = subId,
                    WeekCode = code,
                    WeeklyPlanningId = created.Id
                });

                result.Created++;
                result.Messages.Add($"SubService {subId}: brouillon créé.");
            }
            catch (Exception ex)
            {
                result.Errors++;
                result.Messages.Add($"SubService {subId}: {ex.Message}");
            }
        }

        var settingsEntity = await EnsureAutoGenerateSettingsEntityAsync();
        settingsEntity.LastRunAt = DateTime.UtcNow;
        settingsEntity.LastRunWeekCode = code;
        await _context.SaveChangesAsync();

        return result;
    }

    private async Task<PlanningAutoGenerateSettings> EnsureAutoGenerateSettingsEntityAsync()
    {
        var settings = await _context.PlanningAutoGenerateSettings
            .FirstOrDefaultAsync(s => s.Id == PlanningAutoGenerateSettings.SingletonId);

        if (settings != null) return settings;

        settings = new PlanningAutoGenerateSettings();
        _context.PlanningAutoGenerateSettings.Add(settings);
        await _context.SaveChangesAsync();
        return settings;
    }

    private static AutoGenerateSettingsDto MapAutoGenerateSettings(PlanningAutoGenerateSettings s)
    {
        var dto = new AutoGenerateSettingsDto
        {
            Enabled = s.Enabled,
            DayOfWeek = s.DayOfWeek,
            HourLocal = s.HourLocal,
            MinuteLocal = s.MinuteLocal,
            TimeZone = s.TimeZone,
            Target = s.Target,
            LastRunAt = s.LastRunAt,
            LastRunWeekCode = s.LastRunWeekCode,
            SenderFromEmail = s.SenderFromEmail,
            SenderDisplayName = s.SenderDisplayName,
        };
        PlanningSmtpSettings.WriteToDto(s, dto);
        PlanningMailApiSettings.WriteToDto(s, dto);
        return dto;
    }

    private static DateOnly GetTargetWeekMonday(string target)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var currentMonday = GetMonday(today);
        return string.Equals(target, "CurrentWeek", StringComparison.OrdinalIgnoreCase)
            ? currentMonday
            : currentMonday.AddDays(7);
    }

    private static DateOnly GetMonday(DateOnly date)
    {
        var diff = ((int)date.DayOfWeek + 6) % 7; // Monday=0
        return date.AddDays(-diff);
    }

    private static string FormatWeekCode(DateOnly monday)
    {
        var dt = monday.ToDateTime(TimeOnly.MinValue);
        var week = System.Globalization.ISOWeek.GetWeekOfYear(dt);
        var year = System.Globalization.ISOWeek.GetYear(dt);
        return $"{year}-W{week:D2}";
    }

    private static DateOnly ParseWeekCodeToMonday(string weekCode)
    {
        var parts = weekCode.Split('-');
        var year = int.Parse(parts[0]);
        var week = int.Parse(parts[1].Replace("W", "", StringComparison.OrdinalIgnoreCase));
        return DateOnly.FromDateTime(System.Globalization.ISOWeek.ToDateTime(year, week, DayOfWeek.Monday));
    }

    private static DateOnly GetCasablancaToday()
    {
        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById("Africa/Casablanca");
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                tz = TimeZoneInfo.FindSystemTimeZoneById("Morocco Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                tz = TimeZoneInfo.Utc;
            }
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
    }
}
