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

// Lot 4 (v165) : partie « Manager » de PlanningService, déplacée telle quelle depuis PlanningService.cs.
public partial class PlanningService
{
    // ----------------------------------------------------
    // OVERRIDE MANAGER
    // ----------------------------------------------------
    public async Task<DayAssignmentDto> OverrideShiftAsync(OverrideShiftDto dto)
    {
        var assignment = await _context.ShiftAssignments
            .Include(a => a.Shift)
            .Include(a => a.SubServiceShiftConfig)
            .FirstOrDefaultAsync(a => a.Id == dto.ShiftAssignmentId)
            ?? throw new Exception("Assignment introuvable.");

        // v64 : aucun shift avant la date d'entrée ni après la date de sortie.
        if (dto.NewSubServiceShiftConfigId > 0)
            await RefuserSiHorsContratAsync(assignment.UserId, assignment.AssignedDate);

        // ? TOUJOURS remettre IsHoliday � false lors d'un override
        assignment.IsHoliday = false;
        assignment.IsManagerOverride = true;
        // v167 : corrigée dans la grille, la journée n'est plus celle du planning diffusé hors de l'application.
        assignment.CommuniqueHorsApplication = false;
        // v218 : l'horaire choisi ici remplace l'heure exacte posée par une demande exceptionnelle.
        assignment.HeureDebutManuelle = null;
        assignment.HeureFinManuelle = null;

        if (dto.NewSubServiceShiftConfigId > 0)
        {
            var config = await _context.SubServiceShiftConfigs
                .FindAsync(dto.NewSubServiceShiftConfigId)
                ?? throw new Exception("Config shift introuvable.");

            assignment.SubServiceShiftConfigId = dto.NewSubServiceShiftConfigId;
            assignment.ShiftId = null;
            assignment.IsOnLeave = false;
            assignment.IsHoliday = false;
            assignment.IsManagerOverride = true;

            // ? Assigner une pause automatiquement
            if (assignment.BreakTime == null)
            {
                var slots = BreakSlotPlanner.ResolveBreakSlots(config);
                if (slots.Count > 0)
                    assignment.BreakTime = slots.First();
            }

            await ReopenPublishedForRepublishAsync(assignment.WeeklyPlanningId);
            await _context.SaveChangesAsync();

            await _context.Entry(assignment)
                .Reference(a => a.SubServiceShiftConfig)
                .LoadAsync();

            return MapToDayDtoNew(assignment);
        }
        else
        {
            // ? action = 'off' ? repos (config null, shift null)
            assignment.SubServiceShiftConfigId = null;
            assignment.ShiftId = null;
            assignment.IsOnLeave = false;
            await ReopenPublishedForRepublishAsync(assignment.WeeklyPlanningId);
            await _context.SaveChangesAsync();

            return MapToDayDtoNew(assignment);
        }
    }

    /// <summary>
    /// Une correction RH sur un planning déjà validé le remet en brouillon
    /// pour que le bouton Valider republie et notifie les équipes.
    /// </summary>
    private async Task ReopenPublishedForRepublishAsync(int weeklyPlanningId)
    {
        if (weeklyPlanningId <= 0) return;
        var planning = await _context.WeeklyPlannings.FindAsync(weeklyPlanningId);
        if (planning is null || planning.Status != PlanningStatus.Published)
            return;
        planning.Status = PlanningStatus.Draft;
        planning.ValidatedBy = null;
        // v125 : la correction compte tout de suite dans le « prévu » du tableau de présence.
        planning.EnregistreLe ??= DateTime.UtcNow;
    }

