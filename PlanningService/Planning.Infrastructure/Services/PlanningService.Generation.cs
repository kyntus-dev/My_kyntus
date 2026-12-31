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

// Lot 4 (v165) : partie « Generation » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // GÉNÉRER DEPUIS LA CONFIG
    // ----------------------------------------------------
    public async Task<WeeklyPlanningResponseDto> GeneratePlanningFromConfigAsync(
       GeneratePlanningFromConfigDto dto)
    {
        // v64 : la génération est tracée en bloc (journal d'actions) ; ses journées et la copie des
        // horaires de la semaine ne sont pas tracées une à une.
        using var silenceJournal = Planning.Infrastructure.Persistence.JournalActions.JournalScope.Silence(
            typeof(ShiftAssignment), typeof(SubServiceShiftConfig), typeof(WeeklyShiftConfig));
        var planning = await _context.WeeklyPlannings
            .Include(p => p.SubService)
            .FirstOrDefaultAsync(p => p.Id == dto.WeeklyPlanningId)
            ?? throw new Exception("Planning introuvable.");

        var weekCode = string.IsNullOrWhiteSpace(dto.WeekCode) ? planning.WeekCode : dto.WeekCode!;
        var subServiceId = dto.SubServiceId > 0 ? dto.SubServiceId : planning.SubServiceId;
        // v131 — Planning saisi à la main (Facturation) : jamais généré ni régénéré.
        if (await Planning.Infrastructure.Services.PlanningManuel.PlanningManuelEquipes.EstManuelAsync(_context, subServiceId))
            throw new InvalidOperationException(Planning.Infrastructure.Services.PlanningManuel.PlanningManuelEquipes.MessageGeneration);
        var wasPublished = planning.Status == PlanningStatus.Published;
        var weekSaturday = planning.WeekStartDate.AddDays(5);

        var regenerateFrom = dto.RegenerateFromDate;
        if (!regenerateFrom.HasValue)
        {
            var earliest = PlanningRegenWindow.GetEarliestRegenerableDate(DateTime.Now);
            // Semaine en cours (jours déjà passés / gelés) → toujours partielle, Draft ou Published
            if (earliest <= weekSaturday && earliest > planning.WeekStartDate)
                regenerateFrom = earliest;
            else if (wasPublished)
                regenerateFrom = earliest;
        }

        var isPartial = regenerateFrom.HasValue;
        if (isPartial && regenerateFrom!.Value > weekSaturday)
        {
            throw new InvalidOperationException(
                $"Deadline {PlanningRegenWindow.CutoffHour}h — demain figé, aucun jour restant à régénérer dans cette semaine.");
        }

        var frozenSnapshot = new List<ShiftAssignment>();
        IDbContextTransaction? tx = null;
        try
        {
        if (_context.Database.IsRelational())
            tx = await _context.Database.BeginTransactionAsync();

        if (isPartial)
        {
            // Snapshot mémoire pour seeder la dispersion uniquement — les lignes passées restent en base.
            var frozen = await _context.ShiftAssignments
                .AsNoTracking()
                .Where(a => a.WeeklyPlanningId == planning.Id
                            && a.AssignedDate < regenerateFrom!.Value)
                .ToListAsync();
            frozenSnapshot = frozen.Select(CloneShiftAssignment).ToList();

            var toRemoveQuery = await _context.ShiftAssignments
                .Where(a => a.WeeklyPlanningId == planning.Id
                            && a.AssignedDate >= regenerateFrom!.Value)
                .ToListAsync();

            // Overrides de mode (switch) et corrections RH : conserver, ne pas régénérer
            var pinned = toRemoveQuery.Where(a => a.IsModeOverride || a.IsManagerOverride).ToList();
            frozenSnapshot.AddRange(pinned.Select(CloneShiftAssignment));
            var toRemove = toRemoveQuery.Where(a => !a.IsModeOverride && !a.IsManagerOverride).ToList();
            _context.ShiftAssignments.RemoveRange(toRemove);
            await _context.SaveChangesAsync();

            await EnsureWeekSnapshotAsync(subServiceId, weekCode, planning.WeekStartDate, forceRefresh: false);
        }
        else
        {
            // Régénération brouillon / full : retirer les assignments avant refresh snapshot (FK)
            var forceRefresh = planning.Status == PlanningStatus.Draft;
            if (forceRefresh)
            {
                _context.ShiftAssignments.RemoveRange(
                    _context.ShiftAssignments.Where(a => a.WeeklyPlanningId == planning.Id));
                _context.WeeklyShiftConfigs.RemoveRange(
                    _context.WeeklyShiftConfigs.Where(c => c.WeeklyPlanningId == planning.Id));
                await _context.SaveChangesAsync();
            }

            await EnsureWeekSnapshotAsync(subServiceId, weekCode, planning.WeekStartDate, forceRefresh);

            if (!forceRefresh)
            {
                _context.ShiftAssignments.RemoveRange(
                    _context.ShiftAssignments.Where(a => a.WeeklyPlanningId == planning.Id));
                _context.WeeklyShiftConfigs.RemoveRange(
                    _context.WeeklyShiftConfigs.Where(c => c.WeeklyPlanningId == planning.Id));
            }

            await _context.SaveChangesAsync();
        }

        var shiftConfigs = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId
                     && !c.IsTemplate
                     && c.WeekCode == weekCode)
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync();

        if (!shiftConfigs.Any())
            throw new Exception("Aucune config de shifts trouvée.");

        // v27 : un poste hors production (équipe formation, RH, IT…) n'est jamais planifié ici.
        var employees = await _context.Users
            .Where(u => u.SubServiceId == planning.SubServiceId && u.IsActive)
            .Where(PostesProduction.Planifiable)
            .OrderBy(u => u.Id)
            .ToListAsync();

        // v50 : l'effectif du planning est celui de la cellule, jamais un nombre saisi à la main.
        // Sans agent rattaché, on refuse plutôt que de produire une grille vide pleine de « MANQUE ».
        if (employees.Count == 0)
            throw new InvalidOperationException(
                "Aucun agent n'est rattaché à cette cellule dans le Planning : vérifiez les affectations "
                + "dans Organisation RH, puis relancez « Synchro organisation » avant de générer.");

        planning.TotalEffectif = employees.Count;

        // v63 : le planning suit l'affectation réelle. Agents qui ne sont plus dans cette cellule
        // (réaffectés, sortis) : leurs journées restant à régénérer sont retirées, corrections figées
        // comprises ; le passé et les journées déjà déclarées restent (historique).
        if (isPartial)
            await RetirerAgentsHorsCelluleAsync(planning.Id, regenerateFrom!.Value, employees.Select(e => e.Id).ToHashSet(), frozenSnapshot);

        var subService = planning.SubService
            ?? await _context.SubServices.FindAsync(subServiceId);
        Dictionary<int, int>? employeeModeMap = null;
        if (subService?.MultiShiftModesEnabled == true)
        {
            await EnsureValidatedModePlanForWeekAsync(
                subServiceId, weekCode, planning.WeekStartDate, forcer: dto.ForcerModes);
            employeeModeMap = await ResolveEmployeeModeMapAsync(
                subServiceId, weekCode, employees.Select(e => e.Id).ToList());
            var headcountByMode = employeeModeMap
                .GroupBy(kv => kv.Value)
                .ToDictionary(g => g.Key, g => g.Count());
            ApplyModeRequiredCounts(shiftConfigs, headcountByMode);
            await _context.SaveChangesAsync(); // persist adjusted RequiredCount on snapshot
        }

        await AutoAssignSaturdayGroupsAsync(planning.SubServiceId);

        // v92 — alternance G1/G2 continue (pas de double samedi au passage S53 → S01).
        planning.SaturdayGroupId = GetSaturdayGroupForWeek(planning.WeekStartDate);

        var userIds = employees.Select(e => e.Id).ToList();

        // v64 : période sous contrat (date d'entrée réelle → date de sortie effective). Aucun shift,
        // congé ni férié n'est posé en dehors, à chaque génération comme à chaque régénération ;
        // les journées figées (corrections, switchs) tombées hors contrat sont retirées des jours régénérés.
        var contrats = await ChargerContratsAsync(employees);
        bool HorsContrat(int userId, DateOnly jour) => contrats.TryGetValue(userId, out var cp) && !cp.Couvre(jour);
        if (isPartial)
            await RetirerJoursHorsContratAsync(planning.Id, regenerateFrom!.Value, contrats, frozenSnapshot);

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

        // ? Jours f�ri�s fran�ais
        var holidays = FrenchHolidayHelper.GetHolidaysForWeek(planning.WeekStartDate); // v193 : semaine à cheval sur deux années

        // ------------------------------------------------
        // ROTATION � offset par semaine + quotas respect�s
        // ------------------------------------------------
        var currentWeekNumber = System.Globalization.ISOWeek.GetWeekOfYear(
            planning.WeekStartDate.ToDateTime(TimeOnly.MinValue));

        var orderedShifts = ShiftConfigScope.Weekday(shiftConfigs)
            .OrderBy(sc => sc.DisplayOrder).ThenBy(sc => sc.StartTime).ToList();
        if (orderedShifts.Count == 0)
            throw new Exception("Aucune config de shifts (jours de semaine) trouvée.");

        var modeOverrideKeys = frozenSnapshot
            .Where(a => a.IsModeOverride)
            .Select(a => (a.UserId, a.AssignedDate))
            .ToHashSet();

        int? ResolveAssignmentModeId(int empId, SubServiceShiftConfig? config) =>
            employeeModeMap != null && employeeModeMap.TryGetValue(empId, out var mid)
                ? mid
                : config?.ShiftModeProfileId;

        List<SubServiceShiftConfig> ShiftsForEmployee(int empId)
        {
            if (employeeModeMap != null && employeeModeMap.TryGetValue(empId, out var mid))
                return orderedShifts.Where(s => s.ShiftModeProfileId == mid).ToList();
            return orderedShifts;
        }

        List<SubServiceShiftConfig> SatShiftsForEmployee(int empId)
        {
            int? mid = null;
            if (employeeModeMap != null && employeeModeMap.TryGetValue(empId, out var m))
                mid = m;
            IEnumerable<SubServiceShiftConfig> pool = shiftConfigs;
            if (mid.HasValue)
                pool = pool.Where(s => s.ShiftModeProfileId == mid);
            return ShiftConfigScope.Saturday(pool)
                .OrderBy(s => s.DisplayOrder)
                .ThenBy(s => s.StartTime)
                .ToList();
        }

        // Demandes exceptionnelles Approved → pin (userId, date) → snapshot shift
        var exceptionalPins = await LoadExceptionalShiftPinsAsync(
            weekCode, planning.SubServiceId, orderedShifts, ShiftConfigScope.Saturday(shiftConfigs));
        var reinforcementPins = await LoadReinforcementShiftPinsAsync(
            weekCode, planning.SubServiceId, planning.WeekStartDate.AddDays(5), orderedShifts);

        // v219 — Agents à horaire fixe : posés à leurs heures. Les autres tournent entre eux (patternSeeds sans les
        // agents fixes : comparé sur 16 semaines, c'est le partage le plus équitable). Aucun agent fixe : rien ne change.
        var horairesFixes = await ChargerHorairesFixesAsync(subServiceId, userIds);
        var fixesSemaine = new Dictionary<int, HoraireFixeAgent.Pose>();
        foreach (var (id, h) in horairesFixes)
        {
            var possibles = ShiftsForEmployee(id);
            if (HoraireFixeAgent.Resoudre(h.HeureDebut, h.HeureFin, possibles.Count > 0 ? possibles : orderedShifts) is { } pose)
                fixesSemaine[id] = pose;
        }
        var fixesVerrouilles = new List<ShiftAssignment>(); // tenus à leur place pendant les équilibrages
        var fixesHorsQuota = new List<ShiftAssignment>();   // ajoutés après : ils ne prennent la place de personne

        ShiftAssignment JourneeFixe(User emp, DateOnly date, DayOfWeekEnum jour, HoraireFixeAgent.Pose pose) => new()
        {
            WeeklyPlanningId = planning.Id,
            UserId = emp.Id,
            SubServiceShiftConfigId = pose.Horaire.Id,
            HeureDebutManuelle = pose.Debut,
            HeureFinManuelle = pose.Fin,
            AssignedDate = date,
            DayOfWeek = jour,
            IsSaturday = jour == DayOfWeekEnum.Saturday,
            IsNewEmployee = IsBeginnerLevel(emp),
            ShiftModeProfileId = ResolveAssignmentModeId(emp.Id, pose.Horaire)
        };

        var patternSeeds = BuildModePatternSeeds(
            employees.Where(e => !fixesSemaine.ContainsKey(e.Id)).ToList(), employeeModeMap, ShiftsForEmployee, currentWeekNumber);

        // ------------------------------------------------
        // GÉNÉRATION Lun → Ven (motif semaine + matching quotas)
        // ------------------------------------------------
        var weekShiftHistoryByUser = new Dictionary<int, List<int>>();
        foreach (var fa in frozenSnapshot
                     .Where(a => !a.IsSaturday && a.SubServiceShiftConfigId != null && !a.IsOnLeave && !a.IsHoliday)
                     .OrderBy(a => a.AssignedDate))
        {
            if (!weekShiftHistoryByUser.TryGetValue(fa.UserId, out var histSeed))
            {
                histSeed = new List<int>();
                weekShiftHistoryByUser[fa.UserId] = histSeed;
            }
            histSeed.Add(fa.SubServiceShiftConfigId!.Value);
        }

        var usersByIdForSelect = employees.ToDictionary(e => e.Id);
        foreach (var (day, date) in weekDays)
        {
            if (isPartial && date < regenerateFrom!.Value)
            {
                continue;
            }

            // ? Jour férié ? tous FÉRIÉ
            if (holidays.Contains(date))
            {
                foreach (var emp in employees)
                {
                    if (modeOverrideKeys.Contains((emp.Id, date)) || HorsContrat(emp.Id, date))
                        continue;

                    assignments.Add(new ShiftAssignment
                    {
                        WeeklyPlanningId = planning.Id,
                        UserId = emp.Id,
                        SubServiceShiftConfigId = null,
                        AssignedDate = date,
                        DayOfWeek = day,
                        IsSaturday = false,
                        IsOnLeave = false,
                        IsHoliday = true,
                        IsNewEmployee = IsBeginnerLevel(emp),
                        ShiftModeProfileId = ResolveAssignmentModeId(emp.Id, null)
                    });
                }
                continue;
            }

            var availableEmployees = employees.Where(e =>
                !modeOverrideKeys.Contains((e.Id, date))
                && !HorsContrat(e.Id, date)
                && !conges.Any(c =>
                    c.UserId == e.Id &&
                    c.StartDate <= date &&
                    c.EndDate >= date)).ToList();

            var onLeaveEmployees = employees.Where(e =>
                !modeOverrideKeys.Contains((e.Id, date))
                && !HorsContrat(e.Id, date)
                && conges.Any(c =>
                    c.UserId == e.Id &&
                    c.StartDate <= date &&
                    c.EndDate >= date))
                .ToList();

            foreach (var emp in onLeaveEmployees)
            {
                assignments.Add(new ShiftAssignment
                {
                    WeeklyPlanningId = planning.Id,
                    UserId = emp.Id,
                    SubServiceShiftConfigId = null,
                    AssignedDate = date,
                    DayOfWeek = day,
                    IsSaturday = false,
                    IsOnLeave = true,
                    IsHoliday = false,
                    IsNewEmployee = IsBeginnerLevel(emp),
                    ShiftModeProfileId = ResolveAssignmentModeId(emp.Id, null)
                });
            }

            // v219 — horaire fixe qu'aucun créneau de la cellule ne propose : posé en plus, hors des places du jour.
            // Une demande exceptionnelle approuvée passe avant l'horaire fixe.
            foreach (var emp in availableEmployees
                         .Where(e => fixesSemaine.TryGetValue(e.Id, out var f) && !f.DansQuota && !exceptionalPins.ContainsKey((e.Id, date)))
                         .ToList())
            {
                fixesHorsQuota.Add(JourneeFixe(emp, date, day, fixesSemaine[emp.Id]));
                availableEmployees.Remove(emp);
            }

            var pinsByUser = new Dictionary<int, SubServiceShiftConfig>();
            foreach (var emp in availableEmployees)
            {
                if (exceptionalPins.TryGetValue((emp.Id, date), out var pinnedShift))
                    pinsByUser[emp.Id] = pinnedShift.Horaire;
                else if (fixesSemaine.TryGetValue(emp.Id, out var fixe))
                    pinsByUser[emp.Id] = fixe.Horaire;
            }

            // v64 : couverture des absences — quand des agents sont en congé, arrêt maladie ou autre
            // absence, les places du jour sont redistribuées sur l'effectif réellement disponible
            // (créneaux critiques d'abord, puis au prorata), au lieu de laisser les derniers créneaux vides.
            IReadOnlyList<SubServiceShiftConfig> shiftsDuJour = orderedShifts;
            Func<int, IReadOnlyList<SubServiceShiftConfig>> shiftsPourAgentDuJour = ShiftsForEmployee;
            var quotasCouverture = QuotasCouvertureDuJour(availableEmployees, employeeModeMap, orderedShifts);
            if (quotasCouverture is not null)
            {
                var ajustes = CloneWithRequiredCounts(orderedShifts, c => quotasCouverture.GetValueOrDefault(c.Id, c.RequiredCount));
                var ajustesParId = ajustes.ToDictionary(c => c.Id);
                shiftsDuJour = ajustes;
                shiftsPourAgentDuJour = id => ShiftsForEmployee(id).Select(c => ajustesParId.GetValueOrDefault(c.Id, c)).ToList();
            }

            var chosen = AssignDayByMode(
                availableEmployees,
                employeeModeMap,
                shiftsPourAgentDuJour,
                patternSeeds,
                weekShiftHistoryByUser,
                usersByIdForSelect,
                pinsByUser,
                shiftsDuJour);

            foreach (var emp in availableEmployees)
            {
                if (!chosen.TryGetValue(emp.Id, out var finalShift))
                    continue;

                var isPinned = exceptionalPins.ContainsKey((emp.Id, date));

                if (!weekShiftHistoryByUser.TryGetValue(emp.Id, out var hist))
                {
                    hist = new List<int>();
                    weekShiftHistoryByUser[emp.Id] = hist;
                }
                hist.Add(finalShift.Id);

                if (!isPinned && fixesSemaine.TryGetValue(emp.Id, out var poseFixe))
                {
                    var journee = JourneeFixe(emp, date, day, poseFixe);
                    journee.IsManagerOverride = true;
                    fixesVerrouilles.Add(journee);
                    assignments.Add(journee);
                    continue;
                }

                assignments.Add(new ShiftAssignment
                {
                    WeeklyPlanningId = planning.Id,
                    UserId = emp.Id,
                    SubServiceShiftConfigId = finalShift.Id,
                    AssignedDate = date,
                    DayOfWeek = day,
                    IsSaturday = false,
                    IsOnLeave = false,
                    IsHoliday = false,
                    IsNewEmployee = IsBeginnerLevel(emp),
                    IsManagerOverride = isPinned,
                    IsExceptionalRequest = isPinned,
                    HeureDebutManuelle = isPinned ? exceptionalPins[(emp.Id, date)].Debut : null,
                    HeureFinManuelle = isPinned ? exceptionalPins[(emp.Id, date)].Fin : null,
                    ShiftModeProfileId = ResolveAssignmentModeId(emp.Id, finalShift)
                });
            }
        }

        // ------------------------------------------------
        // SAMEDI — mêmes règles dispersion/équité que Lun–Ven
        // + ON/OFF seniors + demi-journée débutants (inchangé)
        // Historique = tour prévu (intended), pas la présence réelle
        // (férié / congé / absence n'impactent pas la rotation).
        // ------------------------------------------------
        var saturdayDate = planning.WeekStartDate.AddDays(5);
        var regenerateSaturday = !isPartial || saturdayDate >= regenerateFrom!.Value;
        var saturdayShiftCountToday = new Dictionary<int, int>();

        var previousWeekCode = GetPreviousWeekCode(weekCode);
        var previousHistories = await _context.SaturdayHistories
            .AsNoTracking()
            .Where(h =>
                h.WeekCode == previousWeekCode
                && h.SubServiceId == planning.SubServiceId
                && userIds.Contains(h.UserId))
            .ToListAsync();
        var previousHistoryByUser = previousHistories.ToDictionary(h => h.UserId);

        var intendedSaturdayOn = new Dictionary<int, bool>(employees.Count);
        foreach (var emp in employees)
        {
            previousHistoryByUser.TryGetValue(emp.Id, out var prev);
            var satGroup = saturdayGroups.FirstOrDefault(sg => sg.UserId == emp.Id);
            intendedSaturdayOn[emp.Id] = ComputeSaturdayIntendedOn(
                emp, prev, satGroup, planning.SaturdayGroupId);
        }

        if (regenerateSaturday)
        {
        if (holidays.Contains(saturdayDate))
        {
            // Samedi férié → affichage FÉRIÉ pour tous ; rotation intended déjà calculée
            foreach (var emp in employees)
            {
                if (modeOverrideKeys.Contains((emp.Id, saturdayDate)) || HorsContrat(emp.Id, saturdayDate))
                    continue;

                assignments.Add(new ShiftAssignment
                {
                    WeeklyPlanningId = planning.Id,
                    UserId = emp.Id,
                    SubServiceShiftConfigId = null,
                    AssignedDate = saturdayDate,
                    DayOfWeek = DayOfWeekEnum.Saturday,
                    IsSaturday = true,
                    IsOnLeave = false,
                    IsHoliday = true,
                    IsNewEmployee = IsBeginnerLevel(emp),
                    ShiftModeProfileId = ResolveAssignmentModeId(emp.Id, null)
                });
            }
        }
        else
        {
            // Compteurs d'équité demi-journée Débutant (créneau 1 = plus tôt, 2 = suivant)
            var beginnerHalfDaySlotCounts = new Dictionary<int, int> { [1] = 0, [2] = 0 };
            var modeLocalIndex = new Dictionary<int, int>();

            for (int empIndex = 0; empIndex < employees.Count; empIndex++)
            {
                var employee = employees[empIndex];
                if (modeOverrideKeys.Contains((employee.Id, saturdayDate)) || HorsContrat(employee.Id, saturdayDate))
                    continue;

                var empSatShifts = SatShiftsForEmployee(employee.Id);
                var localIdx = 0;
                if (employeeModeMap != null && employeeModeMap.TryGetValue(employee.Id, out var satModeId))
                {
                    localIdx = modeLocalIndex.GetValueOrDefault(satModeId, 0);
                    modeLocalIndex[satModeId] = localIdx + 1;
                }
                else
                {
                    localIdx = empIndex;
                }

                bool isOnLeaveSaturday = conges.Any(c =>
                    c.UserId == employee.Id &&
                    c.StartDate <= saturdayDate &&
                    c.EndDate >= saturdayDate);

                if (isOnLeaveSaturday)
                {
                    assignments.Add(new ShiftAssignment
                    {
                        WeeklyPlanningId = planning.Id,
                        UserId = employee.Id,
                        SubServiceShiftConfigId = null,
                        AssignedDate = saturdayDate,
                        DayOfWeek = DayOfWeekEnum.Saturday,
                        IsSaturday = true,
                        IsOnLeave = true,
                        IsHoliday = false,
                        IsNewEmployee = IsBeginnerLevel(employee),
                        ShiftModeProfileId = ResolveAssignmentModeId(employee.Id, null)
                    });
                }
                else if (exceptionalPins.TryGetValue((employee.Id, saturdayDate), out var satPose)
                         && satPose.Horaire is { } satPinned)
                {
                    assignments.Add(new ShiftAssignment
                    {
                        WeeklyPlanningId = planning.Id,
                        UserId = employee.Id,
                        SubServiceShiftConfigId = satPinned.Id,
                        AssignedDate = saturdayDate,
                        DayOfWeek = DayOfWeekEnum.Saturday,
                        IsSaturday = true,
                        IsOnLeave = false,
                        IsHoliday = false,
                        IsNewEmployee = IsBeginnerLevel(employee),
                        IsManagerOverride = true,
                        IsExceptionalRequest = true,
                        HeureDebutManuelle = satPose.Debut,
                        HeureFinManuelle = satPose.Fin,
                        ShiftModeProfileId = ResolveAssignmentModeId(employee.Id, satPinned)
                    });
                    saturdayShiftCountToday[satPinned.Id] =
                        saturdayShiftCountToday.GetValueOrDefault(satPinned.Id, 0) + 1;
                    if (!weekShiftHistoryByUser.TryGetValue(employee.Id, out var hist))
                    {
                        hist = new List<int>();
                        weekShiftHistoryByUser[employee.Id] = hist;
                    }
                    hist.Add(satPinned.Id);
                }
                else if (reinforcementPins.TryGetValue((employee.Id, saturdayDate), out var renPinned)
                         && renPinned != null)
                {
                    assignments.Add(new ShiftAssignment
                    {
                        WeeklyPlanningId = planning.Id,
                        UserId = employee.Id,
                        SubServiceShiftConfigId = renPinned.Id,
                        AssignedDate = saturdayDate,
                        DayOfWeek = DayOfWeekEnum.Saturday,
                        IsSaturday = true,
                        IsOnLeave = false,
                        IsHoliday = false,
                        IsNewEmployee = IsBeginnerLevel(employee),
                        IsManagerOverride = true,
                        IsReinforcement = true,
                        IsHalfDaySaturday = renPinned.WorkHours <= 4,
                        ShiftModeProfileId = ResolveAssignmentModeId(employee.Id, renPinned)
                    });
                    saturdayShiftCountToday[renPinned.Id] =
                        saturdayShiftCountToday.GetValueOrDefault(renPinned.Id, 0) + 1;
                    if (!weekShiftHistoryByUser.TryGetValue(employee.Id, out var histRen))
                    {
                        histRen = new List<int>();
                        weekShiftHistoryByUser[employee.Id] = histRen;
                    }
                    histRen.Add(renPinned.Id);
                }
                else if (horairesFixes.TryGetValue(employee.Id, out var fixeSamedi)
                         && fixeSamedi is { SamediDebut: { } samediDebut, SamediFin: { } samediFin }
                         && HoraireFixeAgent.Resoudre(samediDebut, samediFin, empSatShifts) is { } poseSamedi)
                {
                    // v219 — mêmes samedis travaillés que d'habitude, mais toujours à son horaire.
                    if (intendedSaturdayOn.GetValueOrDefault(employee.Id))
                    {
                        var samedi = JourneeFixe(employee, saturdayDate, DayOfWeekEnum.Saturday, poseSamedi);
                        if (poseSamedi.DansQuota)
                        {
                            samedi.IsManagerOverride = true;
                            fixesVerrouilles.Add(samedi);
                            assignments.Add(samedi);
                            saturdayShiftCountToday[poseSamedi.Horaire.Id] =
                                saturdayShiftCountToday.GetValueOrDefault(poseSamedi.Horaire.Id, 0) + 1;
                        }
                        else
                        {
                            fixesHorsQuota.Add(samedi);
                        }
                    }
                }
                else
                {
                    var satAssignment = await GenerateSaturdayAssignmentFromConfigAsync(
                        employee, planning, empSatShifts, saturdayGroups, localIdx,
                        beginnerHalfDaySlotCounts,
                        weekShiftHistoryByUser,
                        usersByIdForSelect,
                        saturdayShiftCountToday,
                        previousHistoryByUser);

                    if (satAssignment != null)
                    {
                        var satCfg = satAssignment.SubServiceShiftConfigId is int sid0
                            ? empSatShifts.FirstOrDefault(c => c.Id == sid0)
                              ?? shiftConfigs.FirstOrDefault(c => c.Id == sid0)
                            : null;
                        satAssignment.ShiftModeProfileId =
                            ResolveAssignmentModeId(employee.Id, satCfg);
                        assignments.Add(satAssignment);
                        if (satAssignment.SubServiceShiftConfigId.HasValue)
                        {
                            var sid = satAssignment.SubServiceShiftConfigId.Value;
                            saturdayShiftCountToday[sid] =
                                saturdayShiftCountToday.GetValueOrDefault(sid, 0) + 1;
                            if (!weekShiftHistoryByUser.TryGetValue(employee.Id, out var hist))
                            {
                                hist = new List<int>();
                                weekShiftHistoryByUser[employee.Id] = hist;
                            }
                            hist.Add(sid);
                        }
                    }
                }
            }
        }
        } // end regenerateSaturday

        RebalanceSaturdayModeQuotas(
            assignments,
            employees,
            employeeModeMap,
            SatShiftsForEmployee,
            ShiftConfigScope.Saturday(shiftConfigs)
                .OrderBy(s => s.DisplayOrder)
                .ThenBy(s => s.StartTime)
                .ToList(),
            usersByIdForSelect,
            weekShiftHistoryByUser);

        var usersById = employees.ToDictionary(e => e.Id);
        if (employeeModeMap != null)
        {
            foreach (var modeId in employeeModeMap.Values.Distinct())
            {
                var modeEmpIds = employees
                    .Where(e => employeeModeMap[e.Id] == modeId)
                    .Select(e => e.Id)
                    .ToHashSet();
                var modeAssignments = assignments
                    .Where(a => a.ShiftModeProfileId == modeId
                                || (a.ShiftModeProfileId == null && modeEmpIds.Contains(a.UserId)))
                    .ToList();
                var modeConfigs = shiftConfigs
                    .Where(c => c.ShiftModeProfileId == modeId)
                    .ToList();
                var modeUsers = usersById
                    .Where(kv => modeEmpIds.Contains(kv.Key))
                    .ToDictionary(kv => kv.Key, kv => kv.Value);
                var modeRoster = employees.Where(e => modeEmpIds.Contains(e.Id)).ToList();

                ShiftDispersionSelector.RepairWeekQuality(
                    modeAssignments, modeConfigs, modeUsers);
                LevelBalanceRepairer.Repair(
                    modeAssignments, modeConfigs, modeUsers, modeRoster, planning);
                ShiftDispersionSelector.RepairWeekQuality(
                    modeAssignments, modeConfigs, modeUsers);
                WeekShiftPatternAssigner.RebalanceWeekAssignments(
                    modeAssignments, modeConfigs, modeUsers);
            }
        }
        else
        {
            ShiftDispersionSelector.RepairWeekQuality(assignments, shiftConfigs, usersById);
            LevelBalanceRepairer.Repair(assignments, shiftConfigs, usersById, employees, planning);
            ShiftDispersionSelector.RepairWeekQuality(assignments, shiftConfigs, usersById);
            WeekShiftPatternAssigner.RebalanceWeekAssignments(
                assignments, shiftConfigs, usersById);
        }

        // v64 : rotation équitable des heures de fin de journée (échanges même jour, même mode, même niveau,
        // d'après 8 semaines d'historique) — quotas et équilibre des niveaux inchangés.
        await EquilibrerFinsDeJourneeAsync(planning, assignments, frozenSnapshot, shiftConfigs, usersById, isPartial ? regenerateFrom : null);

        // v219 — ce ne sont pas des corrections manuelles : une régénération reprend l'horaire fixe du moment.
        foreach (var journee in fixesVerrouilles)
            journee.IsManagerOverride = false;
        assignments.AddRange(fixesHorsQuota);

        if (regenerateSaturday)
        {
            await SaveSaturdayHistoryAsync(new SetSaturdayHistoryDto(
                planning.SubServiceId,
                weekCode,
                employees.Select(emp => new SaturdayHistoryEntryDto(
                    emp.Id,
                    intendedSaturdayOn.GetValueOrDefault(emp.Id, false)
                )).ToList()
            ), false);
        }

        // v64 : filet de sécurité — aucune journée hors contrat, quelle que soit la passe qui l'a produite.
        assignments.RemoveAll(hc => HorsContrat(hc.UserId, hc.AssignedDate));

        // Passé figé : déjà en base — ne pas ré-insérer (conflit unique UserId+AssignedDate).
        // Les jours régénérés peuvent encore exister dans un autre planning (mutation / import).
        await RemoveConflictingAssignmentsAsync(assignments);
        _context.ShiftAssignments.AddRange(assignments);

        // -- PAUSES (uniquement jours normaux travaillés) --
        var fairnessCounters = new PlateauBreakPacker.BreakFairnessCounters();
        var specialCaseUserIds = employees
            .Where(e => e.IsSpecialCase)
            .Select(e => e.Id)
            .ToHashSet();
        var workDayAssignments = assignments
            .Where(a => !a.IsSaturday && !a.IsOnLeave && !a.IsHoliday
                     && a.SubServiceShiftConfigId != null)
            .GroupBy(a => a.AssignedDate)
            .OrderBy(g => g.Key)
            .ToList();

        foreach (var dayGroup in workDayAssignments)
        {
            if (employeeModeMap != null)
            {
                foreach (var modeGroup in dayGroup.GroupBy(a => a.ShiftModeProfileId))
                {
                    var modeConfigs = modeGroup.Key is int mid
                        ? shiftConfigs.Where(c => c.ShiftModeProfileId == mid).ToList()
                        : shiftConfigs;
                    if (modeConfigs.Count == 0)
                        modeConfigs = shiftConfigs;
                    AssignBreakTimesFromConfig(
                        modeGroup.ToList(),
                        modeConfigs,
                        modeGroup.Count(),
                        fairnessCounters,
                        specialCaseUserIds);
                }
            }
            else
            {
                AssignBreakTimesFromConfig(
                    dayGroup.ToList(), shiftConfigs, employees.Count, fairnessCounters, specialCaseUserIds);
            }
        }

        var saturdayWorkAssignments = assignments
            .Where(a => a.IsSaturday && !a.IsOnLeave && !a.IsHoliday
                     && a.SubServiceShiftConfigId != null)
            .ToList();
        if (saturdayWorkAssignments.Any())
        {
            if (employeeModeMap != null)
            {
                foreach (var modeGroup in saturdayWorkAssignments.GroupBy(a => a.ShiftModeProfileId))
                {
                    var modeConfigs = modeGroup.Key is int mid
                        ? shiftConfigs.Where(c => c.ShiftModeProfileId == mid).ToList()
                        : shiftConfigs;
                    if (modeConfigs.Count == 0)
                        modeConfigs = shiftConfigs;
                    AssignBreakTimesFromConfig(
                        modeGroup.ToList(),
                        modeConfigs,
                        modeGroup.Count(),
                        fairnessCounters,
                        specialCaseUserIds);
                }
            }
            else
            {
                AssignBreakTimesFromConfig(
                    saturdayWorkAssignments, shiftConfigs, employees.Count, fairnessCounters, specialCaseUserIds);
            }
        }

        // Diversité +3h / +4h / +5h : même niveau, même shift — sans casser P
        RepairBreakOffsetDiversity(assignments, shiftConfigs, usersById);

        // v219 — heures exactes (horaire fixe, demande exceptionnelle) : la pause suit l'heure d'arrivée réelle.
        foreach (var a in assignments.Where(a => a.HorairesManuels))
            if (shiftConfigs.FirstOrDefault(c => c.Id == a.SubServiceShiftConfigId) is { } horaire)
                a.BreakTime = HoraireFixeAgent.Pause(a.BreakTime, horaire.StartTime, a.HeureDebutManuelle!.Value, a.HeureFinManuelle!.Value);

        // Anomalies éventuelles (cas forcés) exposées via CoverageReport — pas de blocage.

        // Regen d'un Published → repasse en Draft : la RH doit revalider avant publication.
        if (wasPublished)
        {
            planning.Status = PlanningStatus.Draft;
            planning.ValidatedBy = null;
            // v125 : déjà envoyé une fois → reste compté dans le « prévu » pendant la revalidation.
            planning.EnregistreLe ??= DateTime.UtcNow;
        }

        // v51 : génération réussie → plus d'erreur affichée.
        planning.GenerationErreur = null;
        planning.GenerationErreurLe = null;

        await SavePlanningChangesAsync("Échec enregistrement du planning généré");

        if (tx != null)
            await tx.CommitAsync();

        if (wasPublished)
            await NotifyPlanningRepublishedAsync(planning.Id, dto.RepublishReason);

        return await GetPlanningByIdAsync(planning.Id)
            ?? throw new Exception("Erreur g�n�ration planning.");
        }
        catch (Exception ex)
        {
            if (tx != null)
            {
                await tx.RollbackAsync();
                // v51 : la transaction annulée est libérée avant d'écrire la raison de l'échec,
                // sinon l'écriture tenterait de passer par une transaction déjà terminée.
                await tx.DisposeAsync();
                tx = null;
            }
            // v51 : la raison reste attachée au planning (liste et vue l'affichent).
            // v212 : erreur technique → message lisible à l'écran, détail complet dans le journal du serveur.
            var technique = ex is NullReferenceException or KeyNotFoundException or ArgumentException;
            if (technique)
                Console.Error.WriteLine($"[planning] génération échouée (planning {planning.Id}, {weekCode}, cellule {subServiceId}) : {ex}");
            await EnregistrerErreurGenerationAsync(planning.Id, technique
                ? "Erreur technique pendant la génération : transmettez cette semaine et cette cellule à l'équipe technique."
                : ex.Message);
            throw;
        }
        finally
        {
            if (tx != null)
                await tx.DisposeAsync();
        }
    }

    /// <summary>
    /// v51 : mémorise la raison d'un échec de génération sur le planning. Le suivi des entités est
    /// vidé d'abord : après un rollback, ses modifications en attente ne doivent pas être rejouées.
    /// Ne lève jamais d'exception (l'erreur d'origine reste celle remontée à l'appelant).
    /// </summary>
    private async Task EnregistrerErreurGenerationAsync(int planningId, string? message)
    {
        try
        {
            _context.ChangeTracker.Clear();
            var p = await _context.WeeklyPlannings.FirstOrDefaultAsync(x => x.Id == planningId);
            if (p is null) return;
            var texte = string.IsNullOrWhiteSpace(message) ? "Échec de génération." : message.Trim();
            p.GenerationErreur = texte.Length > 500 ? texte[..500] : texte;
            p.GenerationErreurLe = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // PlanningService n'a pas de journal injecté : sortie d'erreur du conteneur.
            Console.Error.WriteLine($"[planning] erreur de génération non enregistrée (planning {planningId}) : {ex.Message}");
        }
    }

    /// <summary>
    /// v63 — Journées (à partir de <paramref name="depuis"/>) d'agents qui ne font plus partie de la
    /// cellule : retirées du planning et du jeu de départ de la régénération. Renforts et demandes
    /// exceptionnelles (agents d'une autre cellule, voulus) et journées déclarées sont gardés.
    /// </summary>
    private async Task RetirerAgentsHorsCelluleAsync(
        int weeklyPlanningId, DateOnly depuis, IReadOnlySet<int> agentsDeLaCellule, List<ShiftAssignment> jeuDeDepart)
    {
        var candidates = await _context.ShiftAssignments
            .Where(a => a.WeeklyPlanningId == weeklyPlanningId
                        && a.AssignedDate >= depuis
                        && !a.IsReinforcement
                        && !a.IsExceptionalRequest
                        && !a.Declarations.Any())
            .ToListAsync();
        var horsCellule = candidates.Where(a => !agentsDeLaCellule.Contains(a.UserId)).ToList();
        if (horsCellule.Count == 0)
            return;
        _context.ShiftAssignments.RemoveRange(horsCellule);
        await _context.SaveChangesAsync();
        jeuDeDepart.RemoveAll(a => a.AssignedDate >= depuis
                                   && !a.IsReinforcement
                                   && !a.IsExceptionalRequest
                                   && !agentsDeLaCellule.Contains(a.UserId));
    }

    /// <summary>v219 — Horaires fixes des agents de la cellule (« Configuration des shifts »).</summary>
    private async Task<Dictionary<int, AgentHoraireFixe>> ChargerHorairesFixesAsync(
        int subServiceId, IReadOnlyCollection<int> agents, CancellationToken ct = default) =>
        await _context.AgentsHorairesFixes.AsNoTracking()
            .Where(h => h.SubServiceId == subServiceId && agents.Contains(h.UserId))
            .ToDictionaryAsync(h => h.UserId, ct);

    /// <summary>v64 — Période sous contrat de chaque agent (fiche RH + date d'embauche du compte).</summary>
    private async Task<Dictionary<int, ContratPeriode>> ChargerContratsAsync(IReadOnlyCollection<User> agents)
    {
        if (agents.Count == 0) return new Dictionary<int, ContratPeriode>();
        var ids = agents.Select(u => u.Id).ToList();
        var profils = (await _context.UserHrProfiles.AsNoTracking()
                .Where(p => ids.Contains(p.UserId))
                .ToListAsync())
            .GroupBy(p => p.UserId)
            .ToDictionary(g => g.Key, g => g.First());
        return agents
            .GroupBy(u => u.Id)
            .ToDictionary(g => g.Key, g => ContratPeriode.De(g.First(), profils.GetValueOrDefault(g.Key)));
    }

    /// <summary>
    /// v64 — Journées régénérables (à partir de <paramref name="depuis"/>) tombées hors contrat (avant
    /// l'entrée ou après la sortie) : retirées, corrections figées comprises, sauf journée déjà déclarée
    /// (historique de présence et de paie).
    /// </summary>
    private async Task RetirerJoursHorsContratAsync(
        int weeklyPlanningId, DateOnly depuis, IReadOnlyDictionary<int, ContratPeriode> contrats, List<ShiftAssignment> jeuDeDepart)
    {
        var candidates = await _context.ShiftAssignments
            .Where(a => a.WeeklyPlanningId == weeklyPlanningId
                        && a.AssignedDate >= depuis
                        && !a.Declarations.Any())
            .ToListAsync();
        var horsContrat = candidates
            .Where(a => contrats.TryGetValue(a.UserId, out var cp) && !cp.Couvre(a.AssignedDate))
            .ToList();
        if (horsContrat.Count == 0)
            return;
        _context.ShiftAssignments.RemoveRange(horsContrat);
        await _context.SaveChangesAsync();
        var cles = horsContrat.Select(a => (a.UserId, a.AssignedDate)).ToHashSet();
        jeuDeDepart.RemoveAll(a => cles.Contains((a.UserId, a.AssignedDate)));
    }

    /// <summary>
    /// v64 — Refuse une correction manuelle (shift, samedi, férié) sur une journée hors contrat.
    /// </summary>
    private async Task RefuserSiHorsContratAsync(int userId, DateOnly jour)
    {
        var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null) return;
        var profil = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId);
        var motif = ContratPeriode.De(user, profil).MotifHorsContrat(jour);
        if (motif is not null)
            throw new InvalidOperationException(
                $"Journée du {jour:dd/MM/yyyy} hors contrat ({motif}) : aucun shift ne peut y être posé.");
    }

    /// <summary>
    /// IX_ShiftAssignments_UserId_AssignedDate est global. Libère les jours
    /// déjà posés (autre planning ou reliquat) avant insert, dans un SaveChanges
    /// séparé — sinon EF insère avant de supprimer et la contrainte unique saute.
    /// </summary>
    private async Task RemoveConflictingAssignmentsAsync(
        List<ShiftAssignment> incoming)
    {
        if (incoming.Count == 0)
            return;

        var incomingKeys = incoming
            .Select(a => (a.UserId, a.AssignedDate))
            .ToHashSet();
        var userIds = incoming.Select(a => a.UserId).Distinct().ToList();
        var dates = incoming.Select(a => a.AssignedDate).Distinct().ToList();

        var existing = await _context.ShiftAssignments
            .Where(a => userIds.Contains(a.UserId) && dates.Contains(a.AssignedDate))
            .ToListAsync();

        var conflicts = existing
            .Where(a => incomingKeys.Contains((a.UserId, a.AssignedDate)))
            .ToList();

        if (conflicts.Count == 0)
            return;

        _context.ShiftAssignments.RemoveRange(conflicts);
        await SavePlanningChangesAsync(
            "Échec libération des affectations déjà posées à ces dates");
    }

    private async Task SavePlanningChangesAsync(string failureMessage)
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            var current = (Exception)ex;
            while (current.InnerException is not null)
                current = current.InnerException;
            throw new InvalidOperationException(
                $"{failureMessage} : {current.Message}", ex);
        }
    }

    private static ShiftAssignment CloneShiftAssignment(ShiftAssignment a) => new()
    {
        WeeklyPlanningId = a.WeeklyPlanningId,
        UserId = a.UserId,
        ShiftId = a.ShiftId,
        AssignedDate = a.AssignedDate,
        DayOfWeek = a.DayOfWeek,
        IsSaturday = a.IsSaturday,
        IsNewEmployee = a.IsNewEmployee,
        IsManagerOverride = a.IsManagerOverride,
        IsExceptionalRequest = a.IsExceptionalRequest,
        IsReinforcement = a.IsReinforcement,
        BreakTime = a.BreakTime,
        IsOnLeave = a.IsOnLeave,
        IsHalfDaySaturday = a.IsHalfDaySaturday,
        SaturdaySlot = a.SaturdaySlot,
        IsHoliday = a.IsHoliday,
        SubServiceShiftConfigId = a.SubServiceShiftConfigId,
        ShiftModeProfileId = a.ShiftModeProfileId,
        IsModeOverride = a.IsModeOverride,
        HeureDebutManuelle = a.HeureDebutManuelle,
        HeureFinManuelle = a.HeureFinManuelle
    };

    // ----------------------------------------------------
    // METTRE SAMEDI OFF (supprimer l'assignation)
    // ----------------------------------------------------
    public async Task SetSaturdayOffAsync(int weeklyPlanningId, int userId)
    {
        var assignment = await _context.ShiftAssignments
            .FirstOrDefaultAsync(a =>
                a.WeeklyPlanningId == weeklyPlanningId &&
                a.UserId == userId &&
                a.IsSaturday);

        if (assignment != null)
        {
            _context.ShiftAssignments.Remove(assignment);
            await ReopenPublishedForRepublishAsync(weeklyPlanningId);
            await _context.SaveChangesAsync();
        }
    }
}
