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

// Lot 4 (v165) : partie « Consultation » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // VUE EMPLOY�
    // ----------------------------------------------------
    public async Task<MyPlanningDto?> GetMyPlanningAsync(int userId, string weekCode)
    {
        var planning = await _context.WeeklyPlannings
            .Include(p => p.SubService)
            .Include(p => p.ShiftAssignments)
                .ThenInclude(a => a.Shift)
            .Include(p => p.ShiftAssignments)
                .ThenInclude(a => a.SubServiceShiftConfig)
            .Include(p => p.ShiftAssignments)
                .ThenInclude(a => a.ShiftModeProfile)
            .FirstOrDefaultAsync(p => p.WeekCode == weekCode &&
                                      p.ShiftAssignments.Any(a => a.UserId == userId) &&
                                      p.Status == PlanningStatus.Published);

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

    public async Task<IEnumerable<MyPlanningDto>> GetMyPlanningHistoryAsync(int userId)
    {
        var plannings = await _context.WeeklyPlannings
            .Include(p => p.SubService)
            .Include(p => p.ShiftAssignments.Where(a => a.UserId == userId))
                .ThenInclude(a => a.Shift)
            .Include(p => p.ShiftAssignments.Where(a => a.UserId == userId))
                .ThenInclude(a => a.SubServiceShiftConfig)
            .Include(p => p.ShiftAssignments.Where(a => a.UserId == userId))
                .ThenInclude(a => a.ShiftModeProfile)
            .Where(p => p.ShiftAssignments.Any(a => a.UserId == userId) &&
                        p.Status == PlanningStatus.Published)
            .OrderByDescending(p => p.WeekStartDate)
            .Take(52)
            .ToListAsync();

        var result = new List<MyPlanningDto>();
        // v62 : type d'absence affiché (congé validé ou motif saisi dans Présence, ex. arrêt maladie).
        var absencesAgent = await AbsencesAgentAsync(plannings.SelectMany(p => p.ShiftAssignments).ToList());
        foreach (var p in plannings)
        {
            var exceptionalApplied = await LoadExceptionalAppliedKeysAsync(p.WeekCode, p.SubServiceId);
            result.Add(new MyPlanningDto
            {
                WeeklyPlanningId = p.Id,
                WeekCode = p.WeekCode,
                WeekStartDate = p.WeekStartDate,
                Status = p.Status.ToString(),
                SubServiceName = p.SubService.Name,
                Days = p.ShiftAssignments
                    .OrderBy(a => a.AssignedDate)
                    .Select(a => MapToDayDtoNew(a, absencesAgent, exceptionalApplied))
                    .ToList()
            });
        }
        return result;
    }

    /// <summary>v62 : congés validés et motifs d'absence de Présence couvrant ces journées.</summary>
    private async Task<List<Conge>> AbsencesAgentAsync(IReadOnlyCollection<ShiftAssignment> jours)
    {
        if (jours.Count == 0) return [];
        var ids = jours.Select(a => a.UserId).Distinct().ToList();
        var du = jours.Min(a => a.AssignedDate);
        var au = jours.Max(a => a.AssignedDate);
        var conges = await _context.Conges.AsNoTracking()
            .Where(c => ids.Contains(c.UserId) && c.Status == CongeStatus.Approved && c.StartDate <= au && c.EndDate >= du)
            .ToListAsync();
        // v63.3 : le motif saisi dans Présences est la décision la plus récente : il passe devant un
        // congé validé qui couvrirait le même jour, pour que le planning et ses exports affichent la
        // cause exacte (arrêt maladie, absence autorisée…) et non « congés payés ».
        var saisis = await PresenceAbsencesPlanning.CongesVirtuelsAsync(_context, ids, du, au);
        conges.InsertRange(0, saisis);
        return conges;
    }

    public async Task<IReadOnlyList<MyPlanningDto>> GetAgentPlanningHistoryAsync(
        int planningUserId,
        DateOnly? from,
        DateOnly? to)
    {
        var exists = await _context.Users.AsNoTracking()
            .AnyAsync(u => u.Id == planningUserId);
        if (!exists)
            return [];

        var query = _context.WeeklyPlannings
            .AsNoTracking()
            .Include(p => p.SubService)
            .Include(p => p.ShiftAssignments.Where(a => a.UserId == planningUserId))
                .ThenInclude(a => a.Shift)
            .Include(p => p.ShiftAssignments.Where(a => a.UserId == planningUserId))
                .ThenInclude(a => a.SubServiceShiftConfig)
            .Include(p => p.ShiftAssignments.Where(a => a.UserId == planningUserId))
                .ThenInclude(a => a.ShiftModeProfile)
            .Where(p => p.ShiftAssignments.Any(a => a.UserId == planningUserId)
                        && p.Status == PlanningStatus.Published);

        if (from.HasValue)
            query = query.Where(p => p.WeekStartDate >= from.Value);
        if (to.HasValue)
            query = query.Where(p => p.WeekStartDate <= to.Value);

        var plannings = await query
            .OrderByDescending(p => p.WeekStartDate)
            .Take(52)
            .ToListAsync();

        var result = new List<MyPlanningDto>();
        // v62 : type d'absence affiché (congé validé ou motif saisi dans Présence, ex. arrêt maladie).
        var absencesAgent = await AbsencesAgentAsync(plannings.SelectMany(p => p.ShiftAssignments).ToList());
        foreach (var p in plannings)
        {
            var exceptionalApplied = await LoadExceptionalAppliedKeysAsync(p.WeekCode, p.SubServiceId);
            result.Add(new MyPlanningDto
            {
                WeeklyPlanningId = p.Id,
                WeekCode = p.WeekCode,
                WeekStartDate = p.WeekStartDate,
                Status = p.Status.ToString(),
                SubServiceName = p.SubService?.Name ?? string.Empty,
                Days = p.ShiftAssignments
                    .Where(a => a.UserId == planningUserId)
                    .OrderBy(a => a.AssignedDate)
                    .Select(a => MapToDayDtoNew(a, absencesAgent, exceptionalApplied))
                    .ToList()
            });
        }
        return result;
    }

    // ----------------------------------------------------
    // GET PLANNINGS
    // ----------------------------------------------------
    public async Task<WeeklyPlanningResponseDto?> GetPlanningByIdAsync(int id)
    {
        // v61 — Effectif synchronisé sur les jours encore modifiables : agents sortis retirés, agents
        // arrivés dans la cellule ajoutés. Jamais dans une transaction en cours ; un échec ne bloque pas
        // l'affichage (le planning s'affiche tel qu'il est).
        if (!_context.Database.IsRelational() || _context.Database.CurrentTransaction is null)
        {
            try
            {
                await SynchroniserEffectifAsync(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // v63 : la synchronisation ne doit jamais empêcher d'afficher le planning.
                _context.ChangeTracker.Clear();
            }
        }

        var planning = await _context.WeeklyPlannings
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.SubService)
            .Include(p => p.WeeklyShiftConfigs).ThenInclude(c => c.Shift)
            .Include(p => p.ShiftAssignments).ThenInclude(a => a.Shift)
            .Include(p => p.ShiftAssignments).ThenInclude(a => a.SubServiceShiftConfig)
            .Include(p => p.ShiftAssignments).ThenInclude(a => a.ShiftModeProfile)
            .Include(p => p.ShiftAssignments).ThenInclude(a => a.User)
            .FirstOrDefaultAsync(p => p.Id == id);

        if (planning == null) return null;

        // Présence min / critique : aligner snapshot semaine sur le modèle avant couverture
        try
        {
            await EnsureWeekSnapshotAsync(
                planning.SubServiceId, planning.WeekCode, planning.WeekStartDate, forceRefresh: false);
        }
        catch (InvalidOperationException)
        {
            // Pas de modèle shifts — continuer avec le snapshot éventuel
        }

        // v33 : les postes hors production (référent technique, superviseur, formation, IT…) ne
        // s'affichent pas dans le planning des pilotes, même s'ils y avaient été placés avant :
        // retirés de la vue seulement (lecture sans suivi, rien n'est effacé en base).
        var idsAffectes = planning.ShiftAssignments.Select(a => a.UserId).Distinct().ToList();
        var horsProduction = (await _context.Users.AsNoTracking()
                .Where(u => idsAffectes.Contains(u.Id) && u.Role != null)
                .Select(u => new { u.Id, Role = u.Role.Name })
                .ToListAsync())
            .Where(u => PostesProduction.EstHorsProduction(u.Role))
            .Select(u => u.Id)
            .ToHashSet();
        foreach (var masquee in planning.ShiftAssignments.Where(a => horsProduction.Contains(a.UserId)).ToList())
            planning.ShiftAssignments.Remove(masquee);

        // v61 — Agent sorti : ses journées après la date de sortie (sans date : à partir d'aujourd'hui)
        // ne s'affichent plus. Retirées de la vue seulement : l'historique reste en base.
        var datesSortie = await ChargerDatesSortieAsync(idsAffectes);
        var aujourdhuiVue = DateOnly.FromDateTime(DateTime.Now);
        foreach (var apresSortie in planning.ShiftAssignments
                     .Where(a => a.User is not null
                                 && PlanningEffectifRules.MasqueeApresSortie(
                                     a.User.IsActive,
                                     datesSortie.TryGetValue(a.UserId, out var sortie) ? sortie : null,
                                     a.AssignedDate,
                                     aujourdhuiVue))
                     .ToList())
            planning.ShiftAssignments.Remove(apresSortie);

        var comments = await _context.PlanningComments
            .Where(c => c.WeeklyPlanningId == id)
            .ToListAsync();

        // v64 : type d'employé et période sous contrat de chaque agent affiché (cases grisées hors contrat).
        var profilsVue = (await _context.UserHrProfiles.AsNoTracking()
                .Where(p => idsAffectes.Contains(p.UserId))
                .ToListAsync())
            .GroupBy(p => p.UserId)
            .ToDictionary(g => g.Key, g => g.First());

        // ? AJOUTER � charger les cong�s de la semaine
        var userIds = planning.ShiftAssignments.Select(a => a.UserId).Distinct().ToList();
        var weekEnd = planning.WeekStartDate.AddDays(6);
        var conges = await _context.Conges
            .Where(c => userIds.Contains(c.UserId)
                     && c.Status == CongeStatus.Approved
                     && c.StartDate <= weekEnd
                     && c.EndDate >= planning.WeekStartDate)
            .ToListAsync();
        // v62 : motifs d'absence saisis dans Présence (arrêt maladie…) = journées sans shift.
        conges.AddRange(await PresenceAbsencesPlanning.CongesVirtuelsAsync(_context, userIds, planning.WeekStartDate, weekEnd));

        var subConfigs = await _context.SubServiceShiftConfigs
            .Include(c => c.ShiftModeProfile)
            .Where(c => c.SubServiceId == planning.SubServiceId && c.WeekCode == planning.WeekCode)
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync();

        List<ShiftConfigResponseDto> shiftConfigs;
        if (planning.WeeklyShiftConfigs.Count > 0)
        {
            shiftConfigs = planning.WeeklyShiftConfigs.Select(c => new ShiftConfigResponseDto
            {
                ShiftId = c.ShiftId,
                ShiftLabel = c.Shift.Label,
                StartTime = c.Shift.StartTime.ToString("HH:mm"),
                RequiredCount = c.RequiredCount,
                Percentage = c.Percentage
            }).ToList();
        }
        else
        {
            var totalRequired = subConfigs.Sum(c => c.RequiredCount);
            shiftConfigs = subConfigs.Select(c => new ShiftConfigResponseDto
            {
                ShiftId = c.Id,
                ShiftLabel = c.Label,
                StartTime = c.StartTime.ToString("HH:mm"),
                ShiftKind = c.ShiftKind.ToString(),
                RequiredCount = c.RequiredCount,
                Percentage = totalRequired > 0
                    ? Math.Round((decimal)c.RequiredCount / totalRequired * 100, 1)
                    : 0,
                BreakSlots = BreakSlotPlanner.ResolveBreakSlots(c)
                    .Select(s => s.ToString("HH:mm")).ToList(),
                BreakDurationMinutes = c.BreakDurationMinutes > 0 ? c.BreakDurationMinutes : 60,
                IsCriticalCell = c.IsCriticalCell,
                ShiftModeProfileId = c.ShiftModeProfileId,
                ShiftModeTitle = c.ShiftModeProfile?.Title,
                AppliesToSaturday = c.AppliesToSaturday
            }).ToList();
        }

        var usersForCoverage = planning.ShiftAssignments
            .Select(a => a.User)
            .Where(u => u != null)
            .GroupBy(u => u!.Id)
            .ToDictionary(g => g.Key, g => g.First()!);
        var modeProfiles = await _context.ShiftModeProfiles
            .AsNoTracking()
            .Where(p => p.SubServiceId == planning.SubServiceId)
            .ToListAsync();
        var coverage = BuildCoverageReport(planning, subConfigs, usersForCoverage, modeProfiles);

        var exceptionalApplied = await LoadExceptionalAppliedKeysAsync(
            planning.WeekCode, planning.SubServiceId);

        // v52 : cellule à plusieurs modes sans plan de modes validé pour la semaine.
        var modesEnAttente = planning.SubService.MultiShiftModesEnabled
            && !await _context.WeeklyCellShiftModePlans.AsNoTracking()
                .AnyAsync(p => p.SubServiceId == planning.SubServiceId
                               && p.WeekCode == planning.WeekCode
                               && p.IsValidated);

        // v51 : effectif planifiable actuel de la cellule (même règle que le générateur).
        var planifiables = await _context.Users
            .AsNoTracking()
            .Where(u => u.SubServiceId == planning.SubServiceId && u.IsActive)
            .Where(PostesProduction.Planifiable)
            .CountAsync();

        return new WeeklyPlanningResponseDto
        {
            Id = planning.Id,
            SubServiceId = planning.SubServiceId,
            WeekCode = planning.WeekCode,
            WeekStartDate = planning.WeekStartDate,
            Status = planning.Status.ToString(),
            TotalEffectif = planning.TotalEffectif,
            PlanifiableEmployeeCount = planifiables,
            GenerationErreur = planning.GenerationErreur,
            GenerationErreurLe = planning.GenerationErreurLe,
            EnregistreLe = planning.EnregistreLe,
            EnvoyeLe = planning.EnvoyeLe,
            ModesEnAttente = modesEnAttente,
            SaturdayGroupId = planning.SaturdayGroupId,
            SubServiceName = planning.SubService.Name,
            ShiftConfigs = shiftConfigs,
            CoverageReport = coverage,
            Assignments = planning.ShiftAssignments
                .GroupBy(a => a.UserId)
                .Select(g =>
                {
                    var user = g.First().User;
                    return new EmployeePlanningDto
                    {
                        UserId = g.Key,
                        FullName = UserDisplayName.Format(user.FirstName, user.LastName),
                        FirstName = user.FirstName ?? "",
                        LastName = user.LastName ?? "",
                        IsNewEmployee = g.First().IsNewEmployee,
                        Level = user.Level,
                        ManagerComment = comments.FirstOrDefault(c => c.UserId == g.Key)?.Comment,
                        IsSpecialCase = user.IsSpecialCase,
                        SpecialCaseDescription = user.IsSpecialCase
                            ? user.SpecialCaseDescription
                            : null,
                        IsPlateauTraining = user.IsPlateauTraining,
                        IdTechnicien = user.IdTechnicien,
                        HtelCode = user.HtelCode,
                        HtelTechnicienName = user.HtelTechnicienName,
                        TypeEmploye = TypesEmploye.Code(profilsVue.GetValueOrDefault(g.Key)),
                        DateEntreeContrat = ContratPeriode.De(user, profilsVue.GetValueOrDefault(g.Key)).Entree,
                        DateSortieContrat = ContratPeriode.De(user, profilsVue.GetValueOrDefault(g.Key)).Sortie,
                        Days = g.OrderBy(a => a.AssignedDate)
                                 .Select(a => MapToDayDtoNew(a, conges, exceptionalApplied))
                                 .ToList()
                    };
                }).ToList()
        };
    }

    public async Task<IEnumerable<WeeklyPlanningResponseDto>> GetPlanningsBySubServiceAsync(
        int subServiceId)
    {
        var ids = await _context.WeeklyPlannings
            .Where(p => p.SubServiceId == subServiceId)
            .OrderByDescending(p => p.WeekStartDate)
            .Select(p => p.Id)
            .ToListAsync();

        var result = new List<WeeklyPlanningResponseDto>();
        foreach (var id in ids)
        {
            var dto = await GetPlanningByIdAsync(id);
            if (dto != null) result.Add(dto);
        }
        return result;
    }

    public async Task DeletePlanningAsync(int id)
    {
        var planning = await _context.WeeklyPlannings
            .Include(p => p.ShiftAssignments)
            .Include(p => p.WeeklyShiftConfigs)
            .FirstOrDefaultAsync(p => p.Id == id)
            ?? throw new Exception("Planning introuvable.");

        _context.ShiftAssignments.RemoveRange(planning.ShiftAssignments);
        _context.WeeklyShiftConfigs.RemoveRange(planning.WeeklyShiftConfigs);
        _context.WeeklyPlannings.Remove(planning);

        await _context.SaveChangesAsync();
    }
}
