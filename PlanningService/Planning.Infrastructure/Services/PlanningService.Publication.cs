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

// Lot 4 (v165) : partie « Publication » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // PUBLIER (validation Admin/RH — consultation obligatoire)
    // ----------------------------------------------------
    public async Task RecordConsultationAsync(int planningId, int userId)
    {
        var exists = await _context.WeeklyPlannings.AnyAsync(p => p.Id == planningId);
        if (!exists) throw new InvalidOperationException("Planning introuvable.");

        var existing = await _context.PlanningConsultations
            .FirstOrDefaultAsync(c => c.PlanningId == planningId && c.UserId == userId);

        if (existing != null)
        {
            existing.ConsultedAt = DateTime.UtcNow;
        }
        else
        {
            _context.PlanningConsultations.Add(new PlanningConsultation
            {
                PlanningId = planningId,
                UserId = userId,
                ConsultedAt = DateTime.UtcNow
            });
        }

        await _context.SaveChangesAsync();
    }

    public async Task<bool> HasConsultedAsync(int planningId, int userId) =>
        await _context.PlanningConsultations
            .AnyAsync(c => c.PlanningId == planningId && c.UserId == userId);

    public async Task<WeeklyPlanningResponseDto> PublishPlanningAsync(int planningId, int validatorId)
    {
        var planning = await _context.WeeklyPlannings
            .Include(p => p.ShiftAssignments)
            .Include(p => p.SubService)
            .FirstOrDefaultAsync(p => p.Id == planningId);

        if (planning == null) throw new Exception("Planning introuvable");

        if (planning.Status != PlanningStatus.Draft)
            throw new InvalidOperationException("Seuls les brouillons peuvent être validés.");

        var consulted = await HasConsultedAsync(planningId, validatorId);
        if (!consulted)
            throw new InvalidOperationException(
                "Consultation obligatoire avant validation. Ouvrez d'abord le planning.");

        // Anomalies niveau : warning coverage uniquement — ne bloque pas la publication.

        planning.Status = PlanningStatus.Published;
        planning.ValidatedBy = validatorId;
        planning.EnregistreLe = DateTime.UtcNow;
        planning.EnregistrePar = validatorId;
        await _context.SaveChangesAsync();

        // Validation + envoi en une fois (validation groupée) : même envoi que « Envoyer les plannings ».
        await EnvoyerAuxEquipesAsync(planning);

        return await GetPlanningByIdAsync(planning.Id)
            ?? throw new Exception("Erreur publication planning.");
    }

    /// <summary>
    /// v125 — Envoi aux équipes d'un planning validé : notification dans l'application, poste de
    /// travail et e-mail du planning à chaque agent affecté. Ne modifie pas le planning (sauf EnvoyeLe).
    /// </summary>
    private async Task EnvoyerAuxEquipesAsync(WeeklyPlanning planning)
    {
        var planningUserIds = planning.ShiftAssignments
            .Select(a => a.UserId)
            .Distinct()
            .ToList();

        var users = await _context.Users
            .Where(u => planningUserIds.Contains(u.Id) && u.AuthUserId != null)
            .Select(u => new { u.Id, u.AuthUserId })
            .ToListAsync();

        var alreadyNotified = await _context.PlanningNotifications
            .AnyAsync(n => n.WeeklyPlanningId == planning.Id);
        var message = alreadyNotified
            ? $"Votre planning {planning.WeekCode} a été mis à jour — veuillez le consulter."
            : $"Votre planning {planning.WeekCode} est disponible !";
        var subServiceName = planning.SubService.Name;
        const string deepLink = "/mes-plannings";
        var created = new List<PlanningNotification>();

        foreach (var user in users)
        {
            var notif = new PlanningNotification
            {
                UserId = user.Id,
                AuthUserId = user.AuthUserId!.Value,
                WeeklyPlanningId = planning.Id,
                WeekCode = planning.WeekCode,
                SubServiceName = subServiceName,
                Message = message,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };
            _context.PlanningNotifications.Add(notif);
            created.Add(notif);
        }

        // Persister d'abord pour disposer des Id avant le push SignalR
        await _context.SaveChangesAsync();

        foreach (var notif in created)
        {
            await _hubContext.Clients
                .Group($"user_{notif.AuthUserId}")
                .SendAsync("PlanningPublished", new
                {
                    id = notif.Id,
                    weekCode = notif.WeekCode,
                    subServiceName = notif.SubServiceName,
                    message = notif.Message,
                    weeklyPlanningId = notif.WeeklyPlanningId,
                    deepLink,
                    createdAt = notif.CreatedAt,
                    isRead = false
                });
        }

        var desktopRecipients = created.Select(n => n.AuthUserId).Distinct().ToList();
        if (_desktopPush is not null && desktopRecipients.Count > 0)
        {
            await _desktopPush.NotifyAsync(new DesktopPushRequest(
                desktopRecipients,
                [],
                "Planning",
                $"Le planning de la semaine {planning.WeekCode} est disponible.",
                "planning",
                deepLink));
        }

        // E-mail du planning à chaque agent affecté (premier envoi ou mise à jour d'un planning déjà diffusé).
        if (_pilotEmails is not null)
            await _pilotEmails.SendToAssignedPilotsAsync(planning.Id, updated: alreadyNotified);

        planning.EnvoyeLe = DateTime.UtcNow;
        await _context.SaveChangesAsync();
    }

    public async Task NotifyPlanningRepublishedAsync(int planningId, string? reason = null)
    {
        var planning = await _context.WeeklyPlannings
            .Include(p => p.ShiftAssignments)
            .Include(p => p.SubService)
            .FirstOrDefaultAsync(p => p.Id == planningId);

        if (planning == null)
            return;

        // Planning repassé en brouillon : aucun e-mail aux agents tant que le superviseur
        // (ou RH / Admin) ne l'a pas validé à nouveau ; la validation enverra la mise à jour.
        if (planning.Status != PlanningStatus.Published)
            return;

        if (_pilotEmails is not null)
            await _pilotEmails.SendToAssignedPilotsAsync(planning.Id, updated: true);

        var subServiceName = planning.SubService?.Name ?? "";
        var reasonText = string.IsNullOrWhiteSpace(reason)
            ? "mise à jour du planning"
            : reason.Trim();

        var agentMsg = $"Votre planning {planning.WeekCode} a été mis à jour — veuillez le consulter.";
        var supervisorMsg =
            "Le planning de votre équipe a été régénéré, veuillez les informer de consulter leurs plannings.";
        var rhMsg =
            $"Alerte RH : planning régénéré pour « {reasonText} » — {subServiceName} ({planning.WeekCode}).";

        var recipients = new Dictionary<int, (int AuthUserId, string Message, string DeepLink)>();

        // Agents affectés
        var planningUserIds = planning.ShiftAssignments.Select(a => a.UserId).Distinct().ToList();
        var agents = await _context.Users
            .Where(u => planningUserIds.Contains(u.Id) && u.AuthUserId != null)
            .Select(u => new { u.Id, AuthUserId = u.AuthUserId!.Value })
            .ToListAsync();
        foreach (var a in agents)
            recipients[a.Id] = (a.AuthUserId, agentMsg, "/mes-plannings");

        // Superviseurs / managers du SubService (Managed* + fallback SubServiceId)
        var supervisors = await _context.Users
            .Include(u => u.Role)
            .Include(u => u.ManagedSubServices)
            .Include(u => u.ManagedServices)
            .Where(u => u.IsActive && u.AuthUserId != null)
            .ToListAsync();

        var subService = await _context.SubServices
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == planning.SubServiceId);
        var serviceId = subService?.ServiceId ?? 0;

        foreach (var u in supervisors)
        {
            var role = u.Role?.Name ?? "";
            var isSupRole = string.Equals(role, KyntusRoleNames.Superviseur, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(role, KyntusRoleNames.Manager, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(role, KyntusRoleNames.ReferentTechnique, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(role, KyntusRoleNames.Coach, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(role, KyntusRoleNames.ChefDeProjet, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(role, KyntusRoleNames.Rp, StringComparison.OrdinalIgnoreCase);
            if (!isSupRole) continue;

            var managedSubs = u.ManagedSubServices?.Select(m => m.SubServiceId).ToHashSet()
                              ?? new HashSet<int>();
            var managedSvcs = u.ManagedServices?.Select(m => m.ServiceId).ToHashSet()
                              ?? new HashSet<int>();
            var inScope = managedSubs.Contains(planning.SubServiceId)
                          || (serviceId > 0 && managedSvcs.Contains(serviceId))
                          || (managedSubs.Count == 0 && managedSvcs.Count == 0
                              && u.SubServiceId == planning.SubServiceId);
            if (!inScope) continue;

            recipients[u.Id] = (u.AuthUserId!.Value, supervisorMsg, "/planning/equipe");
        }

        // RH / Admin — alerte dédiée (écrase si même user)
        var rhAdmins = await _context.Users
            .Include(u => u.Role)
            .Where(u => u.IsActive && u.AuthUserId != null
                        && u.Role != null
                        && (u.Role.Name == KyntusRoleNames.Rh || u.Role.Name == KyntusRoleNames.Admin
                            || u.Role.Name == "rh" || u.Role.Name == "admin"))
            .ToListAsync();
        foreach (var u in rhAdmins)
            recipients[u.Id] = (u.AuthUserId!.Value, rhMsg, $"/planning/{planning.Id}");

        var created = new List<(PlanningNotification Notif, string DeepLink)>();
        foreach (var (userId, (authUserId, message, deepLink)) in recipients)
        {
            var notif = new PlanningNotification
            {
                UserId = userId,
                AuthUserId = authUserId,
                WeeklyPlanningId = planning.Id,
                WeekCode = planning.WeekCode,
                SubServiceName = subServiceName,
                Message = message,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };
            _context.PlanningNotifications.Add(notif);
            created.Add((notif, deepLink));
        }

        await _context.SaveChangesAsync();

        foreach (var (notif, deepLink) in created)
        {
            await _hubContext.Clients
                .Group($"user_{notif.AuthUserId}")
                .SendAsync("PlanningPublished", new
                {
                    id = notif.Id,
                    weekCode = notif.WeekCode,
                    subServiceName = notif.SubServiceName,
                    message = notif.Message,
                    weeklyPlanningId = notif.WeeklyPlanningId,
                    deepLink,
                    createdAt = notif.CreatedAt,
                    isRead = false
                });
        }
    }

    // ----------------------------------------------------
    // NOTIFICATIONS DE PUBLICATION (persist�es)
    // ----------------------------------------------------
    public async Task<IEnumerable<PlanningNotificationDto>> GetMyNotificationsAsync(int authUserId)
    {
        var rows = await _context.PlanningNotifications
            .Where(n => n.AuthUserId == authUserId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .ToListAsync();

        return rows.Select(n => new PlanningNotificationDto
        {
            Id = n.Id,
            WeeklyPlanningId = n.WeeklyPlanningId,
            WeekCode = n.WeekCode,
            SubServiceName = n.SubServiceName,
            Message = n.Message,
            IsRead = n.IsRead,
            CreatedAt = n.CreatedAt,
            // v62 : lien enregistré avec la notification ; sinon déduit du type (anciennes notifications).
            DeepLink = string.IsNullOrWhiteSpace(n.Lien) ? ResolveNotificationDeepLink(n.WeekCode, n.SubServiceName, n.Message) : n.Lien,
            Categorie = n.Categorie,
            AuteurNom = n.AuteurNom,
            AuteurAuthId = n.AuteurAuthId
        });
    }

    /// <summary>Route SPA dérivée du type de notification (planning / formation / demande).</summary>
    public static string ResolveNotificationDeepLink(string weekCode, string subServiceName, string message)
    {
        var sub = (subServiceName ?? string.Empty).Trim();
        var code = (weekCode ?? string.Empty).ToUpperInvariant();

        if (sub.Contains("Demande", StringComparison.OrdinalIgnoreCase))
        {
            if ((message ?? string.Empty).Contains("Nouvelle demande", StringComparison.OrdinalIgnoreCase))
                return "/planning/change-requests";
            return "/mes-plannings";
        }

        if (code.StartsWith("SAT-IMBALANCE-", StringComparison.Ordinal))
            return "/prime";

        if (code.StartsWith("INIT-DOCS-", StringComparison.Ordinal))
            return "/formations?tab=initial";

        if (code.StartsWith("TRAINING-ANIM-", StringComparison.Ordinal)
            || code.StartsWith("TRAINING-START-ANIM-", StringComparison.Ordinal))
            return "/mes-sessions";

        if (code.StartsWith("TRAIN-", StringComparison.Ordinal)
            || code.StartsWith("TRAINING-", StringComparison.Ordinal)
            || sub.Contains("Formation", StringComparison.OrdinalIgnoreCase))
            return "/mes-formations";

        return "/mes-plannings";
    }

    public async Task MarkNotificationReadAsync(int id, int authUserId)
    {
        var notif = await _context.PlanningNotifications
            .FirstOrDefaultAsync(n => n.Id == id && n.AuthUserId == authUserId);
        if (notif is null || notif.IsRead) return;

        notif.IsRead = true;
        notif.ReadAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
    }

    /// <summary>v109 — « Supprimer » sur une notification : retirée de la cloche de son destinataire seulement.</summary>
    public async Task<bool> DeleteNotificationAsync(int id, int authUserId)
    {
        var notif = await _context.PlanningNotifications
            .FirstOrDefaultAsync(n => n.Id == id && n.AuthUserId == authUserId);
        if (notif is null) return false;
        _context.PlanningNotifications.Remove(notif);
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task MarkAllNotificationsReadAsync(int authUserId)
    {
        var unread = await _context.PlanningNotifications
            .Where(n => n.AuthUserId == authUserId && !n.IsRead)
            .ToListAsync();
        if (unread.Count == 0) return;

        var now = DateTime.UtcNow;
        foreach (var n in unread)
        {
            n.IsRead = true;
            n.ReadAt = now;
        }
        await _context.SaveChangesAsync();
    }
}
