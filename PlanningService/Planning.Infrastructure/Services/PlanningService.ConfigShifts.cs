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

// Lot 4 (v165) : partie « ConfigShifts » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // CONFIG SHIFTS — TEMPLATE + SNAPSHOT
    // ----------------------------------------------------
    public async Task<WeekShiftConfigResponseDto> SaveShiftTemplateAsync(SaveShiftConfigDto dto)
    {
        dto.WeekCode = null;
        dto.WeekStartDate = null;
        return await SaveShiftConfigInternalAsync(dto, isTemplate: true);
    }

    public async Task<WeekShiftConfigResponseDto> SaveShiftConfigAsync(SaveShiftConfigDto dto)
    {
        // WeekCode vide → modèle permanent (rétro-compat + nouvelle UI)
        var isTemplate = string.IsNullOrWhiteSpace(dto.WeekCode);
        return await SaveShiftConfigInternalAsync(dto, isTemplate);
    }

    private async Task<WeekShiftConfigResponseDto> SaveShiftConfigInternalAsync(
        SaveShiftConfigDto dto, bool isTemplate)
    {
        var subService = await _context.SubServices.FindAsync(dto.SubServiceId)
            ?? throw new InvalidOperationException("Sous-service introuvable.");

        if (dto.MultiShiftModesEnabled
            || (subService.MultiShiftModesEnabled && dto.Modes is { Count: > 0 }))
        {
            return await SaveMultiModeShiftConfigAsync(dto, isTemplate);
        }

        if (subService.MultiShiftModesEnabled && !dto.MultiShiftModesEnabled)
            subService.MultiShiftModesEnabled = false;

        // Upsert (pas delete-all) : conserve les Ids pour les FK
        // PlanningExceptionalRequests.RequestedShiftTemplateId (pending = blocage app ;
        // historique = ON DELETE SET NULL).
        List<SubServiceShiftConfig> existing;
        if (isTemplate)
        {
            existing = await _context.SubServiceShiftConfigs
                .Where(c => c.SubServiceId == dto.SubServiceId && c.IsTemplate)
                .ToListAsync();
        }
        else
        {
            existing = await _context.SubServiceShiftConfigs
                .Where(c => c.SubServiceId == dto.SubServiceId
                         && !c.IsTemplate
                         && c.WeekCode == dto.WeekCode)
                .ToListAsync();
        }

        var weekdayItems = dto.Shifts ?? new List<ShiftConfigItemDto>();
        var saturdayItems = dto.UseDistinctSaturdayShifts
            ? (dto.SaturdayShifts ?? new List<ShiftConfigItemDto>())
            : new List<ShiftConfigItemDto>();
        if (saturdayItems.Count > 8)
            throw new InvalidOperationException("Le samedi ne peut pas dépasser 8 shifts.");

        var weekdayTotal = weekdayItems.Sum(s => s.RequiredCount);
        var saturdayTotal = saturdayItems.Sum(s => s.RequiredCount);
        var isCriticalCell = dto.IsCriticalCell;
        var cellMinPresence = dto.MinPresencePercent <= 0
            ? 0
            : Math.Clamp(dto.MinPresencePercent, 50, 100);

        var incoming = new List<(ShiftConfigItemDto Shift, int Index, SubServiceShiftConfig Built)>();

        void AddIncoming(IReadOnlyList<ShiftConfigItemDto> items, bool saturday, int bucketTotal)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var shift = items[i];
                var startTime = TimeOnly.Parse(shift.StartTime);
                var breakDuration = shift.BreakDurationMinutes > 0
                    ? shift.BreakDurationMinutes
                    : BreakSlotPlanner.BreakDurationMinutes;

                var breakSlots = BreakSlotPlanner.NormalizeSlots(
                    startTime, isCriticalCell, shift.BreakSlots);
                var (breakStart, breakEnd) = BreakSlotPlanner.SyncRange(breakSlots, breakDuration);

                var percentage = bucketTotal > 0
                    ? Math.Round((decimal)shift.RequiredCount / bucketTotal * 100, 1)
                    : 0;

                incoming.Add((shift, incoming.Count, new SubServiceShiftConfig
                {
                    SubServiceId = dto.SubServiceId,
                    ShiftModeProfileId = null,
                    WeekCode = isTemplate ? null : dto.WeekCode,
                    WeekStartDate = isTemplate ? null : dto.WeekStartDate,
                    IsTemplate = isTemplate,
                    AppliesToSaturday = saturday,
                    Label = shift.Label,
                    StartTime = startTime,
                    WorkHours = shift.WorkHours,
                    BreakDurationMinutes = breakDuration,
                    BreakRangeStart = breakStart,
                    BreakRangeEnd = breakEnd,
                    BreakSlotsJson = BreakSlotPlanner.SerializeSlots(breakSlots),
                    IsCriticalCell = isCriticalCell,
                    RequiredCount = shift.RequiredCount,
                    Percentage = percentage,
                    MinPresencePercent = cellMinPresence,
                    DisplayOrder = shift.DisplayOrder > 0 ? shift.DisplayOrder : i + 1,
                    CreatedAt = DateTime.UtcNow
                }));
            }
        }

        AddIncoming(weekdayItems, false, weekdayTotal);
        AddIncoming(saturdayItems, true, saturdayTotal);

        var builtList = incoming.Select(x => x.Built).ToList();
        LevelBalanceEvaluator.ApplyShiftKindsFromStartTimes(builtList);

        for (int i = 0; i < incoming.Count; i++)
        {
            var kindRaw = incoming[i].Shift.ShiftKind;
            if (!string.IsNullOrWhiteSpace(kindRaw)
                && Enum.TryParse<ShiftKind>(kindRaw, ignoreCase: true, out var parsed))
            {
                incoming[i].Built.ShiftKind = parsed;
            }
        }

        var unmatchedExisting = existing.ToList();
        var pairs = new List<(SubServiceShiftConfig Existing, SubServiceShiftConfig Desired)>();
        var pairedIncoming = new HashSet<int>();
        var toAdd = new List<SubServiceShiftConfig>();

        // 1) Match par (Label, AppliesToSaturday)
        foreach (var item in incoming)
        {
            var label = item.Built.Label?.Trim() ?? string.Empty;
            var match = unmatchedExisting.FirstOrDefault(e =>
                e.AppliesToSaturday == item.Built.AppliesToSaturday
                && string.Equals(e.Label?.Trim(), label, StringComparison.OrdinalIgnoreCase));
            if (match == null) continue;
            pairs.Add((match, item.Built));
            unmatchedExisting.Remove(match);
            pairedIncoming.Add(item.Index);
        }

        // 2) Puis par DisplayOrder dans le même bucket (weekday / samedi)
        foreach (var item in incoming.Where(x => !pairedIncoming.Contains(x.Index)))
        {
            var match = unmatchedExisting.FirstOrDefault(e =>
                e.AppliesToSaturday == item.Built.AppliesToSaturday
                && e.DisplayOrder == item.Built.DisplayOrder);
            if (match == null) continue;
            pairs.Add((match, item.Built));
            unmatchedExisting.Remove(match);
            pairedIncoming.Add(item.Index);
        }

        // 3) Puis par position restante, bucket par bucket
        void PairRemainingByPosition(bool saturday)
        {
            var remainingIncoming = incoming
                .Where(x => !pairedIncoming.Contains(x.Index) && x.Built.AppliesToSaturday == saturday)
                .ToList();
            var remainingExisting = unmatchedExisting
                .Where(e => e.AppliesToSaturday == saturday)
                .ToList();
            var byPos = Math.Min(remainingIncoming.Count, remainingExisting.Count);
            for (var i = 0; i < byPos; i++)
            {
                pairs.Add((remainingExisting[i], remainingIncoming[i].Built));
                unmatchedExisting.Remove(remainingExisting[i]);
                pairedIncoming.Add(remainingIncoming[i].Index);
            }
        }
        PairRemainingByPosition(false);
        PairRemainingByPosition(true);

        foreach (var item in incoming.Where(x => !pairedIncoming.Contains(x.Index)))
            toAdd.Add(item.Built);

        // Ne pas supprimer un template encore référencé par une demande exceptionnelle *en attente*
        // (Approved/Rejected/Cancelled : détachés puis FK SET NULL).
        if (isTemplate && unmatchedExisting.Count > 0)
        {
            await EnsureTemplatesNotReferencedByActiveExceptionalRequestsAsync(unmatchedExisting);
            await DetachClosedExceptionalRequestsFromTemplatesAsync(
                unmatchedExisting.Select(e => e.Id).ToList());
        }

        if (unmatchedExisting.Count > 0)
            _context.SubServiceShiftConfigs.RemoveRange(unmatchedExisting);

        foreach (var (row, desired) in pairs)
        {
            row.ShiftModeProfileId = desired.ShiftModeProfileId;
            row.WeekCode = desired.WeekCode;
            row.WeekStartDate = desired.WeekStartDate;
            row.IsTemplate = desired.IsTemplate;
            row.AppliesToSaturday = desired.AppliesToSaturday;
            row.Label = desired.Label;
            row.StartTime = desired.StartTime;
            row.WorkHours = desired.WorkHours;
            row.BreakDurationMinutes = desired.BreakDurationMinutes;
            row.BreakRangeStart = desired.BreakRangeStart;
            row.BreakRangeEnd = desired.BreakRangeEnd;
            row.BreakSlotsJson = desired.BreakSlotsJson;
            row.IsCriticalCell = desired.IsCriticalCell;
            row.RequiredCount = desired.RequiredCount;
            row.Percentage = desired.Percentage;
            row.MinPresencePercent = desired.MinPresencePercent;
            row.DisplayOrder = desired.DisplayOrder;
            row.ShiftKind = desired.ShiftKind;
            row.UpdatedAt = DateTime.UtcNow;
        }

        if (toAdd.Count > 0)
            _context.SubServiceShiftConfigs.AddRange(toAdd);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            var detail = ex.InnerException?.Message ?? ex.Message;
            throw new InvalidOperationException(
                "Échec enregistrement configuration shifts : " + detail, ex);
        }

        if (isTemplate)
        {
            await SyncTemplateCellSettingsToAllWeekSnapshotsAsync(dto.SubServiceId);
            return await GetShiftTemplateAsync(dto.SubServiceId)
                ?? throw new Exception("Erreur sauvegarde template.");
        }

        return await GetShiftConfigAsync(dto.SubServiceId, dto.WeekCode!)
            ?? throw new Exception("Erreur sauvegarde config.");
    }

    public async Task<WeekShiftConfigResponseDto?> GetShiftTemplateAsync(int subServiceId)
        => await BuildWeekShiftConfigResponseAsync(subServiceId, isTemplate: true, weekCode: null);

    /// <summary>
    /// v58 — Configuration des horaires : même règle que « Valider les plannings ». Quand
    /// <paramref name="viewerUserId"/> est renseigné, seules les cellules du périmètre de ce compte
    /// sont renvoyées ; RH, Admin et les droits accordés « Toute l'entreprise » passent null et
    /// voient tout. Un responsable ne configure donc que ce qu'il encadre.
    /// </summary>
    public async Task<ShiftConfigStatusResponseDto> GetShiftConfigStatusAsync(int? viewerUserId = null)
    {
        HashSet<int>? perimetre = null;
        if (viewerUserId is > 0)
        {
            perimetre = await _perimeter.GetManagedSubServiceIdsAsync(viewerUserId.Value);
            if (perimetre.Count == 0)
            {
                return new ShiftConfigStatusResponseDto
                {
                    Items = new List<ShiftConfigStatusItemDto>(),
                    ConfiguredCount = 0,
                    TotalCount = 0,
                };
            }
        }

        var subsQuery = _context.SubServices.AsNoTracking();
        if (perimetre is not null)
            subsQuery = subsQuery.Where(s => perimetre.Contains(s.Id));

        var subs = await subsQuery
            .OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, s.PrimeServiceId })
            .ToListAsync();

        var templateAgg = await _context.SubServiceShiftConfigs
            .AsNoTracking()
            .Where(c => c.IsTemplate && !c.AppliesToSaturday)
            .GroupBy(c => c.SubServiceId)
            .Select(g => new
            {
                SubServiceId = g.Key,
                ShiftCount = g.Count(),
                TemplateEffectif = g.Sum(x => x.RequiredCount)
            })
            .ToListAsync();

        var templateBySub = templateAgg.ToDictionary(x => x.SubServiceId);

        var activeCounts = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.SubServiceId != null)
            .GroupBy(u => u.SubServiceId!.Value)
            .Select(g => new { SubServiceId = g.Key, Count = g.Count() })
            .ToListAsync();

        var activeBySub = activeCounts.ToDictionary(x => x.SubServiceId, x => x.Count);

        // v50 : effectif réellement planifiable (le générateur écarte les postes hors production).
        var planifiableCounts = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.SubServiceId != null)
            .Where(PostesProduction.Planifiable)
            .GroupBy(u => u.SubServiceId!.Value)
            .Select(g => new { SubServiceId = g.Key, Count = g.Count() })
            .ToListAsync();

        var planifiableBySub = planifiableCounts.ToDictionary(x => x.SubServiceId, x => x.Count);

        var items = subs.Select(s =>
        {
            templateBySub.TryGetValue(s.Id, out var tpl);
            activeBySub.TryGetValue(s.Id, out var active);
            planifiableBySub.TryGetValue(s.Id, out var planifiable);
            return new ShiftConfigStatusItemDto
            {
                SubServiceId = s.Id,
                SubServiceName = s.Name,
                PrimeServiceId = s.PrimeServiceId,
                HasTemplate = tpl != null && tpl.ShiftCount > 0,
                ShiftCount = tpl?.ShiftCount ?? 0,
                TemplateEffectif = tpl?.TemplateEffectif ?? 0,
                ActiveEmployeeCount = active,
                PlanifiableEmployeeCount = planifiable
            };
        }).ToList();

        return new ShiftConfigStatusResponseDto
        {
            Items = items,
            ConfiguredCount = items.Count(i => i.HasTemplate),
            TotalCount = items.Count
        };
    }

    public async Task<WeekShiftConfigResponseDto?> GetShiftConfigAsync(
        int subServiceId, string weekCode)
    {
        var snapshot = await BuildWeekShiftConfigResponseAsync(
            subServiceId, isTemplate: false, weekCode);
        if (snapshot != null) return snapshot;

        // Fallback template si pas encore de snapshot
        var template = await GetShiftTemplateAsync(subServiceId);
        if (template != null)
        {
            template.WeekCode = weekCode;
            template.IsTemplate = true;
            return template;
        }

        return null;
    }

    public async Task EnsureWeekSnapshotAsync(
        int subServiceId, string weekCode, DateOnly weekStartDate, bool forceRefresh = false)
    {
        // v64 : copie technique des horaires de la semaine — pas une modification des horaires (journal).
        using var silenceJournal = Planning.Infrastructure.Persistence.JournalActions.JournalScope.Silence(typeof(SubServiceShiftConfig));
        var existing = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId
                     && !c.IsTemplate
                     && c.WeekCode == weekCode)
            .ToListAsync();

        var template = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId && c.IsTemplate)
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync();

        if (template.Count == 0)
            throw new InvalidOperationException(
                "Aucune configuration shifts (modèle) pour ce sous-service. Configurez d'abord les shifts.");

        if (existing.Count > 0 && !forceRefresh)
        {
            // Le modèle cellule (présence min / critique) doit suivre même sans rebuild complet
            await ApplyTemplateCellSettingsToSnapshotAsync(template, existing);
            return;
        }

        // EF insère avant de supprimer : delete+insert dans le même SaveChanges
        // viole IX_SubServiceShiftConfigs_Snapshot_SubService_Week_Mode_Label.
        if (existing.Count > 0)
        {
            _context.SubServiceShiftConfigs.RemoveRange(existing);
            await SavePlanningChangesAsync(
                "Échec suppression de l'ancien snapshot de shifts");
        }

        foreach (var t in template)
        {
            _context.SubServiceShiftConfigs.Add(new SubServiceShiftConfig
            {
                SubServiceId = subServiceId,
                ShiftModeProfileId = t.ShiftModeProfileId,
                WeekCode = weekCode,
                WeekStartDate = weekStartDate,
                IsTemplate = false,
                AppliesToSaturday = t.AppliesToSaturday,
                Label = t.Label,
                StartTime = t.StartTime,
                WorkHours = t.WorkHours,
                BreakDurationMinutes = t.BreakDurationMinutes,
                BreakRangeStart = t.BreakRangeStart,
                BreakRangeEnd = t.BreakRangeEnd,
                BreakSlotsJson = t.BreakSlotsJson,
                IsCriticalCell = t.IsCriticalCell,
                RequiredCount = t.RequiredCount,
                Percentage = t.Percentage,
                MinPresencePercent = t.MinPresencePercent,
                DisplayOrder = t.DisplayOrder,
                ShiftKind = t.ShiftKind,
                CreatedAt = DateTime.UtcNow
            });
        }

        await SavePlanningChangesAsync("Échec enregistrement du snapshot de shifts");

        // Rétro-compat : templates sans ShiftKind → déduire depuis StartTime
        var snapshot = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId && !c.IsTemplate && c.WeekCode == weekCode)
            .ToListAsync();
        if (snapshot.All(c => c.ShiftKind == ShiftKind.Standard) && snapshot.Count > 0)
        {
            LevelBalanceEvaluator.ApplyShiftKindsFromStartTimes(snapshot);
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Aligne MinPresencePercent / IsCriticalCell du modèle sur un snapshot semaine existant.
    /// </summary>
    private async Task ApplyTemplateCellSettingsToSnapshotAsync(
        List<SubServiceShiftConfig> template,
        List<SubServiceShiftConfig> snapshotRows)
    {
        if (template.Count == 0 || snapshotRows.Count == 0) return;

        var isCritical = template.Any(t => t.IsCriticalCell);
        var multiMode = template.Any(t => t.ShiftModeProfileId.HasValue);
        var changed = false;

        foreach (var row in snapshotRows)
        {
            SubServiceShiftConfig? match = null;
            if (multiMode && row.ShiftModeProfileId.HasValue)
            {
                match = template.FirstOrDefault(t =>
                    t.ShiftModeProfileId == row.ShiftModeProfileId
                    && t.AppliesToSaturday == row.AppliesToSaturday
                    && string.Equals(t.Label?.Trim(), row.Label?.Trim(), StringComparison.OrdinalIgnoreCase));
                match ??= template.FirstOrDefault(t =>
                    t.ShiftModeProfileId == row.ShiftModeProfileId
                    && t.AppliesToSaturday == row.AppliesToSaturday);
            }
            else
            {
                match = template.FirstOrDefault(t =>
                    t.AppliesToSaturday == row.AppliesToSaturday
                    && string.Equals(t.Label?.Trim(), row.Label?.Trim(), StringComparison.OrdinalIgnoreCase));
                match ??= template.FirstOrDefault(t => t.AppliesToSaturday == row.AppliesToSaturday);
            }

            var minPresence = (match ?? template[0]).MinPresencePercent <= 0
                ? 0
                : Math.Clamp((match ?? template[0]).MinPresencePercent, 50, 100);
            var rowCritical = multiMode
                ? (match ?? template[0]).IsCriticalCell
                : isCritical;

            if (row.MinPresencePercent != minPresence)
            {
                row.MinPresencePercent = minPresence;
                changed = true;
            }
            if (row.IsCriticalCell != rowCritical)
            {
                row.IsCriticalCell = rowCritical;
                changed = true;
            }
            if (match?.ShiftModeProfileId != null
                && row.ShiftModeProfileId != match.ShiftModeProfileId)
            {
                var targetModeId = match.ShiftModeProfileId;
                var label = (row.Label ?? string.Empty).Trim();
                var wouldDup = snapshotRows.Any(other =>
                    !ReferenceEquals(other, row)
                    && other.WeekCode == row.WeekCode
                    && other.ShiftModeProfileId == targetModeId
                    && other.AppliesToSaturday == row.AppliesToSaturday
                    && string.Equals(
                        (other.Label ?? string.Empty).Trim(),
                        label,
                        StringComparison.OrdinalIgnoreCase));
                if (!wouldDup)
                {
                    row.ShiftModeProfileId = targetModeId;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            foreach (var row in snapshotRows)
                row.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Bloque la suppression d'un template uniquement s'il est encore cité par une demande
    /// exceptionnelle en attente (superviseur ou RH). Historique Approved/Rejected/Cancelled : OK.
    /// </summary>
    private async Task EnsureTemplatesNotReferencedByActiveExceptionalRequestsAsync(
        List<SubServiceShiftConfig> unmatchedExisting)
    {
        var removeIds = unmatchedExisting.Select(e => e.Id).ToList();
        var blocked = await _context.PlanningExceptionalRequests
            .AsNoTracking()
            .Where(r => r.RequestedShiftTemplateId != null
                        && removeIds.Contains(r.RequestedShiftTemplateId.Value)
                        && (r.Status == PlanningExceptionalRequestStatus.PendingSupervisor
                            || r.Status == PlanningExceptionalRequestStatus.PendingRh))
            .Select(r => r.RequestedShiftTemplateId!.Value)
            .Distinct()
            .ToListAsync();

        if (blocked.Count == 0) return;

        var labels = unmatchedExisting
            .Where(e => blocked.Contains(e.Id))
            .Select(e => e.Label)
            .Distinct()
            .ToList();
        throw new InvalidOperationException(
            "Impossible de supprimer le(s) shift(s) « "
            + string.Join(" », « ", labels)
            + " » : des demandes exceptionnelles en attente y font encore référence. "
            + "Modifiez ces shifts ou traitez les demandes avant de les retirer.");
    }

    /// <summary>
    /// Détache les demandes historiques (Approved/Rejected/Cancelled) d'un template
    /// avant suppression, pour éviter le blocage FK.
    /// </summary>
    private async Task DetachClosedExceptionalRequestsFromTemplatesAsync(List<int> removeIds)
    {
        if (removeIds.Count == 0) return;
        var closed = await _context.PlanningExceptionalRequests
            .Where(r => r.RequestedShiftTemplateId != null
                        && removeIds.Contains(r.RequestedShiftTemplateId.Value)
                        && r.Status != PlanningExceptionalRequestStatus.PendingSupervisor
                        && r.Status != PlanningExceptionalRequestStatus.PendingRh)
            .ToListAsync();
        foreach (var row in closed)
            row.RequestedShiftTemplateId = null;
    }

    /// <summary>
    /// Après passage en multi-modes : retire les snapshots semaine sans profil
    /// (ancien modèle unique) pour éviter IX_SubServiceShiftConfigs_Snapshot_SubService_Week_Mode_Label.
    /// </summary>
    private async Task RemoveOrphanUnmodedWeekSnapshotsAsync(int subServiceId)
    {
        var orphans = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId
                        && !c.IsTemplate
                        && c.ShiftModeProfileId == null)
            .ToListAsync();
        if (orphans.Count == 0) return;
        _context.SubServiceShiftConfigs.RemoveRange(orphans);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Après sauvegarde du modèle : propage présence min / critique à tous les snapshots semaines de la cellule.
    /// </summary>
    private async Task SyncTemplateCellSettingsToAllWeekSnapshotsAsync(int subServiceId)
    {
        var template = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId && c.IsTemplate)
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync();
        if (template.Count == 0) return;

        var snapshots = await _context.SubServiceShiftConfigs
            .Where(c => c.SubServiceId == subServiceId && !c.IsTemplate)
            .ToListAsync();
        if (snapshots.Count == 0) return;

        await ApplyTemplateCellSettingsToSnapshotAsync(template, snapshots);
    }
}
