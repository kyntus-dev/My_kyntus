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

public partial class PlanningService : IPlanningService
{
    private readonly AppDbContext _context;
    private readonly IHubContext<PlanningHub> _hubContext;
    private readonly IPlanningPerimeterResolver _perimeter;
    private readonly IDesktopPushClient? _desktopPush;
    private readonly IPilotPlanningPersonalEmailService? _pilotEmails;

    public PlanningService(
        AppDbContext context,
        IHubContext<PlanningHub> hubContext,
        IPlanningPerimeterResolver perimeter,
        IDesktopPushClient? desktopPush = null,
        IPilotPlanningPersonalEmailService? pilotEmails = null)
    {
        _context = context;
        _hubContext = hubContext;
        _perimeter = perimeter;
        _desktopPush = desktopPush;
        _pilotEmails = pilotEmails;
    }

    // ----------------------------------------------------
    // CR�ER UN PLANNING (vide, en Draft)
    // ----------------------------------------------------
    public async Task<WeeklyPlanningResponseDto> CreatePlanningAsync(CreateWeeklyPlanningDto dto)
    {
        await ValidatePlanningInputsAsync(dto.SubServiceId, dto.WeekStartDate, dto.TotalEffectif);

        var existing = await _context.WeeklyPlannings
            .FirstOrDefaultAsync(p => p.WeekCode == dto.WeekCode &&
                                      p.SubServiceId == dto.SubServiceId);
        if (existing != null)
            throw new InvalidOperationException(
                $"Planning {dto.WeekCode} existe d�j� pour ce sous-service.");

        var planning = new WeeklyPlanning
        {
            SubServiceId = dto.SubServiceId,
            WeekCode = dto.WeekCode,
            WeekStartDate = dto.WeekStartDate,
            TotalEffectif = dto.TotalEffectif,
            SaturdayGroupId = GetSaturdayGroupForWeek(dto.WeekStartDate),
            Status = PlanningStatus.Draft,
            CreatedAt = DateTime.UtcNow
        };

        _context.WeeklyPlannings.Add(planning);
        await _context.SaveChangesAsync();

        return await GetPlanningByIdAsync(planning.Id)
            ?? throw new Exception("Erreur cr�ation planning.");
    }

    // ----------------------------------------------------
    // OVERRIDE BREAK
    // ----------------------------------------------------
    public async Task<DayAssignmentDto> OverrideBreakAsync(OverrideBreakDto dto)
    {
        var assignment = await _context.ShiftAssignments
            .Include(a => a.Shift)
            .Include(a => a.SubServiceShiftConfig)
            .FirstOrDefaultAsync(a => a.Id == dto.ShiftAssignmentId)
            ?? throw new Exception("Assignment introuvable.");

        assignment.BreakTime = TimeOnly.Parse(dto.NewBreakTime);
        assignment.IsManagerOverride = true;
        await ReopenPublishedForRepublishAsync(assignment.WeeklyPlanningId);
        await _context.SaveChangesAsync();

        return MapToDayDtoNew(assignment);
    }


}