    /// <summary>
    /// v125 — bouton « Enregistrer » : enregistre et VALIDE le planning (statut validé, compté dans le
    /// prévu du tableau de présence, visible dans l'application), sans notification ni e-mail.
    /// L'envoi aux équipes se fait ensuite avec « Envoyer les plannings ».
    /// </summary>
    public async Task<WeeklyPlanningResponseDto> EnregistrerPlanningAsync(int planningId, int userId)
    {
        var planning = await _context.WeeklyPlannings.FirstOrDefaultAsync(p => p.Id == planningId)
            ?? throw new InvalidOperationException("Planning introuvable.");
        if (planning.Status == PlanningStatus.Archived)
            throw new InvalidOperationException("Un planning archivé ne peut pas être enregistré.");
        if (!await _context.ShiftAssignments.AnyAsync(a => a.WeeklyPlanningId == planningId))
            throw new InvalidOperationException("Grille vide : générez le planning avant de l'enregistrer.");

        if (planning.Status == PlanningStatus.Draft)
        {
            // « Enregistrer » se clique depuis l'écran du planning : la consultation est tracée ici.
            if (userId > 0)
                await RecordConsultationAsync(planningId, userId);
            planning.Status = PlanningStatus.Published;
            planning.ValidatedBy = userId > 0 ? userId : planning.ValidatedBy;
        }
        planning.EnregistreLe = DateTime.UtcNow;
        planning.EnregistrePar = userId > 0 ? userId : planning.EnregistrePar;
        await _context.SaveChangesAsync();

        return await GetPlanningByIdAsync(planningId)
            ?? throw new InvalidOperationException("Planning introuvable.");
    }

    /// <summary>
    /// v125 — bouton « Envoyer les plannings » : prévient seulement les équipes (notification dans
    /// l'application, poste de travail, e-mail du planning) ; ne change rien au planning.
    /// Le planning doit avoir été enregistré (validé) avant.
    /// </summary>
    public async Task<WeeklyPlanningResponseDto> EnvoyerPlanningAsync(int planningId, int userId)
    {
        var planning = await _context.WeeklyPlannings
            .Include(p => p.ShiftAssignments)
            .Include(p => p.SubService)
            .FirstOrDefaultAsync(p => p.Id == planningId)
            ?? throw new InvalidOperationException("Planning introuvable.");
        if (planning.Status != PlanningStatus.Published)
            throw new InvalidOperationException(
                "Enregistrez d'abord le planning (il le valide), puis envoyez-le.");

        await EnvoyerAuxEquipesAsync(planning);

        return await GetPlanningByIdAsync(planningId)
            ?? throw new InvalidOperationException("Planning introuvable.");
    }

    // ----------------------------------------------------
    // COMMENTAIRES MANAGER
    // ----------------------------------------------------
    public async Task<PlanningCommentDto> SaveCommentAsync(SavePlanningCommentDto dto)
    {
        var planning = await _context.WeeklyPlannings.FindAsync(dto.WeeklyPlanningId)
            ?? throw new Exception("Planning introuvable.");

        if (planning.Status == PlanningStatus.Archived)
            throw new InvalidOperationException(
                "Impossible d'ajouter un commentaire sur un planning archivé.");

        var existing = await _context.PlanningComments
            .FirstOrDefaultAsync(c =>
                c.WeeklyPlanningId == dto.WeeklyPlanningId &&
                c.UserId == dto.UserId);

        if (existing != null)
        {
            existing.Comment = dto.Comment;
            existing.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            existing = new PlanningComment
            {
                WeeklyPlanningId = dto.WeeklyPlanningId,
                UserId = dto.UserId,
                Comment = dto.Comment,
                CreatedBy = dto.CreatedBy,
                CreatedAt = DateTime.UtcNow
            };
            _context.PlanningComments.Add(existing);
        }

        await _context.SaveChangesAsync();

        var user = await _context.Users.FindAsync(dto.UserId);
        return new PlanningCommentDto
        {
            Id = existing.Id,
            UserId = existing.UserId,
            FullName = user != null ? UserDisplayName.Format(user.FirstName, user.LastName) : "",
            Comment = existing.Comment,
            CreatedAt = existing.CreatedAt,
            UpdatedAt = existing.UpdatedAt
        };
    }

    public async Task DeleteCommentAsync(int planningId, int userId)
    {
        var comment = await _context.PlanningComments
            .FirstOrDefaultAsync(c =>
                c.WeeklyPlanningId == planningId &&
                c.UserId == userId);

        if (comment != null)
        {
            _context.PlanningComments.Remove(comment);
            await _context.SaveChangesAsync();
        }
    }

    public async Task<IEnumerable<PlanningCommentDto>> GetCommentsAsync(int planningId)
    {
        return await _context.PlanningComments
            .Include(c => c.User)
            .Where(c => c.WeeklyPlanningId == planningId)
            .Select(c => new PlanningCommentDto
            {
                Id = c.Id,
                UserId = c.UserId,
                FullName = UserDisplayName.Format(c.User.FirstName, c.User.LastName),
                Comment = c.Comment,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt
            })
            .ToListAsync();
    }
}
