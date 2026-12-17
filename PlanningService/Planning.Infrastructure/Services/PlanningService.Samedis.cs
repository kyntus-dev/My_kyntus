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

// Lot 4 (v165) : partie « Samedis » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // SATURDAY HISTORY
    // ----------------------------------------------------
    public async Task<List<SaturdayHistoryResponseDto>> GetSaturdayHistoryAsync(
        int subServiceId, string weekCode)
    {
        var employees = await _context.Users
            .Where(u => u.SubServiceId == subServiceId && u.IsActive)
            .ToListAsync();

        var histories = await _context.SaturdayHistories
            .Where(h => h.SubServiceId == subServiceId && h.WeekCode == weekCode)
            .ToListAsync();

        return employees.Select(emp =>
        {
            var history = histories.FirstOrDefault(h => h.UserId == emp.Id);
            return new SaturdayHistoryResponseDto(
                emp.Id,
                UserDisplayName.Format(emp.FirstName, emp.LastName),
                weekCode,
                history?.WorkedSaturday ?? false,
                history?.IsManualEntry ?? false
            );
        }).ToList();
    }

    public async Task<List<SaturdayYtdDto>> GetSaturdayYtdAsync(int subServiceId, int year)
    {
        var prefix = $"{year}-";
        var employees = await _context.Users
            .Where(u => u.SubServiceId == subServiceId && u.IsActive)
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName)
            .ToListAsync();

        var histories = await _context.SaturdayHistories
            .Where(h => h.SubServiceId == subServiceId && h.WeekCode.StartsWith(prefix))
            .ToListAsync();

        return employees.Select(emp =>
        {
            var rows = histories.Where(h => h.UserId == emp.Id).ToList();
            var worked = rows.Count(h => h.WorkedSaturday);
            var total = rows.Count;
            var off = total - worked;
            var pct = total > 0
                ? Math.Round((decimal)worked / total * 100, 1)
                : 0m;
            return new SaturdayYtdDto(
                emp.Id,
                UserDisplayName.Format(emp.FirstName, emp.LastName),
                worked,
                off,
                total,
                pct);
        }).ToList();
    }

    public async Task SaveSaturdayHistoryAsync(SetSaturdayHistoryDto dto, bool isManual)
    {
        foreach (var entry in dto.Entries)
        {
            var existing = await _context.SaturdayHistories
                .FirstOrDefaultAsync(h =>
                    h.UserId == entry.UserId &&
                    h.WeekCode == dto.WeekCode &&
                    h.SubServiceId == dto.SubServiceId);

            if (existing != null)
            {
                existing.WorkedSaturday = entry.WorkedSaturday;
                existing.IsManualEntry = isManual;
            }
            else
            {
                _context.SaturdayHistories.Add(new SaturdayHistory
                {
                    UserId = entry.UserId,
                    SubServiceId = dto.SubServiceId,
                    WeekCode = dto.WeekCode,
                    WorkedSaturday = entry.WorkedSaturday,
                    IsManualEntry = isManual,
                    CreatedAt = DateTime.UtcNow
                });
            }
        }
        await _context.SaveChangesAsync();
    }

    // ----------------------------------------------------
    // GROUPES SAMEDI
    // ----------------------------------------------------
    public async Task SetSaturdayGroupAsync(SetSaturdayGroupDto dto)
    {
        var existing = await _context.SaturdayGroups
            .FirstOrDefaultAsync(sg => sg.UserId == dto.UserId);

        if (existing != null)
        {
            existing.GroupNumber = dto.GroupNumber;
            existing.IsNewEmployee = dto.IsNewEmployee;
        }
        else
        {
            _context.SaturdayGroups.Add(new SaturdayGroup
            {
                UserId = dto.UserId,
                GroupNumber = dto.GroupNumber,
                IsNewEmployee = dto.IsNewEmployee
            });
        }
        await _context.SaveChangesAsync();
    }

    public async Task SetSaturdayWorkModeAsync(SetSaturdayWorkModeDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == dto.UserId)
            ?? throw new InvalidOperationException("Employé introuvable.");

        if (dto.SaturdayWorkMode is int mode
            && mode != (int)SaturdayWorkMode.EveryHalfDay
            && mode != (int)SaturdayWorkMode.AlternatingFullDay)
        {
            throw new InvalidOperationException(
                "Mode samedi invalide (attendu : null, 1 = tous les samedis 4h, 2 = alternance 8h).");
        }

        user.SaturdayWorkMode = dto.SaturdayWorkMode;

        var effectiveAlternating = !IsEveryHalfDaySaturday(user);
        if (effectiveAlternating)
        {
            var groupNumber = dto.GroupNumber is 1 or 2
                ? dto.GroupNumber.Value
                : 0;

            var existing = await _context.SaturdayGroups
                .FirstOrDefaultAsync(sg => sg.UserId == user.Id);

            if (groupNumber is 1 or 2)
            {
                if (existing != null)
                    existing.GroupNumber = groupNumber;
                else
                {
                    _context.SaturdayGroups.Add(new SaturdayGroup
                    {
                        UserId = user.Id,
                        GroupNumber = groupNumber,
                        IsNewEmployee = false
                    });
                }
            }
            else if (existing == null && user.SubServiceId is int subId)
            {
                await EnsureBalancedSaturdayGroupForUserAsync(user.Id, subId);
            }
        }

        await _context.SaveChangesAsync();

        if (user.SubServiceId is int subAfter && subAfter > 0)
            await NotifySaturdayImbalanceAsync(subAfter, dto.AuthUserId ?? 0);
    }

    public async Task SetEmployeeSpecialCaseAsync(SetEmployeeSpecialCaseDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == dto.UserId)
            ?? throw new InvalidOperationException("Employé introuvable.");

        if (dto.IsSpecialCase)
        {
            var desc = (dto.Description ?? "").Trim();
            if (desc.Length < 3)
                throw new InvalidOperationException(
                    "Description obligatoire pour un cas particulier (ex. diabétique, expatrié).");
            if (desc.Length > 500)
                throw new InvalidOperationException("Description trop longue (max 500).");
            user.IsSpecialCase = true;
            user.SpecialCaseDescription = desc;
        }
        else
        {
            user.IsSpecialCase = false;
            user.SpecialCaseDescription = null;
        }

        await _context.SaveChangesAsync();
    }

    public async Task SetEmployeePlateauTrainingAsync(SetEmployeePlateauTrainingDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == dto.UserId)
            ?? throw new InvalidOperationException("Employé introuvable.");

        user.IsPlateauTraining = dto.IsPlateauTraining;
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Notifie le(s) superviseur(s) si déséquilibre G1/G2.
    /// authUserId &gt; 0 : destinataire principal (celui qui consulte le périmètre).
    /// Idempotent : une notification non lue par destinataire / cellule (WeekCode SAT-IMBALANCE-*).
    /// </summary>
    public async Task<int> NotifySaturdayImbalanceAsync(int subServiceId, int authUserId)
    {
        var balance = await GetSaturdayBalanceAsync(subServiceId);
        if (!balance.IsImbalanced)
            return 0;

        var subName = await _context.SubServices.AsNoTracking()
            .Where(s => s.Id == subServiceId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync() ?? $"Service #{subServiceId}";

        var message =
            $"Déséquilibre des effectifs du samedi ({subName}) : " +
            $"{balance.ProjectedSaturdayGroup1} (semaine G1) vs {balance.ProjectedSaturdayGroup2} (semaine G2) " +
            $"— écart {balance.ImbalanceDelta}. " +
            $"Effectif = {balance.AlwaysOnCount} (tous sam. 4h) + {balance.Group1Count} (G1) + {balance.Group2Count} (G2). " +
            "Rééquilibrez les modes / groupes sur le Périmètre.";

        var weekCode = $"SAT-IMBALANCE-{subServiceId}";
        var recipients = await ResolveSaturdayImbalanceRecipientsAsync(subServiceId, authUserId);
        if (recipients.Count == 0)
            return 0;

        var createdOrUpdated = 0;
        var toPush = new List<PlanningNotification>();

        foreach (var (userId, recipientAuthId) in recipients)
        {
            var existing = await _context.PlanningNotifications
                .FirstOrDefaultAsync(n =>
                    n.AuthUserId == recipientAuthId
                    && n.WeekCode == weekCode
                    && !n.IsRead);

            if (existing != null)
            {
                existing.Message = message;
                existing.SubServiceName = subName;
                existing.CreatedAt = DateTime.UtcNow;
                createdOrUpdated++;
                toPush.Add(existing);
            }
            else
            {
                var notif = new PlanningNotification
                {
                    UserId = userId,
                    AuthUserId = recipientAuthId,
                    WeeklyPlanningId = null,
                    WeekCode = weekCode,
                    SubServiceName = subName,
                    Message = message,
                    IsRead = false,
                    CreatedAt = DateTime.UtcNow
                };
                _context.PlanningNotifications.Add(notif);
                toPush.Add(notif);
                createdOrUpdated++;
            }
        }

        await _context.SaveChangesAsync();

        foreach (var notif in toPush)
        {
            await _hubContext.Clients
                .Group($"user_{notif.AuthUserId}")
                .SendAsync("PlanningPublished", new
                {
                    id = notif.Id,
                    weekCode = notif.WeekCode,
                    subServiceName = notif.SubServiceName,
                    message = notif.Message,
                    weeklyPlanningId = (int?)null,
                    deepLink = "/prime",
                    createdAt = notif.CreatedAt,
                    isRead = false
                });
        }

        return createdOrUpdated;
    }

    private async Task<List<(int UserId, int AuthUserId)>> ResolveSaturdayImbalanceRecipientsAsync(
        int subServiceId,
        int authUserId)
    {
        var result = new Dictionary<int, (int UserId, int AuthUserId)>();

        if (authUserId > 0)
        {
            var self = await _context.Users.AsNoTracking()
                .Where(u => u.AuthUserId == authUserId && u.IsActive)
                .Select(u => new { u.Id, AuthId = u.AuthUserId!.Value })
                .FirstOrDefaultAsync();
            if (self != null)
                result[self.AuthId] = (self.Id, self.AuthId);
        }

        var managers = await _context.UserSubServices
            .AsNoTracking()
            .Where(ms => ms.SubServiceId == subServiceId
                         && ms.User.IsActive
                         && ms.User.AuthUserId != null)
            .Select(ms => new { ms.UserId, AuthId = ms.User.AuthUserId!.Value })
            .ToListAsync();

        foreach (var m in managers)
            result[m.AuthId] = (m.UserId, m.AuthId);

        return result.Values.ToList();
    }

    public async Task<SaturdayBalanceDto> GetSaturdayBalanceAsync(int subServiceId)
    {
        const int imbalanceThreshold = 2;

        var users = await _context.Users
            .AsNoTracking()
            .Where(u => u.SubServiceId == subServiceId && u.IsActive)
            .OrderBy(u => u.LastName)
            .ThenBy(u => u.FirstName)
            .ToListAsync();

        var userIds = users.Select(u => u.Id).ToList();
        var groups = await _context.SaturdayGroups
            .AsNoTracking()
            .Where(sg => userIds.Contains(sg.UserId))
            .ToListAsync();
        var groupByUser = groups.ToDictionary(g => g.UserId);

        var employees = new List<SaturdayEmployeeModeDto>(users.Count);
        var alwaysOn = 0;
        var g1 = 0;
        var g2 = 0;

        foreach (var u in users)
        {
            var effective = ResolveEffectiveSaturdayWorkMode(u);
            groupByUser.TryGetValue(u.Id, out var sg);
            var groupNumber = sg?.GroupNumber ?? 0;

            if (effective == (int)SaturdayWorkMode.EveryHalfDay)
                alwaysOn++;
            else if (groupNumber == 1)
                g1++;
            else if (groupNumber == 2)
                g2++;

            employees.Add(new SaturdayEmployeeModeDto(
                u.Id,
                u.Guid,
                UserDisplayName.Format(u.FirstName, u.LastName),
                u.Level,
                u.SaturdayWorkMode,
                effective,
                groupNumber,
                u.IsSpecialCase,
                u.SpecialCaseDescription,
                u.IsPlateauTraining));
        }

        var projected1 = alwaysOn + g1;
        var projected2 = alwaysOn + g2;
        var delta = Math.Abs(projected1 - projected2);
        var (g1Sat, g2Sat) = ResolveSaturdayGroupDates(DateOnly.FromDateTime(DateTime.Today));

        return new SaturdayBalanceDto(
            subServiceId,
            alwaysOn,
            g1,
            g2,
            projected1,
            projected2,
            delta >= imbalanceThreshold,
            delta,
            employees,
            g1Sat,
            g2Sat);
    }

    public async Task<IEnumerable<object>> GetSaturdayGroupsAsync(int subServiceId)
    {
        var users = await _context.Users
            .Where(u => u.SubServiceId == subServiceId && u.IsActive)
            .ToListAsync();

        var userIds = users.Select(u => u.Id).ToList();
        var groups = await _context.SaturdayGroups
            .Where(sg => userIds.Contains(sg.UserId))
            .ToListAsync();

        return users.Select(u =>
        {
            var g = groups.FirstOrDefault(sg => sg.UserId == u.Id);
            return (object)new
            {
                userId = u.Id,
                guid = u.Guid,
                fullName = UserDisplayName.Format(u.FirstName, u.LastName),
                level = u.Level,
                saturdayWorkMode = u.SaturdayWorkMode,
                effectiveMode = ResolveEffectiveSaturdayWorkMode(u),
                groupNumber = g?.GroupNumber ?? 0,
                isNewEmployee = g?.IsNewEmployee ?? false
            };
        });
    }

    /// <summary>Assigne le groupe minoritaire si l'employé n'en a pas encore.</summary>
    private async Task EnsureBalancedSaturdayGroupForUserAsync(int userId, int subServiceId)
    {
        var already = await _context.SaturdayGroups.AnyAsync(sg => sg.UserId == userId);
        if (already) return;

        var peerUserIds = await _context.Users
            .Where(u => u.SubServiceId == subServiceId && u.IsActive && u.Id != userId)
            .Select(u => u.Id)
            .ToListAsync();

        var group1Count = await _context.SaturdayGroups
            .CountAsync(sg => peerUserIds.Contains(sg.UserId) && sg.GroupNumber == 1);
        var group2Count = await _context.SaturdayGroups
            .CountAsync(sg => peerUserIds.Contains(sg.UserId) && sg.GroupNumber == 2);

        _context.SaturdayGroups.Add(new SaturdayGroup
        {
            UserId = userId,
            GroupNumber = group1Count <= group2Count ? 1 : 2,
            IsNewEmployee = false
        });
    }

    // ----------------------------------------------------
    // OVERRIDE SAMEDI
    // ----------------------------------------------------
    public async Task<DayAssignmentDto> OverrideSaturdayShiftAsync(OverrideSaturdayDto dto)
    {
        ShiftAssignment assignment;

        // v120 — horaires saisis à la main pour ce samedi (les deux ou aucun). Un horaire choisi dans la liste
        // sans horaires saisis efface ceux qui avaient été saisis.
        var manuels = dto.EffacerHorairesManuels ? null : HorairesSamediManuels.Lire(dto.HeureDebut, dto.HeureFin);
        var gardeHoraire = dto.NewSubServiceShiftConfigId <= 0 && (manuels is not null || dto.EffacerHorairesManuels);
        if (dto.NewSubServiceShiftConfigId <= 0 && !gardeHoraire)
            throw new Exception("Choisissez un horaire ou saisissez les heures de début et de fin.");

        if (dto.ShiftAssignmentId > 0)
        {
            assignment = await _context.ShiftAssignments
                .Include(a => a.SubServiceShiftConfig)
                .FirstOrDefaultAsync(a => a.Id == dto.ShiftAssignmentId)
                ?? throw new Exception("Assignment introuvable.");

            // v120.1 — heures saisies sans shift choisi : le shift le plus proche de ces heures (ex. 10h) ;
            // retour à l'horaire prévu : le shift de la case est gardé.
            if (gardeHoraire)
                dto.NewSubServiceShiftConfigId = manuels is not null
                    ? await HoraireSamediLePlusProcheAsync(assignment.WeeklyPlanningId, manuels)
                    : assignment.SubServiceShiftConfigId ?? 0;
            if (dto.NewSubServiceShiftConfigId <= 0)
                throw new Exception("Choisissez un shift pour ce samedi.");

            // v64 : aucun shift avant la date d'entrée ni après la date de sortie.
            if (dto.NewSubServiceShiftConfigId > 0)
                await RefuserSiHorsContratAsync(assignment.UserId, assignment.AssignedDate);
            assignment.SubServiceShiftConfigId = dto.NewSubServiceShiftConfigId;
            assignment.IsManagerOverride = true;
            // v120.1 — « Faire travailler » sur une case en congé : la journée redevient travaillée (comme
            // quand la case est retrouvée par planning et agent).
            assignment.IsOnLeave = false;
        }
        else
        {
            if (dto.WeeklyPlanningId == 0 || dto.UserId == 0)
                throw new Exception(
                    "WeeklyPlanningId et UserId sont requis pour cr�er une assignation samedi.");

            var planning = await _context.WeeklyPlannings
                .FirstOrDefaultAsync(p => p.Id == dto.WeeklyPlanningId)
                ?? throw new Exception("Planning introuvable.");

            var existing = await _context.ShiftAssignments
                .FirstOrDefaultAsync(a =>
                    a.WeeklyPlanningId == dto.WeeklyPlanningId &&
                    a.UserId == dto.UserId &&
                    a.IsSaturday);

            // v120 — horaires saisis sans horaire choisi : celui de la case, sinon le plus proche du samedi.
            if (gardeHoraire)
                dto.NewSubServiceShiftConfigId = manuels is not null
                    ? await HoraireSamediLePlusProcheAsync(dto.WeeklyPlanningId, manuels)
                    : existing?.SubServiceShiftConfigId ?? 0;
            if (dto.NewSubServiceShiftConfigId <= 0)
                throw new Exception("Choisissez un shift pour ce samedi.");

            if (dto.NewSubServiceShiftConfigId > 0)
                await RefuserSiHorsContratAsync(dto.UserId, planning.WeekStartDate.AddDays(5));

            if (existing != null)
            {
                existing.SubServiceShiftConfigId = dto.NewSubServiceShiftConfigId;
                existing.IsOnLeave = false;
                existing.IsManagerOverride = true;
                assignment = existing;
            }
            else
            {
                var saturdayDate = planning.WeekStartDate.AddDays(5);

                assignment = new ShiftAssignment
                {
                    WeeklyPlanningId = dto.WeeklyPlanningId,
                    UserId = dto.UserId,
                    SubServiceShiftConfigId = dto.NewSubServiceShiftConfigId,
                    AssignedDate = saturdayDate,
                    DayOfWeek = DayOfWeekEnum.Saturday,
                    IsSaturday = true,
                    IsOnLeave = false,
                    IsManagerOverride = true,
                    IsNewEmployee = false,
                    IsHalfDaySaturday = false,
                    SaturdaySlot = 0
                };
                _context.ShiftAssignments.Add(assignment);
            }
        }

        // v120 — horaires saisis à la main (ou effacés : retour à l'horaire prévu).
        // v167 : corrigée dans la grille, la journée n'est plus celle du planning diffusé hors de l'application.
        assignment.CommuniqueHorsApplication = false;
        assignment.HeureDebutManuelle = manuels?.Debut;
        assignment.HeureFinManuelle = manuels?.Fin;

        await ReopenPublishedForRepublishAsync(assignment.WeeklyPlanningId);
        await _context.SaveChangesAsync();

        // Recharger la config pour avoir label/heure/plage pause
        await _context.Entry(assignment)
            .Reference(a => a.SubServiceShiftConfig)
            .LoadAsync();

        // v120.1 — shift d'un autre mode (ex. shift de semaine choisi pour le samedi) : la case suit son mode.
        if (assignment.SubServiceShiftConfig?.ShiftModeProfileId is int modeDuShift && assignment.ShiftModeProfileId != modeDuShift)
        {
            assignment.ShiftModeProfileId = modeDuShift;
            await _context.SaveChangesAsync();
        }

        // v120 — pause hors des heures saisies : la première plage de l'horaire qui tombe dedans, sinon aucune.
        if (manuels is { } hm && assignment.SubServiceShiftConfig != null
            && !HorairesSamediManuels.PauseDansLaJournee(assignment.BreakTime, hm.Debut, hm.Fin))
        {
            var dedans = BreakSlotPlanner.ResolveBreakSlots(assignment.SubServiceShiftConfig)
                .Where(s => HorairesSamediManuels.PauseDansLaJournee(s, hm.Debut, hm.Fin))
                .ToList();
            assignment.BreakTime = dedans.Count > 0 ? dedans[0] : null;
            await _context.SaveChangesAsync();
            return MapToDayDtoNew(assignment);
        }

        // FIX � Assigner une pause si elle n existe pas encore
        if (manuels is null && assignment.SubServiceShiftConfig != null && assignment.BreakTime == null)
        {
            var slots = BreakSlotPlanner.ResolveBreakSlots(assignment.SubServiceShiftConfig);

            if (slots.Count > 0)
            {
                assignment.BreakTime = slots.First();
                await _context.SaveChangesAsync();
            }
        }

        return MapToDayDtoNew(assignment);
    }

    /// <summary>
    /// v120 — Shift de la semaine du planning le plus proche des heures saisies. v120.1 : parmi tous les shifts
    /// de la semaine (samedi et lundi-vendredi), pour qu'une saisie 10h-18h retienne le shift de 10h.
    /// </summary>
    private async Task<int> HoraireSamediLePlusProcheAsync(int weeklyPlanningId, (TimeOnly Debut, TimeOnly Fin)? manuels)
    {
        if (manuels is not { } m)
            throw new Exception("Choisissez un horaire ou saisissez les heures de début et de fin.");
        var planning = await _context.WeeklyPlannings.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == weeklyPlanningId)
            ?? throw new Exception("Planning introuvable.");
        var configs = await _context.SubServiceShiftConfigs.AsNoTracking()
            .Where(c => c.SubServiceId == planning.SubServiceId && !c.IsTemplate && c.WeekCode == planning.WeekCode)
            .ToListAsync();
        var cfg = HorairesSamediManuels.PlusProche(configs, m.Debut, m.Fin)
                  ?? throw new Exception("Aucun shift configuré pour cette semaine.");
        return cfg.Id;
    }
}
