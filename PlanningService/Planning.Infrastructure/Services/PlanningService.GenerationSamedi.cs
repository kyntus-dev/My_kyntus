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

// Lot 4 (v165) : partie « GenerationSamedi » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // HELPERS — génération samedi (niveau contractuel)
    // ----------------------------------------------------
    private Task<ShiftAssignment?> GenerateSaturdayAssignmentFromConfigAsync(
        User employee,
        WeeklyPlanning planning,
        List<SubServiceShiftConfig> shiftConfigs,
        List<SaturdayGroup> saturdayGroups,
        int employeeIndex,
        Dictionary<int, int> beginnerHalfDaySlotCounts,
        IReadOnlyDictionary<int, List<int>> weekShiftHistoryByUser,
        IReadOnlyDictionary<int, User> usersById,
        IReadOnlyDictionary<int, int> saturdayShiftCountToday,
        IReadOnlyDictionary<int, SaturdayHistory> previousHistoryByUser)
    {
        var satGroup = saturdayGroups.FirstOrDefault(sg => sg.UserId == employee.Id);
        var orderedConfigs = shiftConfigs.OrderBy(s => s.StartTime).ThenBy(s => s.DisplayOrder).ToList();

        previousHistoryByUser.TryGetValue(employee.Id, out var previousHistory);
        var worksThisSaturday = ComputeSaturdayIntendedOn(
            employee, previousHistory, satGroup, planning.SaturdayGroupId);

        // Débutant / mode « tous les samedis 4h » : demi-journée, créneau auto équitable
        if (IsEveryHalfDaySaturday(employee))
        {
            if (orderedConfigs.Count == 0) return Task.FromResult<ShiftAssignment?>(null);

            var slot = PickBalancedHalfDaySlot(beginnerHalfDaySlotCounts);
            var shiftConfig = slot == 1 || orderedConfigs.Count == 1
                ? orderedConfigs[0]
                : orderedConfigs[Math.Min(1, orderedConfigs.Count - 1)];

            beginnerHalfDaySlotCounts[slot] = beginnerHalfDaySlotCounts.GetValueOrDefault(slot, 0) + 1;

            return Task.FromResult<ShiftAssignment?>(new ShiftAssignment
            {
                WeeklyPlanningId = planning.Id,
                UserId = employee.Id,
                SubServiceShiftConfigId = shiftConfig.Id,
                AssignedDate = planning.WeekStartDate.AddDays(5),
                DayOfWeek = DayOfWeekEnum.Saturday,
                IsSaturday = true,
                IsNewEmployee = true,
                IsHalfDaySaturday = true,
                SaturdaySlot = slot
            });
        }

        if (!worksThisSaturday)
            return Task.FromResult<ShiftAssignment?>(null);

        if (orderedConfigs.Count == 0)
            return Task.FromResult<ShiftAssignment?>(null);

        // v92 — Un agent à temps plein travaille un samedi sur deux : avec « + numéro de semaine », le
        // rang ne changeait jamais d'un de ses samedis à l'autre (même horaire, donc la même fin de service
        // à chaque fois). Le rang avance maintenant d'un cran à chaque samedi travaillé, sans rupture en fin
        // d'année. L'équilibrage d'après l'historique des samedis (RotationSamedi) affine ensuite.
        var shiftIndex = AlternanceSamedi.RangHoraireSamedi(
            employeeIndex, planning.WeekStartDate, orderedConfigs.Count);

        var fridayId = ShiftDispersionSelector.YesterdayShiftId(weekShiftHistoryByUser, employee.Id);
        var chosen = ShiftDispersionSelector.SelectSaturday(
            orderedConfigs,
            shiftIndex,
            fridayId,
            weekShiftHistoryByUser,
            employee.Id,
            usersById,
            saturdayShiftCountToday);

        return Task.FromResult<ShiftAssignment?>(new ShiftAssignment
        {
            WeeklyPlanningId = planning.Id,
            UserId = employee.Id,
            SubServiceShiftConfigId = chosen.Id,
            AssignedDate = planning.WeekStartDate.AddDays(5),
            DayOfWeek = DayOfWeekEnum.Saturday,
            IsSaturday = true,
            IsNewEmployee = false,
            IsHalfDaySaturday = false,
            SaturdaySlot = 0
        });
    }

    /// <summary>
    /// Tour de rotation samedi prévu (indépendant de férié / congé / présence réelle).
    /// Mode tous-samedis-4h → toujours ON ; G1/G2 prime sur l’historique (même groupe = même samedi).
    /// </summary>
    private static bool ComputeSaturdayIntendedOn(
        User employee,
        SaturdayHistory? previousHistory,
        SaturdayGroup? satGroup,
        int planningSaturdayGroupId)
    {
        if (IsEveryHalfDaySaturday(employee))
            return true;

        if (satGroup != null)
            return satGroup.GroupNumber == planningSaturdayGroupId;

        if (previousHistory != null)
            return !previousHistory.WorkedSaturday;

        // Pas de groupe ni d'historique → ON (assignation de groupe ensuite)
        return true;
    }

    /// <summary>Choisit le créneau demi-journée le moins chargé (égalité → 1).</summary>
    private static int PickBalancedHalfDaySlot(Dictionary<int, int> counts)
    {
        var c1 = counts.GetValueOrDefault(1, 0);
        var c2 = counts.GetValueOrDefault(2, 0);
        return c1 <= c2 ? 1 : 2;
    }

    /// <summary>
    /// Mode effectif : override superviseur, sinon défaut Niveau (1 → 4h tous, sinon alternance).
    /// </summary>
    // v99 : règle partagée avec le décompte des congés (CalendrierSamediAgent), pour qu'elles ne divergent jamais.
    private static int ResolveEffectiveSaturdayWorkMode(User employee) =>
        CalendrierSamediAgent.ModeEffectif(employee.SaturdayWorkMode, employee.Level);

    private static bool IsEveryHalfDaySaturday(User employee) =>
        ResolveEffectiveSaturdayWorkMode(employee) == (int)SaturdayWorkMode.EveryHalfDay;

    private static bool IsBeginnerLevel(User employee) => employee.Level == 1;

    /// <summary>
    /// Clés (userId, date) des demandes exceptionnelles Approved — pour tag DE à l'affichage.
    /// </summary>
    private async Task<HashSet<(int UserId, DateOnly Date)>> LoadExceptionalAppliedKeysAsync(
        string weekCode,
        int subServiceId)
    {
        var rows = await _context.PlanningExceptionalRequests
            .AsNoTracking()
            .Where(r =>
                r.WeekCode == weekCode
                && r.SubServiceId == subServiceId
                && r.RequestedShiftTemplateId != null // v212 : sans horaire, la demande n'est pas appliquée.
                && r.Status == PlanningExceptionalRequestStatus.Approved)
            .Select(r => new { r.RequesterUserId, r.RequestedDate })
            .ToListAsync();

        return rows.Select(r => (r.RequesterUserId, r.RequestedDate)).ToHashSet();
    }

    /// <summary>
    /// Charge les demandes exceptionnelles Approved et résout template → snapshot semaine.
    /// </summary>
    private async Task<Dictionary<(int UserId, DateOnly Date), SubServiceShiftConfig?>> LoadExceptionalShiftPinsAsync(
        string weekCode,
        int subServiceId,
        List<SubServiceShiftConfig> weekSnapshots)
    {
        var result = new Dictionary<(int UserId, DateOnly Date), SubServiceShiftConfig?>();

        var approved = await _context.PlanningExceptionalRequests
            .AsNoTracking()
            .Include(r => r.RequestedShiftTemplate)
            .Where(r =>
                r.WeekCode == weekCode
                && r.SubServiceId == subServiceId
                && r.Status == PlanningExceptionalRequestStatus.Approved)
            .ToListAsync();

        if (approved.Count == 0)
            return result;

        foreach (var req in approved)
        {
            // v212 — L'horaire demandé a été retiré de la cellule après l'approbation : la demande n'a plus d'horaire à
            // poser. L'agent suit la rotation normale (avant : toute la génération de la cellule échouait).
            if (req.RequestedShiftTemplate is not { } template) continue;
            var snapshot = weekSnapshots.FirstOrDefault(s =>
                                s.StartTime == template.StartTime
                                && string.Equals(s.Label, template.Label, StringComparison.OrdinalIgnoreCase))
                           ?? weekSnapshots.FirstOrDefault(s => s.StartTime == template.StartTime)
                           ?? weekSnapshots.FirstOrDefault(s => s.DisplayOrder == template.DisplayOrder);

            result[(req.RequesterUserId, req.RequestedDate)] = snapshot;
        }

        return result;
    }

    /// <summary>
    /// Pins renfort Selected (Filled) — appliqués au samedi sans toucher intended history.
    /// </summary>
    private async Task<Dictionary<(int UserId, DateOnly Date), SubServiceShiftConfig?>> LoadReinforcementShiftPinsAsync(
        string weekCode,
        int subServiceId,
        DateOnly saturdayDate,
        List<SubServiceShiftConfig> weekSnapshots)
    {
        var result = new Dictionary<(int UserId, DateOnly Date), SubServiceShiftConfig?>();

        var selected = await _context.PlanningReinforcementVolunteers
            .AsNoTracking()
            .Include(v => v.Request)
            .Include(v => v.SelectedShiftConfig)
            .Where(v =>
                v.Status == PlanningReinforcementVolunteerStatus.Selected
                && v.SelectedShiftConfigId != null
                && v.Request.WeekCode == weekCode
                && v.Request.SubServiceId == subServiceId
                && v.Request.SaturdayDate == saturdayDate
                && v.Request.Status == PlanningReinforcementRequestStatus.Filled)
            .ToListAsync();

        foreach (var vol in selected)
        {
            var template = vol.SelectedShiftConfig;
            if (template == null) continue;
            var snapshot = weekSnapshots.FirstOrDefault(s =>
                                s.StartTime == template.StartTime
                                && string.Equals(s.Label, template.Label, StringComparison.OrdinalIgnoreCase))
                           ?? weekSnapshots.FirstOrDefault(s => s.StartTime == template.StartTime)
                           ?? weekSnapshots.FirstOrDefault(s => s.DisplayOrder == template.DisplayOrder)
                           ?? (template.IsTemplate ? null : template);

            if (snapshot != null)
                result[(vol.UserId, saturdayDate)] = snapshot;
        }

        return result;
    }

    // v92 — « 2027-W01 » → « 2026-W53 » (l'ancien calcul renvoyait toujours W52).
    private static string GetPreviousWeekCode(string weekCode)
        => AlternanceSamedi.SemainePrecedente(weekCode);

    /// <summary>
    /// OBSOLETE — ne plus appeler. Les quotas prod (RequiredCount) sont figés ;
    /// la génération ne doit pas les réécrire pour « coller » à l'effectif.
    /// </summary>
    [Obsolete("Ne pas rescale les quotas à la génération — besoin prod figé.")]
    private static void RescaleShiftQuotasToEffectif(
        List<SubServiceShiftConfig> shiftConfigs, int employeeCount)
    {
        _ = shiftConfigs;
        _ = employeeCount;
        // No-op volontaire : 18 reste 18.
    }

    private void AssignBreakTimesFromConfig(
        List<ShiftAssignment> dayAssignments,
        List<SubServiceShiftConfig> shiftConfigs,
        int totalEmployees,
        PlateauBreakPacker.BreakFairnessCounters? fairnessCounters = null,
        IReadOnlySet<int>? specialCaseUserIds = null)
    {
        _ = totalEmployees;
        if (!dayAssignments.Any()) return;

        var configsById = shiftConfigs.ToDictionary(c => c.Id);
        var cellMinPresence = shiftConfigs.Count > 0
            ? BreakSlotPlanner.ClampMinPresence(shiftConfigs.First().MinPresencePercent)
            : 70;

        PlateauBreakPacker.AssignDayBreaks(
            dayAssignments, configsById, cellMinPresence, fairnessCounters, specialCaseUserIds);
    }

    /// <summary>
    /// Diversifie +3h / +4h / +5h entre collègues du même niveau (même shift / même jour)
    /// pour éviter qu'un pilote enchaîne les +3h pendant qu'un pair reste en +5h (ou l'inverse).
    /// Un swap n'est accepté que s'il conserve le seuil plateau (métrique P).
    /// Cas particuliers : jamais swap vers un break extrême (+3h/+5h).
    /// </summary>
    private static void RepairBreakOffsetDiversity(
        List<ShiftAssignment> assignments,
        List<SubServiceShiftConfig> shiftConfigs,
        IReadOnlyDictionary<int, User> usersById)
    {
        var configsById = shiftConfigs.ToDictionary(c => c.Id);
        var cellMinPresence = shiftConfigs.Count > 0
            ? BreakSlotPlanner.ClampMinPresence(shiftConfigs.First().MinPresencePercent)
            : 70;
        const int maxPasses = 60;

        for (var pass = 0; pass < maxPasses; pass++)
        {
            var earlyCounts = CountOffsetBucket(assignments, configsById, BreakSlotPlanner.BreakOffsetBucket.Early);
            var lateCounts = CountOffsetBucket(assignments, configsById, BreakSlotPlanner.BreakOffsetBucket.Late);
            var improved = false;

            var dayGroups = assignments
                .Where(a =>
                    !a.IsOnLeave && !a.IsHoliday
                    && a.SubServiceShiftConfigId != null
                    && a.BreakTime.HasValue)
                .GroupBy(a => a.AssignedDate)
                .OrderBy(g => g.Key);

            foreach (var day in dayGroups)
            {
                var dayList = day.ToList();
                var (ranges, breaks) = BuildDayPresenceSnapshot(dayList, configsById);

                for (var i = 0; i < dayList.Count; i++)
                {
                    for (var j = i + 1; j < dayList.Count; j++)
                    {
                        var a = dayList[i];
                        var b = dayList[j];
                        if (!usersById.TryGetValue(a.UserId, out var ua)
                            || !usersById.TryGetValue(b.UserId, out var ub)
                            || ua.Level != ub.Level)
                            continue;

                        if (!configsById.TryGetValue(a.SubServiceShiftConfigId!.Value, out var cfgA)
                            || !configsById.TryGetValue(b.SubServiceShiftConfigId!.Value, out var cfgB))
                            continue;

                        if (a.SubServiceShiftConfigId != b.SubServiceShiftConfigId)
                            continue;

                        var bucketA = BreakSlotPlanner.GetBreakOffsetBucket(cfgA.StartTime, a.BreakTime!.Value);
                        var bucketB = BreakSlotPlanner.GetBreakOffsetBucket(cfgB.StartTime, b.BreakTime!.Value);
                        if (bucketA == bucketB) continue;

                        if (!ShouldSwapForDiversity(
                                a.UserId, bucketA, b.UserId, bucketB, earlyCounts, lateCounts))
                            continue;

                        // Cas particulier : ne jamais recevoir un extrême via swap
                        if (ua.IsSpecialCase
                            && BreakSlotPlanner.IsExtremeCaseBreak(cfgB.StartTime, b.BreakTime!.Value))
                            continue;
                        if (ub.IsSpecialCase
                            && BreakSlotPlanner.IsExtremeCaseBreak(cfgA.StartTime, a.BreakTime!.Value))
                            continue;

                        var aBt = a.BreakTime;
                        var bBt = b.BreakTime;
                        a.BreakTime = bBt;
                        b.BreakTime = aBt;

                        var (_, breaksAfter) = BuildDayPresenceSnapshot(dayList, configsById);
                        if (!PlateauBreakPacker.DayRespectsPresence(ranges, breaksAfter, cellMinPresence)
                            && PlateauBreakPacker.DayRespectsPresence(ranges, breaks, cellMinPresence))
                        {
                            a.BreakTime = aBt;
                            b.BreakTime = bBt;
                            continue;
                        }

                        ApplyBucketCountDelta(earlyCounts, lateCounts, a.UserId, bucketA, bucketB);
                        ApplyBucketCountDelta(earlyCounts, lateCounts, b.UserId, bucketB, bucketA);
                        breaks = breaksAfter;
                        improved = true;
                    }
                }
            }

            if (!improved) break;
        }
    }

    /// <summary>
    /// Swap utile si l'un est plus chargé en Early (ou Late) que l'autre et que les buckets diffèrent.
    /// </summary>
    private static bool ShouldSwapForDiversity(
        int userA,
        BreakSlotPlanner.BreakOffsetBucket bucketA,
        int userB,
        BreakSlotPlanner.BreakOffsetBucket bucketB,
        Dictionary<int, int> earlyCounts,
        Dictionary<int, int> lateCounts)
    {
        var earlyA = earlyCounts.GetValueOrDefault(userA);
        var earlyB = earlyCounts.GetValueOrDefault(userB);
        var lateA = lateCounts.GetValueOrDefault(userA);
        var lateB = lateCounts.GetValueOrDefault(userB);

        // +3h répété vs +4h/+5h d'un pair moins chargé en Early
        if (bucketA == BreakSlotPlanner.BreakOffsetBucket.Early
            && bucketB != BreakSlotPlanner.BreakOffsetBucket.Early
            && earlyA > earlyB)
            return true;
        if (bucketB == BreakSlotPlanner.BreakOffsetBucket.Early
            && bucketA != BreakSlotPlanner.BreakOffsetBucket.Early
            && earlyB > earlyA)
            return true;

        // +5h répété vs +4h/+3h d'un pair moins chargé en Late
        if (bucketA == BreakSlotPlanner.BreakOffsetBucket.Late
            && bucketB != BreakSlotPlanner.BreakOffsetBucket.Late
            && lateA > lateB)
            return true;
        if (bucketB == BreakSlotPlanner.BreakOffsetBucket.Late
            && bucketA != BreakSlotPlanner.BreakOffsetBucket.Late
            && lateB > lateA)
            return true;

        return false;
    }

    private static void ApplyBucketCountDelta(
        Dictionary<int, int> earlyCounts,
        Dictionary<int, int> lateCounts,
        int userId,
        BreakSlotPlanner.BreakOffsetBucket from,
        BreakSlotPlanner.BreakOffsetBucket to)
    {
        if (from == BreakSlotPlanner.BreakOffsetBucket.Early)
            earlyCounts[userId] = Math.Max(0, earlyCounts.GetValueOrDefault(userId) - 1);
        else if (from == BreakSlotPlanner.BreakOffsetBucket.Late)
            lateCounts[userId] = Math.Max(0, lateCounts.GetValueOrDefault(userId) - 1);

        if (to == BreakSlotPlanner.BreakOffsetBucket.Early)
            earlyCounts[userId] = earlyCounts.GetValueOrDefault(userId) + 1;
        else if (to == BreakSlotPlanner.BreakOffsetBucket.Late)
            lateCounts[userId] = lateCounts.GetValueOrDefault(userId) + 1;
    }

    private static Dictionary<int, int> CountOffsetBucket(
        List<ShiftAssignment> assignments,
        IReadOnlyDictionary<int, SubServiceShiftConfig> configsById,
        BreakSlotPlanner.BreakOffsetBucket target)
    {
        var counts = new Dictionary<int, int>();
        foreach (var a in assignments)
        {
            if (!a.BreakTime.HasValue || a.SubServiceShiftConfigId == null) continue;
            if (a.IsOnLeave || a.IsHoliday) continue;
            if (!configsById.TryGetValue(a.SubServiceShiftConfigId.Value, out var cfg)) continue;
            if (BreakSlotPlanner.GetBreakOffsetBucket(cfg.StartTime, a.BreakTime.Value) != target)
                continue;
            counts[a.UserId] = counts.GetValueOrDefault(a.UserId) + 1;
        }

        return counts;
    }

    private static (
        List<PlateauBreakPacker.ShiftRange> Ranges,
        List<PlateauBreakPacker.BreakPlacement> Breaks)
        BuildDayPresenceSnapshot(
            List<ShiftAssignment> dayList,
            IReadOnlyDictionary<int, SubServiceShiftConfig> configsById)
    {
        var ranges = new List<PlateauBreakPacker.ShiftRange>();
        var breaks = new List<PlateauBreakPacker.BreakPlacement>();
        foreach (var a in dayList)
        {
            if (a.SubServiceShiftConfigId == null
                || !configsById.TryGetValue(a.SubServiceShiftConfigId.Value, out var cfg))
                continue;
            ranges.Add(new PlateauBreakPacker.ShiftRange(cfg.StartTime, cfg.EndTime));
            if (!a.BreakTime.HasValue) continue;
            var dur = cfg.BreakDurationMinutes > 0
                ? cfg.BreakDurationMinutes
                : BreakSlotPlanner.BreakDurationMinutes;
            breaks.Add(new PlateauBreakPacker.BreakPlacement(a.BreakTime.Value, dur));
        }
        return (ranges, breaks);
    }

    private static Dictionary<int, int> CountExtremeBreaks(
        List<ShiftAssignment> assignments,
        IReadOnlyDictionary<int, SubServiceShiftConfig> configsById)
    {
        var counts = new Dictionary<int, int>();
        foreach (var a in assignments)
        {
            if (!a.BreakTime.HasValue || a.SubServiceShiftConfigId == null) continue;
            if (a.IsOnLeave || a.IsHoliday) continue;
            if (!configsById.TryGetValue(a.SubServiceShiftConfigId.Value, out var cfg)) continue;
            if (!BreakSlotPlanner.IsExtremeCaseBreak(cfg.StartTime, a.BreakTime.Value)) continue;
            counts[a.UserId] = counts.GetValueOrDefault(a.UserId) + 1;
        }

        return counts;
    }

    // FindBestOpenSlot / PickLoadBalancedBreak retirés : packing via PlateauBreakPacker (métrique P).

    private static CoverageReportDto BuildCoverageReport(
        WeeklyPlanning planning,
        List<SubServiceShiftConfig> shiftConfigs,
        IReadOnlyDictionary<int, User>? usersById = null,
        IReadOnlyList<ShiftModeProfile>? modeProfiles = null)
    {
        var report = new CoverageReportDto();
        if (shiftConfigs.Count == 0)
            return report;

        usersById ??= planning.ShiftAssignments
            .Where(a => a.User != null)
            .GroupBy(a => a.UserId)
            .ToDictionary(g => g.Key, g => g.First().User);

        var modeTitleById = (modeProfiles ?? Array.Empty<ShiftModeProfile>())
            .GroupBy(p => p.Id)
            .ToDictionary(g => g.Key, g => g.First());
        foreach (var a in planning.ShiftAssignments)
        {
            if (a.ShiftModeProfile != null && !modeTitleById.ContainsKey(a.ShiftModeProfile.Id))
                modeTitleById[a.ShiftModeProfile.Id] = a.ShiftModeProfile;
        }

        var levelAnomalies = LevelBalanceEvaluator.Evaluate(
            planning.ShiftAssignments, shiftConfigs, usersById, usersById?.Values.ToList());
        report.LevelBalanceAnomalies = levelAnomalies;
        report.HasLevelBalanceAnomaly = levelAnomalies.Count > 0;
        foreach (var a in levelAnomalies)
            report.Warnings.Add(a.Message);

        if (usersById != null)
        {
            var configsById = shiftConfigs.ToDictionary(c => c.Id);
            foreach (var w in ShiftDispersionSelector.BuildDispersionWarnings(
                         planning.ShiftAssignments.ToList(), usersById, configsById))
                report.Warnings.Add(w);
        }

        var anomalyKeys = levelAnomalies
            .Select(a => (a.Date, a.ShiftConfigId))
            .ToHashSet();
        var anomalyDates = levelAnomalies.Select(a => a.Date).ToHashSet();

        var cellMinPresence = shiftConfigs[0].MinPresencePercent <= 0
            ? 0
            : Math.Clamp(shiftConfigs[0].MinPresencePercent, 50, 100);

        var dayNames = new[]
        {
            "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"
        };

        report.PlateauAvailabilityTargetPercent = cellMinPresence;

        var breakDurationMinutes = Math.Clamp(
            shiftConfigs.Select(c => c.BreakDurationMinutes <= 0 ? 60 : c.BreakDurationMinutes).DefaultIfEmpty(60).Max(),
            30,
            120);

        // Historique shifts Lun–Sam travaillés (rotation / dispersion)
        var weekByUser = planning.ShiftAssignments
            .Where(a =>
                !a.IsOnLeave
                && !a.IsHoliday
                && a.SubServiceShiftConfigId != null)
            .GroupBy(a => a.UserId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(a => a.AssignedDate).ToList());

        var weekRotationViolators = new HashSet<int>();
        foreach (var (userId, ordered) in weekByUser)
        {
            // KPI rotation semaine : uniquement pas 2 jours travaillés d'affilée au même shift
            // (le max 2× / semaine n'entre PAS dans le KPI).
            for (var k = 1; k < ordered.Count; k++)
            {
                if (ordered[k].SubServiceShiftConfigId == ordered[k - 1].SubServiceShiftConfigId)
                {
                    weekRotationViolators.Add(userId);
                    break;
                }
            }
        }

        var weekLevelOk = 0;
        var weekLevelEval = 0;
        var dailyPlateauValues = new List<decimal>();

        for (var i = 0; i < 6; i++)
        {
            var date = planning.WeekStartDate.AddDays(i);
            var dayName = dayNames[i];
            var daySynth = new DaySynthesisDto { Date = date, Day = dayName };

            daySynth.LeaveCount = planning.ShiftAssignments.Count(a =>
                a.AssignedDate == date && a.IsOnLeave);
            daySynth.HolidayCount = planning.ShiftAssignments.Count(a =>
                a.AssignedDate == date && a.IsHoliday);

            var dayPresent = planning.ShiftAssignments
                .Where(a =>
                    a.AssignedDate == date
                    && a.SubServiceShiftConfigId != null
                    && !a.IsOnLeave
                    && !a.IsHoliday)
                .ToList();
            daySynth.PresentCount = dayPresent.Count;

            // Timeline disponibilité + min = KPI plateau du jour
            var dayShiftConfigs = i == 5
                ? ShiftConfigScope.Saturday(shiftConfigs)
                : ShiftConfigScope.Weekday(shiftConfigs);
            if (dayShiftConfigs.Count == 0)
                dayShiftConfigs = shiftConfigs;

            daySynth.AvailabilityTimeline = BuildDayAvailabilityTimeline(
                dayPresent, dayShiftConfigs, breakDurationMinutes);
            daySynth.PlateauAvailabilityPercent = daySynth.AvailabilityTimeline.Count == 0
                ? 100m
                : daySynth.AvailabilityTimeline.Min(p => p.AvailabilityPercent);
            dailyPlateauValues.Add(daySynth.PlateauAvailabilityPercent);

            if (dayPresent.Any(a => a.ShiftModeProfileId.HasValue))
            {
                foreach (var modeId in dayPresent
                             .Where(a => a.ShiftModeProfileId.HasValue)
                             .Select(a => a.ShiftModeProfileId!.Value)
                             .Distinct()
                             .OrderBy(id => id))
                {
                    var modePresent = dayPresent
                        .Where(a => a.ShiftModeProfileId == modeId)
                        .ToList();
                    var modeConfigs = i == 5
                        ? ShiftConfigScope.Saturday(
                            shiftConfigs.Where(c => c.ShiftModeProfileId == modeId))
                        : ShiftConfigScope.Weekday(
                            shiftConfigs.Where(c => c.ShiftModeProfileId == modeId));
                    if (modeConfigs.Count == 0)
                        modeConfigs = dayShiftConfigs;

                    var modeTimeline = BuildDayAvailabilityTimeline(
                        modePresent, modeConfigs, breakDurationMinutes);
                    modeTitleById.TryGetValue(modeId, out var profile);
                    var target = profile?.MinPresencePercent ?? cellMinPresence;
                    daySynth.AvailabilityByMode.Add(new DayModeAvailabilityDto
                    {
                        ShiftModeProfileId = modeId,
                        ShiftModeTitle = profile?.Title ?? string.Empty,
                        TargetPercent = target <= 0
                            ? 0
                            : Math.Clamp(target, 50, 100),
                        PlateauAvailabilityPercent = modeTimeline.Count == 0
                            ? 100m
                            : modeTimeline.Min(p => p.AvailabilityPercent),
                        AvailabilityTimeline = modeTimeline
                    });
                }
            }

            // Présence min cellule : pic de pauses qui se chevauchent (durée 1h)
            var cellPresenceIssue = false;
            if (cellMinPresence > 0 && dayPresent.Count > 1)
            {
                var maxBreakAllowed = (int)Math.Floor(dayPresent.Count * (100 - cellMinPresence) / 100.0);
                if (maxBreakAllowed == 0)
                    maxBreakAllowed = 1;

                var breakStarts = dayPresent
                    .Where(a => a.BreakTime.HasValue)
                    .Select(a => a.BreakTime!.Value)
                    .ToList();
                var breakDur = breakDurationMinutes;
                var peak = 0;
                foreach (var start in breakStarts.Distinct())
                {
                    for (var t = start; t < start.AddMinutes(breakDur); t = t.AddMinutes(5))
                    {
                        var onBreak = breakStarts.Count(b =>
                            b <= t && b.AddMinutes(breakDur) > t);
                        if (onBreak > peak) peak = onBreak;
                    }
                }

                cellPresenceIssue = peak > maxBreakAllowed;

                if (cellPresenceIssue)
                {
                    report.HasUnderstaffing = true;
                    report.Warnings.Add(
                        $"{dayName} {date:dd/MM} — trop de pauses simultanées (présence min cellule {cellMinPresence} %, pic {peak}/{dayPresent.Count})");
                    var configsById = shiftConfigs.ToDictionary(c => c.Id);
                    foreach (var w in PlateauBreakPacker.BuildRestrictedBandWarnings(
                                 dayPresent, configsById, cellMinPresence, dayName, date))
                        report.Warnings.Add(w);
                }
            }

            if (i == 5)
            {
                daySynth.SaturdayBeginners = dayPresent.Count(a =>
                    usersById != null
                    && usersById.TryGetValue(a.UserId, out var u)
                    && u.Level == 1);
                daySynth.SaturdaySeniors = dayPresent.Count(a =>
                    usersById != null
                    && usersById.TryGetValue(a.UserId, out var u)
                    && u.Level >= 2);
            }

            var dayLevelOk = 0;
            var dayLevelEval = 0;

            foreach (var cfg in dayShiftConfigs.OrderBy(c => c.DisplayOrder))
            {
                var dayAssignments = planning.ShiftAssignments
                    .Where(a =>
                        a.AssignedDate == date
                        && a.SubServiceShiftConfigId == cfg.Id
                        && !a.IsOnLeave
                        && !a.IsHoliday)
                    .ToList();

                var assigned = dayAssignments.Count;
                var beginnerCount = dayAssignments.Count(a =>
                    usersById != null
                    && usersById.TryGetValue(a.UserId, out var u)
                    && u.Level == 1);
                var seniorCount = dayAssignments.Count(a =>
                    usersById != null
                    && usersById.TryGetValue(a.UserId, out var u)
                    && u.Level >= 2);

                var dayRequired = i == 5
                    ? ShiftDispersionSelector.EffectiveSaturdayQuota(cfg)
                    : cfg.RequiredCount;

                var staffingPct = dayRequired > 0
                    ? Math.Round((decimal)assigned / dayRequired * 100, 1)
                    : 100m;

                var understaffed = dayRequired > 0 && assigned < dayRequired;

                var hasLevel = anomalyKeys.Contains((date, cfg.Id))
                               || (i == 5 && anomalyDates.Contains(date));
                var isUnder = understaffed || cellPresenceIssue;

                // Équilibre niveau : créneaux Lun–Ven évalués (+ samedi si anomalie/présents)
                if (i < 5 || (i == 5 && (assigned > 0 || anomalyDates.Contains(date))))
                {
                    dayLevelEval++;
                    if (!hasLevel)
                        dayLevelOk++;
                }

                report.Items.Add(new CoverageDayShiftDto
                {
                    Date = date,
                    Day = dayName,
                    ShiftConfigId = cfg.Id,
                    ShiftLabel = cfg.Label,
                    ShiftKind = cfg.ShiftKind.ToString(),
                    RequiredCount = dayRequired,
                    AssignedCount = assigned,
                    MinPresencePercent = cellMinPresence,
                    PresencePercent = staffingPct,
                    IsUnderstaffed = isUnder,
                    HasLevelBalanceAnomaly = hasLevel,
                });

                daySynth.Shifts.Add(new DaySynthesisShiftDto
                {
                    ShiftConfigId = cfg.Id,
                    ShiftLabel = cfg.Label,
                    ShiftKind = cfg.ShiftKind.ToString(),
                    ShiftModeProfileId = cfg.ShiftModeProfileId,
                    ShiftModeTitle = cfg.ShiftModeProfileId is int mid
                        && modeTitleById.TryGetValue(mid, out var modeProf)
                        ? modeProf.Title
                        : null,
                    AssignedCount = assigned,
                    RequiredCount = dayRequired,
                    Delta = assigned - dayRequired,
                    BeginnerCount = beginnerCount,
                    SeniorCount = seniorCount,
                    IsUnderstaffed = isUnder,
                    HasLevelBalanceAnomaly = hasLevel
                });

                if (isUnder || hasLevel)
                    daySynth.HasAnyAnomaly = true;

                if (understaffed)
                {
                    report.HasUnderstaffing = true;
                    report.Warnings.Add(
                        $"{dayName} {date:dd/MM} — {cfg.Label}: {assigned}/{dayRequired} affectés (quota{(i == 5 ? " samedi 50%" : "")})");
                }
            }

            if (i < 5)
            {
                weekLevelOk += dayLevelOk;
                weekLevelEval += dayLevelEval;
                daySynth.LevelBalancePercent = dayLevelEval == 0
                    ? 100m
                    : Math.Round((decimal)dayLevelOk / dayLevelEval * 100, 1);
            }
            else
            {
                // Samedi : règle jour (débutant seul sans senior) + contribution semaine
                daySynth.LevelBalancePercent = anomalyDates.Contains(date) ? 0m : 100m;
                weekLevelEval++;
                if (!anomalyDates.Contains(date))
                    weekLevelOk++;
            }

            // Rotation locale du jour (Lun–Sam : ≠ veille + max2 cumul)
            if (dayPresent.Count > 0)
            {
                var okCount = 0;
                foreach (var a in dayPresent)
                {
                    if (!HasLocalRotationViolation(a, weekByUser, date))
                        okCount++;
                }

                daySynth.RotationCompliancePercent =
                    Math.Round((decimal)okCount / dayPresent.Count * 100, 1);
            }
            else
            {
                daySynth.RotationCompliancePercent = 100m;
            }

            // Cas extrêmes : pauses +3h / +5h (relatif au start, plafond métier)
            var configsByIdForBreaks = shiftConfigs.ToDictionary(c => c.Id);
            var extreme = 0;
            var extremeTier = 0;
            foreach (var a in dayPresent.Where(x => x.BreakTime.HasValue && x.SubServiceShiftConfigId != null))
            {
                if (!configsByIdForBreaks.TryGetValue(a.SubServiceShiftConfigId!.Value, out var cfg))
                    continue;
                var bt = a.BreakTime!.Value;
                if (BreakSlotPlanner.IsExtremeCaseBreak(cfg.StartTime, bt))
                    extreme++;
                if (BreakSlotPlanner.IsExtremeBreak(cfg.StartTime, bt))
                    extremeTier++;
            }

            daySynth.ExtremeBreakCount = extreme;
            daySynth.ExtremeTierBreakCount = extremeTier;

            report.DaySynthesis.Add(daySynth);
        }

        report.PlateauAvailabilityPercent = dailyPlateauValues.Count == 0
            ? 100m
            : dailyPlateauValues.Min();
        report.LevelBalancePercent = weekLevelEval == 0
            ? 100m
            : Math.Round((decimal)weekLevelOk / weekLevelEval * 100, 1);

        report.RotationEmployeesCount = weekByUser.Count;
        report.RotationViolatorsCount = weekRotationViolators.Count;
        report.RotationCompliancePercent = weekByUser.Count == 0
            ? 100m
            : Math.Round(
                (decimal)(weekByUser.Count - weekRotationViolators.Count) / weekByUser.Count * 100,
                1);

        report.ExtremeBreakCount = report.DaySynthesis.Sum(d => d.ExtremeBreakCount);
        report.ExtremeTierBreakCount = report.DaySynthesis.Sum(d => d.ExtremeTierBreakCount);

        // Rotation cas extrêmes : équité par niveau (écart max−min ≤ 1)
        ComputeExtremeRotationKpis(report, weekByUser, shiftConfigs, usersById);

        return report;
    }

    /// <summary>
    /// KPI fairness cas extrêmes : dans chaque niveau, si max−min des comptes +3h/+5h &gt; 1,
    /// les employés au-dessus du min du groupe sont des violators.
    /// </summary>
    private static void ComputeExtremeRotationKpis(
        CoverageReportDto report,
        Dictionary<int, List<ShiftAssignment>> weekByUser,
        List<SubServiceShiftConfig> shiftConfigs,
        IReadOnlyDictionary<int, User>? usersById)
    {
        if (usersById == null || usersById.Count == 0 || weekByUser.Count == 0)
        {
            report.ExtremeRotationCompliancePercent = 100m;
            report.ExtremeRotationEmployeesCount = weekByUser.Count;
            report.ExtremeRotationViolatorsCount = 0;
            return;
        }

        var configsById = shiftConfigs.ToDictionary(c => c.Id);
        var extremeCounts = new Dictionary<int, int>();
        foreach (var (userId, days) in weekByUser)
        {
            var n = 0;
            foreach (var a in days)
            {
                if (!a.BreakTime.HasValue || a.SubServiceShiftConfigId == null) continue;
                if (!configsById.TryGetValue(a.SubServiceShiftConfigId.Value, out var cfg)) continue;
                if (BreakSlotPlanner.IsExtremeCaseBreak(cfg.StartTime, a.BreakTime.Value))
                    n++;
            }

            extremeCounts[userId] = n;
        }

        var violators = new HashSet<int>();
        var evaluated = new HashSet<int>();

        foreach (var levelGroup in weekByUser.Keys
                     .Where(id => usersById.ContainsKey(id))
                     .GroupBy(id => usersById[id].Level))
        {
            var members = levelGroup.ToList();
            if (members.Count == 0) continue;

            foreach (var id in members)
                evaluated.Add(id);

            if (members.Count == 1)
                continue;

            var minC = members.Min(id => extremeCounts.GetValueOrDefault(id));
            var maxC = members.Max(id => extremeCounts.GetValueOrDefault(id));
            if (maxC - minC <= 1)
                continue;

            foreach (var id in members)
            {
                if (extremeCounts.GetValueOrDefault(id) > minC)
                    violators.Add(id);
            }
        }

        report.ExtremeRotationEmployeesCount = evaluated.Count;
        report.ExtremeRotationViolatorsCount = violators.Count;
        report.ExtremeRotationCompliancePercent = evaluated.Count == 0
            ? 100m
            : Math.Round(
                (decimal)(evaluated.Count - violators.Count) / evaluated.Count * 100,
                1);
    }

    private static List<DayAvailabilityPointDto> BuildDayAvailabilityTimeline(
        List<ShiftAssignment> dayPresent,
        List<SubServiceShiftConfig> shiftConfigs,
        int breakDurationMinutes)
    {
        var result = new List<DayAvailabilityPointDto>();
        if (dayPresent.Count == 0)
            return result;

        var configsById = shiftConfigs.ToDictionary(c => c.Id);
        var ranges = new List<(ShiftAssignment Assignment, TimeOnly Start, TimeOnly End)>();
        TimeOnly? windowStart = null;
        TimeOnly? windowEnd = null;

        foreach (var a in dayPresent)
        {
            if (a.SubServiceShiftConfigId is not int cfgId)
                continue;

            SubServiceShiftConfig? cfg = a.SubServiceShiftConfig;
            if (cfg == null && !configsById.TryGetValue(cfgId, out cfg))
                continue;

            ranges.Add((a, cfg.StartTime, cfg.EndTime));
            if (windowStart == null || cfg.StartTime < windowStart)
                windowStart = cfg.StartTime;
            if (windowEnd == null || cfg.EndTime > windowEnd)
                windowEnd = cfg.EndTime;
        }

        if (windowStart == null || windowEnd == null || windowStart >= windowEnd)
            return result;

        const int stepMinutes = 5;
        var t = new TimeOnly(windowStart.Value.Hour, (windowStart.Value.Minute / stepMinutes) * stepMinutes);
        while (t < windowEnd.Value)
        {
            var slotEnd = t.AddMinutes(stepMinutes);
            var presentAt = ranges.Count(r => r.Start <= t && r.End > t);
            if (presentAt > 0)
            {
                var onBreak = ranges.Count(r =>
                    r.Start <= t
                    && r.End > t
                    && r.Assignment.BreakTime.HasValue
                    && r.Assignment.BreakTime.Value < slotEnd
                    && r.Assignment.BreakTime.Value.AddMinutes(breakDurationMinutes) > t);
                var available = presentAt - onBreak;
                result.Add(new DayAvailabilityPointDto
                {
                    Time = t.ToString("HH:mm"),
                    PresentCount = presentAt,
                    OnBreakCount = onBreak,
                    AvailableCount = available,
                    AvailabilityPercent = Math.Round((decimal)available / presentAt * 100, 1)
                });
            }

            t = slotEnd;
        }

        return result;
    }

    /// <summary>
    /// Violation locale KPI : même shift que le jour travaillé précédent uniquement
    /// (le max 2× / semaine n'entre PAS dans le KPI).
    /// </summary>
    private static bool HasLocalRotationViolation(
        ShiftAssignment assignment,
        Dictionary<int, List<ShiftAssignment>> weekByUser,
        DateOnly date)
    {
        if (!weekByUser.TryGetValue(assignment.UserId, out var ordered))
            return false;

        var shiftId = assignment.SubServiceShiftConfigId;
        if (shiftId == null)
            return false;

        var prev = ordered.LastOrDefault(a => a.AssignedDate < date);
        return prev?.SubServiceShiftConfigId == shiftId;
    }

    private static List<TimeOnly> GenerateBreakSlots(TimeOnly rangeStart, TimeOnly rangeEnd)
    {
        var slots = new List<TimeOnly>();
        var current = rangeStart;

        while (current < rangeEnd)
        {
            slots.Add(current);
            current = current.AddMinutes(30);
        }

        if (!slots.Any()) slots.Add(rangeStart);
        return slots;
    }

    private static DayAssignmentDto MapToDayDtoNew(
     ShiftAssignment a,
     List<Conge>? conges = null,
     HashSet<(int UserId, DateOnly Date)>? exceptionalApplied = null)
    {
        // v62 : un motif d'absence saisi dans Présence (congé virtuel) s'affiche comme une absence,
        // même si la journée n'a pas encore été marquée en base (semaines passées, avant synchronisation).
        var surLeave = a.IsOnLeave
            || (!a.IsHoliday && conges != null && conges.Any(c =>
                c.Id == 0 && c.Reason == PresenceAbsencesPlanning.Raison
                && c.UserId == a.UserId && c.StartDate <= a.AssignedDate && c.EndDate >= a.AssignedDate));
        var label = a.IsHoliday ? "F�RI�"
                  : surLeave ? "CONG�"
                  : a.SubServiceShiftConfig?.Label
                    ?? a.Shift?.Label
                    ?? "�";

        var startTime = a.SubServiceShiftConfig?.StartTime.ToString("HH:mm")
                        ?? a.Shift?.StartTime.ToString("HH:mm")
                        ?? "";

        var endTime = a.SubServiceShiftConfig?.EndTime.ToString("HH:mm") ?? "";

        // v120 — horaires saisis à la main : ce sont eux qui s'affichent.
        var horairesManuels = !surLeave && !a.IsHoliday && a.HorairesManuels;
        if (horairesManuels)
        {
            startTime = a.HeureDebutManuelle!.Value.ToString("HH:mm");
            endTime = a.HeureFinManuelle!.Value.ToString("HH:mm");
        }

        // ? Trouver le type d'absence
        string? absenceType = null;
        if (surLeave && conges != null)
        {
            var conge = conges.FirstOrDefault(c =>
                c.UserId == a.UserId &&
                c.StartDate <= a.AssignedDate &&
                c.EndDate >= a.AssignedDate);
            absenceType = conge?.AbsenceType.ToString();
        }

        var isExceptional = a.IsExceptionalRequest
            || (exceptionalApplied != null
                && !surLeave
                && !a.IsHoliday
                && a.SubServiceShiftConfigId != null
                && exceptionalApplied.Contains((a.UserId, a.AssignedDate)));

        return new DayAssignmentDto
        {
            AssignmentId = a.Id,
            Day = a.DayOfWeek.ToString(),
            AssignedDate = a.AssignedDate,
            ShiftLabel = label,
            StartTime = startTime,
            EndTime = endTime,
            IsSaturday = a.IsSaturday,
            IsManagerOverride = a.IsManagerOverride,
            IsExceptionalRequest = isExceptional,
            IsReinforcement = a.IsReinforcement,
            BreakTime = surLeave ? null : a.BreakTime?.ToString("HH:mm"),
            IsOnLeave = surLeave,
            AbsenceType = absenceType, // ? NOUVEAU
            IsHalfDaySaturday = a.IsHalfDaySaturday,
            SaturdaySlot = a.SaturdaySlot,
            SlotLabel = a.SaturdaySlot == 1 ? "8h00-12h00"
                              : a.SaturdaySlot == 2 ? "12h00-16h00"
                              : string.Empty,
            IsHoliday = a.IsHoliday,
            HolidayName = a.IsHoliday
                ? FrenchHolidayHelper.GetHolidayName(a.AssignedDate)
                : string.Empty,
            ShiftModeProfileId = a.ShiftModeProfileId,
            ShiftModeTitle = a.ShiftModeProfile?.Title,
            IsModeOverride = a.IsModeOverride,
            HorairesManuels = horairesManuels
        };
    }
}
