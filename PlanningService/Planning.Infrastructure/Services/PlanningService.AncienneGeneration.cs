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

// Lot 4 (v165) : partie « AncienneGeneration » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // ANCIENNE G�N�RATION (gard�e pour compatibilit�)
    // ----------------------------------------------------
    public async Task<WeeklyPlanningResponseDto> GeneratePlanningAsync(GeneratePlanningDto dto)
    {
        var planning = await _context.WeeklyPlannings
            .Include(p => p.SubService)
            .Include(p => p.ShiftAssignments)
            .FirstOrDefaultAsync(p => p.Id == dto.WeeklyPlanningId)
            ?? throw new Exception("Planning introuvable.");
        // v131 — Planning saisi à la main (Facturation) : jamais généré.
        if (await Planning.Infrastructure.Services.PlanningManuel.PlanningManuelEquipes.EstManuelAsync(_context, planning.SubServiceId))
            throw new InvalidOperationException(Planning.Infrastructure.Services.PlanningManuel.PlanningManuelEquipes.MessageGeneration);

        await ValidatePlanningInputsAsync(planning.SubServiceId, planning.WeekStartDate, dto.TotalEffectif);
        planning.TotalEffectif = dto.TotalEffectif;

        var employees = await _context.Users
            .Where(u => u.SubServiceId == planning.SubServiceId && u.IsActive)
            .Where(PostesProduction.Planifiable)
            .OrderBy(u => u.EarlyShiftCount)
            .ToListAsync();

        if (employees.Count == 0)
            throw new InvalidOperationException("Ce service n'a aucun employ� actif.");

        var shifts = await _context.Shifts
            .OrderBy(s => s.StartTime)
            .ToListAsync();

        if (shifts.Count < 4)
            throw new InvalidOperationException(
                "Il faut au moins 4 shifts configur�s. Contactez l'administrateur.");

        await AutoAssignSaturdayGroupsAsync(planning.SubServiceId);

        var weekNumber = System.Globalization.ISOWeek.GetWeekOfYear(
            planning.WeekStartDate.ToDateTime(TimeOnly.MinValue));
        planning.SaturdayGroupId = weekNumber % 2 == 0 ? 1 : 2;
        await _context.SaveChangesAsync();

        _context.WeeklyShiftConfigs.RemoveRange(
            _context.WeeklyShiftConfigs.Where(c => c.WeeklyPlanningId == planning.Id));
        _context.ShiftAssignments.RemoveRange(
            _context.ShiftAssignments.Where(a => a.WeeklyPlanningId == planning.Id));

        var shiftConfigs = CalculateShiftQuotas(shifts, dto.TotalEffectif, planning.Id);
        _context.WeeklyShiftConfigs.AddRange(shiftConfigs);

        var userIds = employees.Select(e => e.Id).ToList();
        var saturdayGroups = await _context.SaturdayGroups
            .Where(sg => userIds.Contains(sg.UserId))
            .ToListAsync();

        var weekEnd = planning.WeekStartDate.AddDays(6);
        var conges = await _context.Conges
            .Where(c => userIds.Contains(c.UserId)
                     && c.Status == CongeStatus.Approved
                     && c.StartDate <= weekEnd
                     && c.EndDate >= planning.WeekStartDate)
            .ToListAsync();
        // v62 : motifs d'absence saisis dans Présence (arrêt maladie…) = journées sans shift.
        conges.AddRange(await PresenceAbsencesPlanning.CongesVirtuelsAsync(_context, userIds, planning.WeekStartDate, weekEnd));

        var assignments = new List<ShiftAssignment>();
        var weekDays = GetWeekDays(planning.WeekStartDate);

        for (int empIndex = 0; empIndex < employees.Count; empIndex++)
        {
            var employee = employees[empIndex];

            var recentShiftIds = await _context.ShiftAssignments
                .Where(a => a.UserId == employee.Id &&
                            a.ShiftId != null &&
                            a.WeeklyPlanning.WeekStartDate < planning.WeekStartDate)
                .OrderByDescending(a => a.AssignedDate)
                .Take(20)
                .Select(a => a.ShiftId!.Value)
                .ToListAsync();

            var employeeShiftRotation = GetEmployeeWeekRotation(shifts, empIndex, recentShiftIds);

            for (int dayIndex = 0; dayIndex < weekDays.Count; dayIndex++)
            {
                var (day, date) = weekDays[dayIndex];

                bool isOnLeave = conges.Any(c =>
                    c.UserId == employee.Id &&
                    c.StartDate <= date &&
                    c.EndDate >= date);

                if (isOnLeave)
                {
                    assignments.Add(new ShiftAssignment
                    {
                        WeeklyPlanningId = planning.Id,
                        UserId = employee.Id,
                        ShiftId = null,
                        AssignedDate = date,
                        DayOfWeek = day,
                        IsSaturday = false,
                        IsOnLeave = true,
                        IsNewEmployee = IsBeginnerLevel(employee)
                    });
                    continue;
                }

                var shiftId = employeeShiftRotation[dayIndex % shifts.Count];
                assignments.Add(new ShiftAssignment
                {
                    WeeklyPlanningId = planning.Id,
                    UserId = employee.Id,
                    ShiftId = shiftId,
                    AssignedDate = date,
                    DayOfWeek = day,
                    IsSaturday = false,
                    IsOnLeave = false,
                    IsNewEmployee = IsBeginnerLevel(employee)
                });

                if (shiftId == shifts.First().Id)
                    employee.EarlyShiftCount++;
            }

            var saturdayDate2 = planning.WeekStartDate.AddDays(5);
            bool isOnLeaveSat = conges.Any(c =>
                c.UserId == employee.Id &&
                c.StartDate <= saturdayDate2 &&
                c.EndDate >= saturdayDate2);

            if (!isOnLeaveSat)
            {
                var beginnerSlots = new Dictionary<int, int> { [1] = 0, [2] = 0 };
                // Compter les débutants déjà placés dans ce batch (boucle par employé)
                foreach (var a in assignments.Where(x => x.IsSaturday && x.IsHalfDaySaturday && x.SaturdaySlot is 1 or 2))
                    beginnerSlots[a.SaturdaySlot] = beginnerSlots.GetValueOrDefault(a.SaturdaySlot, 0) + 1;

                var satAssignment = GenerateSaturdayAssignment(
                    employee, planning, shifts, saturdayGroups, empIndex, beginnerSlots);
                if (satAssignment != null)
                    assignments.Add(satAssignment);
            }
        }

        _context.ShiftAssignments.AddRange(assignments);

        var allDays = assignments
            .Where(a => !a.IsSaturday && !a.IsOnLeave && a.ShiftId != null)
            .GroupBy(a => a.AssignedDate)
            .ToList();

        foreach (var dayGroup in allDays)
            AssignBreakTimes(dayGroup.ToList(), shifts, employees.Count);

        var saturdayAssignments = assignments
            .Where(a => a.IsSaturday && !a.IsOnLeave && a.ShiftId != null)
            .ToList();
        if (saturdayAssignments.Any())
            AssignBreakTimes(saturdayAssignments, shifts, employees.Count);

        await _context.SaveChangesAsync();

        return await GetPlanningByIdAsync(planning.Id)
            ?? throw new Exception("Erreur g�n�ration planning.");
    }

    public async Task SyncNewEmployeesAsync()
    {
        var threeMonthsAgo = DateTime.UtcNow.AddMonths(-3);
        var employees = await _context.Users.Where(u => u.IsActive).ToListAsync();

        foreach (var emp in employees)
        {
            if (emp.HireDate >= threeMonthsAgo && !emp.IsNewEmployee)
                emp.IsNewEmployee = true;
        }

        await _context.SaveChangesAsync();
    }

    public async Task AutoAssignSaturdayGroupsAsync(int subServiceId)
    {
        var employees = await _context.Users
            .Where(u => u.SubServiceId == subServiceId && u.IsActive)
            .OrderBy(u => u.Id)
            .ToListAsync();

        if (!employees.Any()) return;

        var existingUserIds = await _context.SaturdayGroups
            .Where(sg => employees.Select(e => e.Id).Contains(sg.UserId))
            .Select(sg => sg.UserId)
            .ToListAsync();

        var employeesWithoutGroup = employees
            .Where(e => !existingUserIds.Contains(e.Id))
            .ToList();

        if (!employeesWithoutGroup.Any()) return;

        var group1Count = await _context.SaturdayGroups
            .CountAsync(sg => existingUserIds.Contains(sg.UserId) && sg.GroupNumber == 1);
        var group2Count = await _context.SaturdayGroups
            .CountAsync(sg => existingUserIds.Contains(sg.UserId) && sg.GroupNumber == 2);

        foreach (var emp in employeesWithoutGroup)
        {
            var groupNumber = group1Count <= group2Count ? 1 : 2;
            _context.SaturdayGroups.Add(new SaturdayGroup
            {
                UserId = emp.Id,
                GroupNumber = groupNumber,
                IsNewEmployee = false,
                ManagerOverride = false,
                AssignedAt = DateTime.UtcNow,
                AssignedBy = 0
            });
            if (groupNumber == 1) group1Count++;
            else group2Count++;
        }

        await _context.SaveChangesAsync();
    }
    public async Task<MyPlanningDto?> GetMyCurrentPlanningAsync(int userId)
    {
        // Semaine calendaire courante (Casablanca), pas le dernier planning généré par RH.
        var today = GetCasablancaToday();

        // Chercher parmi les plannings publiés proches (pas seulement le dernier généré).
        var candidates = await _context.WeeklyPlannings
            .Include(p => p.SubService)
            .Include(p => p.ShiftAssignments)
                .ThenInclude(a => a.Shift)
            .Include(p => p.ShiftAssignments)
                .ThenInclude(a => a.SubServiceShiftConfig)
            .Include(p => p.ShiftAssignments)
                .ThenInclude(a => a.ShiftModeProfile)
            .Where(p => p.Status == PlanningStatus.Published
                     && p.ShiftAssignments.Any(a => a.UserId == userId))
            .OrderByDescending(p => p.WeekStartDate)
            .Take(20)
            .ToListAsync();

        var planning = candidates.FirstOrDefault(p =>
        {
            var end = p.WeekStartDate.AddDays(6);
            return today >= p.WeekStartDate && today <= end;
        });

        // Fallback : affectation datée aujourd'hui
        planning ??= candidates.FirstOrDefault(p =>
            p.ShiftAssignments.Any(a => a.UserId == userId && a.AssignedDate == today));

        if (planning == null) return null;

        var exceptionalApplied = await LoadExceptionalAppliedKeysAsync(
            planning.WeekCode, planning.SubServiceId);
        var absencesSemaine = await AbsencesAgentAsync(planning.ShiftAssignments.Where(a => a.UserId == userId).ToList());

        return new MyPlanningDto
        {
            WeeklyPlanningId = planning.Id,
            WeekCode = planning.WeekCode,
            WeekStartDate = planning.WeekStartDate,
            Status = planning.Status.ToString(),
            SubServiceName = planning.SubService.Name,
            Days = planning.ShiftAssignments
                .Where(a => a.UserId == userId)
                .OrderBy(a => a.AssignedDate)
                .Select(a => MapToDayDtoNew(a, absencesSemaine, exceptionalApplied))
                .ToList()
        };
    }

    // ----------------------------------------------------
    // HELPERS � ANCIEN SYST�ME
    // ----------------------------------------------------
    private static DayAssignmentDto MapToDayDto(ShiftAssignment a, Shift? shift) => new()
    {
        AssignmentId = a.Id,
        Day = a.DayOfWeek.ToString(),
        AssignedDate = a.AssignedDate,
        ShiftLabel = shift?.Label ?? "CONG�",
        StartTime = shift?.StartTime.ToString("HH:mm") ?? "",
        IsSaturday = a.IsSaturday,
        IsManagerOverride = a.IsManagerOverride,
        BreakTime = a.BreakTime?.ToString("HH:mm"),
        IsOnLeave = a.IsOnLeave,
        IsHalfDaySaturday = a.IsHalfDaySaturday,
        SaturdaySlot = a.SaturdaySlot,
        SlotLabel = a.SaturdaySlot == 1 ? "8h00-12h00"
                          : a.SaturdaySlot == 2 ? "12h00-16h00"
                          : string.Empty
    };

    private static ShiftConfigResponseNewDto MapToShiftConfigResponseDto(
        SubServiceShiftConfig c)
    {
        var slots = BreakSlotPlanner.ResolveBreakSlots(c);
        return new()
        {
            Id = c.Id,
            Label = c.Label,
            StartTime = c.StartTime.ToString("HH:mm"),
            EndTime = c.EndTime.ToString("HH:mm"),
            WorkHours = c.WorkHours,
            BreakRangeStart = c.BreakRangeStart.ToString("HH:mm"),
            BreakRangeEnd = c.BreakRangeEnd.ToString("HH:mm"),
            BreakDurationMinutes = c.BreakDurationMinutes,
            BreakSlots = slots.Select(s => s.ToString("HH:mm")).ToList(),
            IsCriticalCell = c.IsCriticalCell,
            RequiredCount = c.RequiredCount,
            Percentage = c.Percentage,
            MinPresencePercent = c.MinPresencePercent,
            DisplayOrder = c.DisplayOrder,
            ShiftKind = c.ShiftKind.ToString(),
            ShiftModeProfileId = c.ShiftModeProfileId,
            AppliesToSaturday = c.AppliesToSaturday
        };
    }

    private List<int> GetEmployeeWeekRotation(
        List<Shift> shifts, int employeeIndex, List<int> recentShiftIds)
    {
        var shiftUsageCount = shifts.ToDictionary(
            s => s.Id,
            s => recentShiftIds.Count(r => r == s.Id));

        var sortedShifts = shifts
            .OrderBy(s => shiftUsageCount[s.Id])
            .ThenBy(s => s.StartTime)
            .ToList();

        var rotation = new List<int>();
        var shiftCount = sortedShifts.Count;
        var offset = employeeIndex % shiftCount;

        for (int day = 0; day < 5; day++)
            rotation.Add(sortedShifts[(day + offset) % shiftCount].Id);

        return rotation;
    }

    private List<WeeklyShiftConfig> CalculateShiftQuotas(
        List<Shift> shifts, int totalEffectif, int planningId)
    {
        var configs = new List<WeeklyShiftConfig>();
        var baseCount = totalEffectif / shifts.Count;
        var remainder = totalEffectif % shifts.Count;

        for (int i = 0; i < shifts.Count; i++)
        {
            var count = baseCount + (i < remainder ? 1 : 0);
            configs.Add(new WeeklyShiftConfig
            {
                WeeklyPlanningId = planningId,
                ShiftId = shifts[i].Id,
                RequiredCount = count,
                Percentage = totalEffectif > 0
                    ? Math.Round((decimal)count / totalEffectif * 100, 1) : 0
            });
        }
        return configs;
    }

    private ShiftAssignment? GenerateSaturdayAssignment(
        User employee, WeeklyPlanning planning,
        List<Shift> shifts, List<SaturdayGroup> saturdayGroups, int employeeIndex,
        Dictionary<int, int> beginnerHalfDaySlotCounts)
    {
        var satGroup = saturdayGroups.FirstOrDefault(sg => sg.UserId == employee.Id);
        var orderedShifts = shifts.OrderBy(s => s.StartTime).ToList();

        if (IsEveryHalfDaySaturday(employee))
        {
            if (orderedShifts.Count == 0) return null;

            var slot = PickBalancedHalfDaySlot(beginnerHalfDaySlotCounts);
            var shiftId = slot == 1 || orderedShifts.Count == 1
                ? orderedShifts[0].Id
                : orderedShifts[Math.Min(1, orderedShifts.Count - 1)].Id;

            beginnerHalfDaySlotCounts[slot] = beginnerHalfDaySlotCounts.GetValueOrDefault(slot, 0) + 1;

            return new ShiftAssignment
            {
                WeeklyPlanningId = planning.Id,
                UserId = employee.Id,
                ShiftId = shiftId,
                AssignedDate = planning.WeekStartDate.AddDays(5),
                DayOfWeek = DayOfWeekEnum.Saturday,
                IsSaturday = true,
                IsNewEmployee = true,
                IsHalfDaySaturday = true,
                SaturdaySlot = slot
            };
        }

        if (satGroup == null) return null;
        if (satGroup.GroupNumber != planning.SaturdayGroupId) return null;

        var weekNumber = System.Globalization.ISOWeek.GetWeekOfYear(
            planning.WeekStartDate.ToDateTime(TimeOnly.MinValue));
        var shiftIndex = (employeeIndex + weekNumber) % orderedShifts.Count;

        return new ShiftAssignment
        {
            WeeklyPlanningId = planning.Id,
            UserId = employee.Id,
            ShiftId = orderedShifts[shiftIndex].Id,
            AssignedDate = planning.WeekStartDate.AddDays(5),
            DayOfWeek = DayOfWeekEnum.Saturday,
            IsSaturday = true,
            IsNewEmployee = false,
            IsHalfDaySaturday = false,
            SaturdaySlot = 0
        };
    }

    private void AssignBreakTimes(
        List<ShiftAssignment> dayAssignments, List<Shift> shifts, int totalEmployees)
    {
        if (!dayAssignments.Any()) return;
        int maxSimultaneous = Math.Max(1, (int)Math.Floor(totalEmployees * 0.30));
        var breakSlotUsage = new Dictionary<TimeOnly, int>();

        foreach (var group in dayAssignments.GroupBy(a => a.ShiftId))
        {
            var shift = shifts.First(s => s.Id == group.Key);
            var slots = GetBreakSlots(shift.StartTime);

            foreach (var assignment in group)
            {
                var bestSlot = slots
                    .OrderBy(slot => breakSlotUsage.GetValueOrDefault(slot, 0))
                    .First(slot => breakSlotUsage.GetValueOrDefault(slot, 0) < maxSimultaneous);

                assignment.BreakTime = bestSlot;
                breakSlotUsage[bestSlot] = breakSlotUsage.GetValueOrDefault(bestSlot, 0) + 1;
            }
        }
    }

    private static List<TimeOnly> GetBreakSlots(TimeOnly shiftStart)
    {
        var slots = new List<TimeOnly>();
        var earliest = shiftStart.AddHours(4);
        for (int h = 0; h < 4; h++)
            slots.Add(earliest.AddHours(h));
        return slots;
    }

    private async Task ValidatePlanningInputsAsync(int subServiceId, DateOnly weekStartDate, int totalEffectif)
    {
        if (weekStartDate.DayOfWeek != DayOfWeek.Monday)
            throw new InvalidOperationException("La semaine doit commencer un lundi.");

        if (totalEffectif <= 0)
            throw new InvalidOperationException("L'effectif total doit �tre sup�rieur � 0.");

        var subServiceExists = await _context.SubServices.AnyAsync(s => s.Id == subServiceId);
        if (!subServiceExists)
            throw new InvalidOperationException("Service introuvable.");

        var employeeCount = await _context.Users
            .CountAsync(u => u.SubServiceId == subServiceId && u.IsActive);

        if (employeeCount == 0)
            throw new InvalidOperationException("Ce service n'a aucun employ� actif.");

        if (totalEffectif > employeeCount)
            throw new InvalidOperationException(
                $"L'effectif ne peut pas d�passer {employeeCount} (employ�s actifs du service).");
    }

    // v92 — compteur de semaines continu : identique à la parité ISO jusqu'à 2026-S53 incluse,
    // puis l'alternance continue sans double samedi au passage d'année.
    private static int GetSaturdayGroupForWeek(DateOnly weekStart)
        => AlternanceSamedi.GroupePourSemaine(weekStart);

    /// <summary>
    /// G1 = samedi de la semaine ISO dont la parité correspond au groupe 1 ;
    /// G2 = l’autre samedi (courant ou suivant).
    /// </summary>
    public static (DateOnly Group1Saturday, DateOnly Group2Saturday) ResolveSaturdayGroupDates(DateOnly referenceDay)
    {
        var monday = MondayOfContainingWeek(referenceDay);
        var thisSaturday = monday.AddDays(5);
        var nextSaturday = monday.AddDays(12);
        return GetSaturdayGroupForWeek(monday) == 1
            ? (thisSaturday, nextSaturday)
            : (nextSaturday, thisSaturday);
    }

    private static DateOnly MondayOfContainingWeek(DateOnly day)
    {
        var delta = ((int)day.DayOfWeek + 6) % 7;
        return day.AddDays(-delta);
    }

    private static Dictionary<int, int> BuildModePatternSeeds(
        IReadOnlyList<User> employees,
        Dictionary<int, int>? employeeModeMap,
        Func<int, IReadOnlyList<SubServiceShiftConfig>> shiftsFor,
        int weekNumber)
    {
        if (employeeModeMap is null || employeeModeMap.Count == 0)
            return WeekShiftPatternAssigner.BuildSeeds(employees, shiftsFor, weekNumber);

        var seeds = new Dictionary<int, int>();
        foreach (var group in employees.GroupBy(e => employeeModeMap.GetValueOrDefault(e.Id)))
        {
            var roster = group.OrderBy(e => e.Id).ToList();
            foreach (var kv in WeekShiftPatternAssigner.BuildSeeds(roster, shiftsFor, weekNumber))
                seeds[kv.Key] = kv.Value;
        }

        return seeds;
    }

    private static Dictionary<int, SubServiceShiftConfig> AssignDayByMode(
        IReadOnlyList<User> available,
        Dictionary<int, int>? employeeModeMap,
        Func<int, IReadOnlyList<SubServiceShiftConfig>> shiftsFor,
        IReadOnlyDictionary<int, int> seeds,
        IReadOnlyDictionary<int, List<int>> weekHistory,
        IReadOnlyDictionary<int, User> usersById,
        IReadOnlyDictionary<int, SubServiceShiftConfig> pinsByUser,
        IReadOnlyList<SubServiceShiftConfig> orderedShifts)
    {
        if (employeeModeMap is null || employeeModeMap.Count == 0)
        {
            return WeekShiftPatternAssigner.AssignDay(
                available, shiftsFor, seeds, weekHistory, usersById, pinsByUser, orderedShifts);
        }

        var merged = new Dictionary<int, SubServiceShiftConfig>();
        foreach (var group in available.GroupBy(e => employeeModeMap.GetValueOrDefault(e.Id)))
        {
            var roster = group.ToList();
            if (roster.Count == 0)
                continue;

            var modeId = group.Key;
            var modeShifts = modeId == 0
                ? orderedShifts.ToList()
                : orderedShifts.Where(s => s.ShiftModeProfileId == modeId).ToList();
            if (modeShifts.Count == 0)
                modeShifts = orderedShifts.ToList();

            var modePins = new Dictionary<int, SubServiceShiftConfig>();
            foreach (var emp in roster)
            {
                if (pinsByUser.TryGetValue(emp.Id, out var pin) && pin != null)
                    modePins[emp.Id] = pin;
            }

            var part = WeekShiftPatternAssigner.AssignDay(
                roster, shiftsFor, seeds, weekHistory, usersById, modePins, modeShifts);
            foreach (var kv in part)
                merged[kv.Key] = kv.Value;
        }

        return merged;
    }

    /// <summary>
    /// v64 — Quotas du jour ajustés à l'effectif disponible, mode par mode (null si aucun ajustement).
    /// Même découpage que <see cref="AssignDayByMode"/> : sans plan de modes, un seul groupe.
    /// </summary>
    private static Dictionary<int, int>? QuotasCouvertureDuJour(
        IReadOnlyList<User> available,
        Dictionary<int, int>? employeeModeMap,
        IReadOnlyList<SubServiceShiftConfig> orderedShifts)
    {
        if (orderedShifts.Count == 0) return null;
        Dictionary<int, int>? resultat = null;
        void Fusionner(Dictionary<int, int>? part)
        {
            if (part is null) return;
            resultat ??= new Dictionary<int, int>();
            foreach (var (id, n) in part) resultat[id] = n;
        }

        if (employeeModeMap is null || employeeModeMap.Count == 0)
        {
            Fusionner(CouvertureAbsences.QuotasDuJour(orderedShifts, available.Count));
            return resultat;
        }
        foreach (var groupe in available.GroupBy(e => employeeModeMap.GetValueOrDefault(e.Id)))
        {
            // Agents sans mode : ils piochent dans tous les créneaux, pas de quota propre à ajuster.
            if (groupe.Key == 0) continue;
            var creneaux = orderedShifts.Where(s => s.ShiftModeProfileId == groupe.Key).ToList();
            if (creneaux.Count == 0) continue;
            Fusionner(CouvertureAbsences.QuotasDuJour(creneaux, groupe.Count()));
        }
        return resultat;
    }

    /// <summary>
    /// v64 — Rotation équitable des fins de journée : charge historique (8 semaines) puis échanges.
    /// v92 — Le samedi est d'abord équilibré à son tour (26 semaines d'historique de samedis), puis la
    /// semaine tient compte de la fin de service du samedi, et aucun agent ne cumule deux fins de service
    /// de plus qu'un collègue du même niveau quand un échange permis peut l'éviter.
    /// </summary>
    private async Task EquilibrerFinsDeJourneeAsync(
        WeeklyPlanning planning,
        List<ShiftAssignment> assignments,
        IReadOnlyList<ShiftAssignment> figees,
        IReadOnlyList<SubServiceShiftConfig> shiftConfigs,
        IReadOnlyDictionary<int, User> usersById,
        DateOnly? depuis)
    {
        var configs = shiftConfigs.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        if (configs.Count < 2) return;

        var semaine = assignments.Concat(figees.Where(f => !assignments.Any(a => a.UserId == f.UserId && a.AssignedDate == f.AssignedDate))).ToList();
        var parMode = configs.Values.Any(c => c.ShiftModeProfileId != null)
            ? configs.Values.GroupBy(c => c.ShiftModeProfileId ?? 0).Select(g => g.ToDictionary(c => c.Id)).ToList()
            : new List<Dictionary<int, SubServiceShiftConfig>> { configs };

        // ── 1. Samedi (v92) ──────────────────────────────────────────────────────────────────
        var samedisATraiter = assignments.Where(a => a.IsSaturday && !RotationSamedi.Figee(a)).ToList();
        if (samedisATraiter.Count > 0)
        {
            var idsSamedi = samedisATraiter.Select(a => a.UserId).Distinct().ToList();
            var debutSamedis = planning.WeekStartDate.AddDays(-182);
            var samedisPasses = await _context.ShiftAssignments.AsNoTracking()
                .Where(a => idsSamedi.Contains(a.UserId)
                            && a.AssignedDate >= debutSamedis
                            && a.AssignedDate < planning.WeekStartDate
                            && a.IsSaturday && !a.IsOnLeave && !a.IsHoliday && !a.IsHalfDaySaturday
                            && a.SubServiceShiftConfigId != null)
                .Select(a => new
                {
                    a.UserId,
                    a.WeeklyPlanningId,
                    a.AssignedDate,
                    a.SubServiceShiftConfig!.StartTime,
                    a.SubServiceShiftConfig.WorkHours,
                    a.SubServiceShiftConfig.BreakDurationMinutes,
                })
                .ToListAsync();
            var (historiqueSamedi, dernierSamedi) = RotationSamedi.Charges(samedisPasses.Select(p =>
                new RotationSamedi.SamediPasse(
                    p.UserId, p.WeeklyPlanningId, p.AssignedDate,
                    p.StartTime.Hour * 60 + p.StartTime.Minute + p.WorkHours * 60 + Math.Max(0, p.BreakDurationMinutes))));

            foreach (var modeConfigs in parMode)
            {
                var configsSamedi = ShiftConfigScope.Saturday(modeConfigs.Values).ToDictionary(c => c.Id);
                // v120 — la fin de service du samedi est toujours tenue (figées comprises dans la couverture),
                // avant la rotation, qui peut ensuite l'échanger entre agents du même niveau.
                RotationSamedi.GarantirFinDeService(
                    semaine.Where(a => a.IsSaturday && a.SubServiceShiftConfigId is int sid && configsSamedi.ContainsKey(sid)).ToList(),
                    semaine, configsSamedi, usersById, historiqueSamedi);
                RotationSamedi.Equilibrer(
                    samedisATraiter.Where(a => a.SubServiceShiftConfigId is int id && configsSamedi.ContainsKey(id)).ToList(),
                    semaine, configsSamedi, usersById, historiqueSamedi, dernierSamedi);
            }
        }

        // Fin de service du samedi de cette semaine (régénéré ou figé), pour la semaine qui suit.
        var chargeSamedi = new Dictionary<int, double>();
        var finsSamedi = new Dictionary<int, int>();
        foreach (var modeConfigs in parMode)
        {
            var configsSamedi = ShiftConfigScope.Saturday(modeConfigs.Values);
            var poidsSamedi = RotationFinJournee.Poids(configsSamedi);
            var finsDuSamedi = RotationFinJournee.HorairesDeFin(configsSamedi);
            foreach (var a in semaine.Where(x => x.IsSaturday && !x.IsOnLeave && !x.IsHoliday && !x.IsHalfDaySaturday
                                                 && x.SubServiceShiftConfigId is int id && poidsSamedi.ContainsKey(id)))
            {
                var id = a.SubServiceShiftConfigId!.Value;
                chargeSamedi[a.UserId] = chargeSamedi.GetValueOrDefault(a.UserId) + poidsSamedi[id];
                if (finsDuSamedi.Contains(id))
                    finsSamedi[a.UserId] = finsSamedi.GetValueOrDefault(a.UserId) + 1;
            }
        }

        // ── 2. Lundi → vendredi ──────────────────────────────────────────────────────────────
        var aTraiter = assignments
            .Where(a => !a.IsSaturday && (depuis is null || a.AssignedDate >= depuis.Value))
            .ToList();
        if (aTraiter.Count == 0) return;

        var ids = aTraiter.Select(a => a.UserId).Distinct().ToList();
        var debutHistorique = planning.WeekStartDate.AddDays(-56);
        var passees = await _context.ShiftAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.UserId)
                        && a.AssignedDate >= debutHistorique
                        && a.AssignedDate < planning.WeekStartDate
                        && !a.IsSaturday && !a.IsOnLeave && !a.IsHoliday
                        && a.SubServiceShiftConfigId != null)
            .Select(a => new
            {
                a.UserId,
                a.WeeklyPlanningId,
                a.SubServiceShiftConfig!.StartTime,
                a.SubServiceShiftConfig.WorkHours,
                a.SubServiceShiftConfig.BreakDurationMinutes,
            })
            .ToListAsync();
        // Charge passée : écart entre la fin de chaque journée et la fin moyenne des horaires de sa semaine.
        var historique = new Dictionary<int, double>();
        foreach (var semainePassee in passees.GroupBy(p => p.WeeklyPlanningId))
        {
            double Fin(TimeOnly debut, int heures, int pause) => debut.Hour * 60 + debut.Minute + heures * 60 + Math.Max(0, pause);
            var moyenne = semainePassee
                .Select(p => (p.StartTime, p.WorkHours, p.BreakDurationMinutes)).Distinct()
                .Average(p => Fin(p.StartTime, p.WorkHours, p.BreakDurationMinutes));
            foreach (var p in semainePassee)
                historique[p.UserId] = historique.GetValueOrDefault(p.UserId)
                                       + (Fin(p.StartTime, p.WorkHours, p.BreakDurationMinutes) - moyenne) / 60.0;
        }

        foreach (var modeConfigs in parMode)
        {
            var duMode = aTraiter.Where(a => a.SubServiceShiftConfigId is int id && modeConfigs.ContainsKey(id)).ToList();
            RotationFinJournee.Equilibrer(duMode, semaine, modeConfigs, usersById, historique, chargeSamedi);
            RotationFinJournee.LisserFinsDeService(duMode, semaine, modeConfigs, usersById, finsSamedi);
        }
    }

    private static List<SubServiceShiftConfig> CloneWithRequiredCounts(
        IEnumerable<SubServiceShiftConfig> configs,
        Func<SubServiceShiftConfig, int> requiredOf)
        => configs.Select(c => new SubServiceShiftConfig
        {
            Id = c.Id,
            SubServiceId = c.SubServiceId,
            Label = c.Label,
            StartTime = c.StartTime,
            WorkHours = c.WorkHours,
            RequiredCount = requiredOf(c),
            DisplayOrder = c.DisplayOrder,
            ShiftKind = c.ShiftKind,
            ShiftModeProfileId = c.ShiftModeProfileId,
            IsTemplate = c.IsTemplate,
            AppliesToSaturday = c.AppliesToSaturday,
            // v64 : clones fidèles (couverture des absences) — criticité et pause conservées.
            IsCriticalCell = c.IsCriticalCell,
            BreakDurationMinutes = c.BreakDurationMinutes,
            BreakRangeStart = c.BreakRangeStart,
            BreakRangeEnd = c.BreakRangeEnd,
            BreakSlotsJson = c.BreakSlotsJson,
            WeekCode = c.WeekCode,
            WeekStartDate = c.WeekStartDate,
        }).ToList();

    private static void RebalanceSaturdayModeQuotas(
        List<ShiftAssignment> assignments,
        IReadOnlyList<User> employees,
        Dictionary<int, int>? employeeModeMap,
        Func<int, List<SubServiceShiftConfig>> shiftsFor,
        IReadOnlyList<SubServiceShiftConfig> orderedShifts,
        IReadOnlyDictionary<int, User> usersById,
        Dictionary<int, List<int>> weekHistory)
    {
        var satWork = assignments
            .Where(a => a.IsSaturday && !a.IsOnLeave && !a.IsHoliday && a.SubServiceShiftConfigId != null)
            .ToList();
        if (satWork.Count == 0)
            return;

        void RebalanceGroup(
            List<ShiftAssignment> group,
            IReadOnlyList<SubServiceShiftConfig> modeShifts)
        {
            var satShifts = CloneWithRequiredCounts(
                modeShifts, ShiftDispersionSelector.EffectiveSaturdayQuota);
            var satById = satShifts.ToDictionary(s => s.Id);
            var assigned = new Dictionary<int, SubServiceShiftConfig>();
            var pins = new Dictionary<int, SubServiceShiftConfig>();
            foreach (var a in group)
            {
                if (!satById.TryGetValue(a.SubServiceShiftConfigId!.Value, out var cfg))
                    continue;
                assigned[a.UserId] = cfg;
                if (a.IsManagerOverride || a.IsHalfDaySaturday)
                    pins[a.UserId] = cfg;
            }

            if (assigned.Count == 0)
                return;

            var historyFri = new Dictionary<int, List<int>>();
            foreach (var uid in assigned.Keys)
            {
                if (!weekHistory.TryGetValue(uid, out var hist) || hist.Count == 0)
                    continue;
                historyFri[uid] = hist.Take(hist.Count - 1).ToList();
            }

            IReadOnlyList<SubServiceShiftConfig> Allowed(int id) =>
                CloneWithRequiredCounts(shiftsFor(id), ShiftDispersionSelector.EffectiveSaturdayQuota);

            WeekShiftPatternAssigner.RebalanceToQuotas(
                assigned, Allowed, historyFri, usersById, pins, satShifts);

            foreach (var a in group)
            {
                if (pins.ContainsKey(a.UserId))
                    continue;
                if (!assigned.TryGetValue(a.UserId, out var neu))
                    continue;
                a.SubServiceShiftConfigId = neu.Id;
                if (neu.ShiftModeProfileId.HasValue)
                    a.ShiftModeProfileId = neu.ShiftModeProfileId;
                if (weekHistory.TryGetValue(a.UserId, out var hist) && hist.Count > 0)
                    hist[^1] = neu.Id;
            }
        }

        if (employeeModeMap is { Count: > 0 })
        {
            foreach (var group in satWork.GroupBy(a => employeeModeMap.GetValueOrDefault(a.UserId)))
            {
                var modeShifts = group.Key == 0
                    ? orderedShifts.ToList()
                    : orderedShifts.Where(s => s.ShiftModeProfileId == group.Key).ToList();
                if (modeShifts.Count == 0)
                    modeShifts = orderedShifts.ToList();
                RebalanceGroup(group.ToList(), modeShifts);
            }
        }
        else
        {
            RebalanceGroup(satWork, orderedShifts);
        }
    }

    private static List<(DayOfWeekEnum day, DateOnly date)> GetWeekDays(DateOnly weekStart)
        => new()
        {
            (DayOfWeekEnum.Monday,    weekStart),
            (DayOfWeekEnum.Tuesday,   weekStart.AddDays(1)),
            (DayOfWeekEnum.Wednesday, weekStart.AddDays(2)),
            (DayOfWeekEnum.Thursday,  weekStart.AddDays(3)),
            (DayOfWeekEnum.Friday,    weekStart.AddDays(4)),
        };

    public async Task<IReadOnlyList<EquipePlanningSummaryDto>> GetEquipePlanningsByAuthUserIdAsync(int authUserId)
    {
        // Prefer AuthUserId; fall back to planning User.Id (legacy session id).
        var manager = await _context.Users
            .AsNoTracking()
            .Include(u => u.ManagedSubServices)
            .Include(u => u.ManagedServices)
            .FirstOrDefaultAsync(u => u.AuthUserId == authUserId);

        if (manager is null)
        {
            manager = await _context.Users
                .AsNoTracking()
                .Include(u => u.ManagedSubServices)
                .Include(u => u.ManagedServices)
                .FirstOrDefaultAsync(u => u.Id == authUserId);
        }

        if (manager is null)
            return [];

        // Périmètre Managed* uniquement — pas de repli SubServiceId (appartenance ≠ responsabilité).
        var subServiceIds = (await _perimeter.GetManagedSubServiceIdsAsync(manager)).ToList();

        if (subServiceIds.Count == 0)
            return [];

        // v134 — Avant : les 10 derniers plannings de TOUT le périmètre. Un chef de projet de plusieurs pôles
        // (118 plannings publiés) ne voyait que 10 unités : le pôle Technicien disparaissait de « Planning de
        // l'équipe » et des renforts samedi. Désormais : les derniers plannings publiés de CHAQUE unité active.
        var unitesActives = await _context.SubServices
            .AsNoTracking()
            .Where(ss => subServiceIds.Contains(ss.Id)
                         && !ss.IsArchived
                         && (ss.Service == null || !ss.Service.IsArchived)
                         && (ss.Service == null || ss.Service.Floor == null || !ss.Service.Floor.IsArchived))
            .Select(ss => ss.Id)
            .ToListAsync();
        if (unitesActives.Count == 0)
            return [];
        var publies = await _context.WeeklyPlannings
            .AsNoTracking()
            .Where(p => unitesActives.Contains(p.SubServiceId) && p.Status == PlanningStatus.Published)
            .Select(p => new { p.Id, p.SubServiceId, p.WeekStartDate })
            .ToListAsync();
        var retenus = EquipePlanningsSelection.Choisir(
            publies.Select(p => (p.Id, p.SubServiceId, p.WeekStartDate)).ToList());
        if (retenus.Count == 0)
            return [];

        // One light query — no GetPlanningByIdAsync / coverage / timelines.
        var summaries = await _context.WeeklyPlannings
            .AsNoTracking()
            .Where(p => retenus.Contains(p.Id))
            .OrderByDescending(p => p.WeekStartDate)
            .ThenBy(p => p.SubService != null ? p.SubService.Name : string.Empty)
            .Select(p => new EquipePlanningSummaryDto
            {
                Id = p.Id,
                WeekCode = p.WeekCode,
                WeekStartDate = p.WeekStartDate,
                Status = p.Status.ToString(),
                SubServiceId = p.SubServiceId,
                SubServiceName = p.SubService != null ? p.SubService.Name : string.Empty,
                EmployeeCount = p.ShiftAssignments.Select(a => a.UserId).Distinct().Count()
            })
            .ToListAsync();

        await FillAssignedUserIdsAsync(summaries);
        return summaries;
    }

    private async Task FillAssignedUserIdsAsync(List<EquipePlanningSummaryDto> summaries)
    {
        if (summaries.Count == 0) return;

        var planningIds = summaries.Select(s => s.Id).ToList();
        var rows = await _context.ShiftAssignments
            .AsNoTracking()
            .Where(a => planningIds.Contains(a.WeeklyPlanningId))
            .Select(a => new { a.WeeklyPlanningId, a.UserId })
            .Distinct()
            .ToListAsync();

        var byPlanning = rows
            .GroupBy(r => r.WeeklyPlanningId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.UserId).Distinct().ToList());

        foreach (var s in summaries)
            s.AssignedUserIds = byPlanning.GetValueOrDefault(s.Id) ?? [];
    }
}
