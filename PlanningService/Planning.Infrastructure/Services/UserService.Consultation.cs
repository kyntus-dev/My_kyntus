using System.Security.Claims;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Kyntus.Messaging.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Messaging.Publishers;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Security;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using Planning.Application.Users;
using Planning.Domain.Entities;

using Planning.Application.Abstractions.EmployeeImport;

namespace Planning.Infrastructure.Services;

// Lot 4 (v165) : partie « Consultation » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    public async Task<List<UserDto>> GetAllUsersAsync()
    {
        // Lecture seule : sans suivi EF, et une requête par collection incluse (évite le produit
        // cartésien Users × services gérés × cellules gérées, très lent quand l'effectif grandit).
        var users = await _context.Users
            .AsNoTracking()
            .AsSplitQuery()
            .Include(u => u.Role)
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
                    .ThenInclude(s => s.Floor)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s.Service)
                        .ThenInclude(s => s.Floor)
            .Include(u => u.ManagedServices)
                .ThenInclude(us => us.Service)
                    .ThenInclude(s => s.Floor)
            .ToListAsync();

        var customByUser = await _fieldService.LoadCustomFieldsForUsersAsync(users.Select(u => u.Id).ToList());
        var hrByUser = await LoadHrProfilesAsync(users.Select(u => u.Id).ToList());
        var orgCtx = await LoadOrgNameContextAsync();
        return users.Select(u => ToDto(u, customByUser.GetValueOrDefault(u.Id), orgCtx, hrByUser.GetValueOrDefault(u.Id))).ToList();
    }

    public async Task<List<UserDto>> GetUsersForSupervisorAsync(
        int authUserId,
        CancellationToken ct = default)
    {
        var supervisorId = await _context.Users
            .Where(u => u.AuthUserId == authUserId && u.IsActive)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);

        if (supervisorId == 0)
            return [];

        var allowedSubServiceIds =
            await _perimeter.GetManagedSubServiceIdsAsync(supervisorId, ct);
        // v130 : plus les agents dont la fiche le désigne comme responsable ajouté (v126).
        var ajoutes = await AgentsResponsableAjouteAsync(supervisorId, ct);

        if (allowedSubServiceIds.Count == 0 && ajoutes.Count == 0)
            return [];

        var users = await _context.Users
            .AsNoTracking()
            .AsSplitQuery()
            .Include(u => u.Role)
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
                    .ThenInclude(s => s!.Floor)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s!.Service)
            .Include(u => u.ManagedServices)
                .ThenInclude(us => us.Service)
                    .ThenInclude(s => s!.Floor)
            .Where(u => u.IsActive
                        && ((u.SubServiceId.HasValue && allowedSubServiceIds.Contains(u.SubServiceId.Value))
                            || ajoutes.Contains(u.Id)))
            .ToListAsync(ct);

        var customByUser = await _fieldService
            .LoadCustomFieldsForUsersAsync(users.Select(u => u.Id).ToList());
        var hrByUser = await LoadHrProfilesAsync(users.Select(u => u.Id).ToList());
        var orgCtx = await LoadOrgNameContextAsync();

        return users
            .Select(u => ToDto(
                u,
                customByUser.GetValueOrDefault(u.Id),
                orgCtx,
                hrByUser.GetValueOrDefault(u.Id)))
            .ToList();
    }

    public async Task<bool> CanSupervisorAccessSubServiceAsync(
        int authUserId,
        int subServiceId,
        CancellationToken ct = default)
    {
        var supervisorId = await _context.Users
            .Where(u => u.AuthUserId == authUserId && u.IsActive)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);

        if (supervisorId == 0)
            return false;

        var allowed = await _perimeter
            .GetManagedSubServiceIdsAsync(supervisorId, ct);

        return allowed.Contains(subServiceId);
    }

    public async Task<bool> CanSupervisorAccessUserAsync(
        int authUserId,
        int targetUserId,
        CancellationToken ct = default)
    {
        var targetSubServiceId = await _context.Users
            .Where(u => u.Id == targetUserId && u.IsActive)
            .Select(u => u.SubServiceId)
            .FirstOrDefaultAsync(ct);

        return targetSubServiceId.HasValue
            && await CanSupervisorAccessSubServiceAsync(
                authUserId,
                targetSubServiceId.Value,
                ct);
    }
    public async Task<List<UserDto>> GetUsersBySubServiceAsync(int subServiceId)
    {
        var users = await _context.Users
            .AsNoTracking()
            .AsSplitQuery()
            .Include(u => u.Role)
            .Include(u => u.SubService)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s.Service)
            .Where(u => u.SubServiceId == subServiceId)
            .ToListAsync();

        var customByUser = await _fieldService.LoadCustomFieldsForUsersAsync(users.Select(u => u.Id).ToList());
        var hrByUser = await LoadHrProfilesAsync(users.Select(u => u.Id).ToList());
        var orgCtx = await LoadOrgNameContextAsync();
        return users.Select(u => ToDto(u, customByUser.GetValueOrDefault(u.Id), orgCtx, hrByUser.GetValueOrDefault(u.Id))).ToList();
    }

    public async Task<UserDto?> GetUserByIdAsync(int id)
    {
        var user = await _context.Users
            .Include(u => u.Role)
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
                    .ThenInclude(s => s.Floor)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s.Service)
                        .ThenInclude(s => s.Floor)
            .Include(u => u.ManagedServices)
                .ThenInclude(us => us.Service)
                    .ThenInclude(s => s.Floor)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user is null)
            return null;

        var customByUser = await _fieldService.LoadCustomFieldsForUsersAsync([user.Id]);
        var hrProfile = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id);
        var orgCtx = await LoadOrgNameContextAsync();
        return ToDto(user, customByUser.GetValueOrDefault(user.Id), orgCtx, hrProfile);
    }

    public async Task<UserDto?> GetUserByGuidAsync(Guid employeeGuid)
    {
        if (employeeGuid == Guid.Empty)
            return null;

        var id = await _context.Users.AsNoTracking()
            .Where(u => u.Guid == employeeGuid)
            .Select(u => u.Id)
            .FirstOrDefaultAsync();
        return id == 0 ? null : await GetUserByIdAsync(id);
    }

    public async Task<bool> IsEmailUniqueAsync(string email, int? excludeId = null)
    {
        var trimmed = email.Trim();
        var usedInPlanning = await _context.Users
            .AnyAsync(u => u.Email == trimmed && u.Id != excludeId);
        if (usedInPlanning)
            return false;

        if (!IsDirectoryWriteMaster())
            return true;

        Guid? excludeGuid = null;
        if (excludeId.HasValue)
        {
            excludeGuid = await _context.Users.AsNoTracking()
                .Where(u => u.Id == excludeId.Value)
                .Select(u => u.Guid)
                .FirstOrDefaultAsync();
            if (excludeGuid == Guid.Empty)
                excludeGuid = null;
        }

        var usedInDirectory = await _directoryEmployeeWrite.IsEmailUsedInDirectoryAsync(trimmed, excludeGuid);
        return !usedInDirectory;
    }
    public async Task<UserDto?> GetUserByAuthIdAsync(int authUserId)
    {
        if (authUserId <= 0)
            return null;

        var user = await _context.Users
            .Include(u => u.Role)
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s.Service)
            .Include(u => u.ManagedServices)
                .ThenInclude(us => us.Service)
                    .ThenInclude(s => s.Floor)
            .FirstOrDefaultAsync(u => u.AuthUserId == authUserId);

        if (user is null)
            return null;

        var customByUser = await _fieldService.LoadCustomFieldsForUsersAsync([user.Id]);
        var hrProfile = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id);
        var orgCtx = await LoadOrgNameContextAsync();
        return ToDto(user, customByUser.GetValueOrDefault(user.Id), orgCtx, hrProfile);
    }

    public async Task<UserDto?> GetUserByEmailAsync(string email)
    {
        var needle = email.Trim().ToLowerInvariant();
        if (needle.Length == 0)
            return null;

        var user = await _context.Users
            .Include(u => u.Role)
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s.Service)
            .Include(u => u.ManagedServices)
                .ThenInclude(us => us.Service)
                    .ThenInclude(s => s.Floor)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == needle);

        if (user is null)
            return null;

        var customByUser = await _fieldService.LoadCustomFieldsForUsersAsync([user.Id]);
        var hrProfile = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id);
        var orgCtx = await LoadOrgNameContextAsync();
        return ToDto(user, customByUser.GetValueOrDefault(user.Id), orgCtx, hrProfile);
    }

    private async Task<bool> IsUserInSupervisorCelluleAsync(User supervisor, User target, CancellationToken ct)
    {
        var targetCellule = target.SubService?.Service?.PrimeCelluleId;
        if (string.IsNullOrWhiteSpace(targetCellule)) return false;

        var supervisorCellules = await _context.UserManagedServices.AsNoTracking()
            .Where(us => us.UserId == supervisor.Id)
            .Select(us => us.Service.PrimeCelluleId)
            .ToListAsync(ct);

        if (supervisor.SubService?.Service?.PrimeCelluleId is { } ownCellule)
            supervisorCellules.Add(ownCellule);

        // Ancre ManagedSubServices (legacy) : cellules via sous-services managés
        var fromSubs = await _context.UserSubServices.AsNoTracking()
            .Where(us => us.UserId == supervisor.Id)
            .Select(us => us.SubService.Service.PrimeCelluleId)
            .ToListAsync(ct);
        supervisorCellules.AddRange(fromSubs);

        return supervisorCellules.Any(c => string.Equals(c, targetCellule, StringComparison.Ordinal));
    }

    private async Task<bool> IsUserInReferentServiceResponsibilityAsync(User referent, User target, CancellationToken ct)
    {
        var targetService = target.SubService?.PrimeServiceId;
        if (string.IsNullOrWhiteSpace(targetService))
            return false;

        var managedServiceIds = await _context.UserSubServices.AsNoTracking()
            .Where(us => us.UserId == referent.Id)
            .Select(us => us.SubService.PrimeServiceId)
            .ToListAsync(ct);

        if (referent.SubService?.PrimeServiceId is { } primary)
            managedServiceIds.Add(primary);

        if (!managedServiceIds.Any(s => string.Equals(s, targetService, StringComparison.Ordinal)))
            return false;

        var targetHr = await _context.UserHrProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == target.Id, ct);
        if (targetHr?.ReferentTechniqueId is { } refId && refId != Guid.Empty)
            return refId == referent.Guid;

        return true;
    }

    public async Task<List<UserDto>> GetManagersBySubServiceAsync(int subServiceId, CancellationToken ct = default)
    {
        var users = await _context.UserSubServices
            .Include(us => us.User).ThenInclude(u => u.Role)
            .Include(us => us.User).ThenInclude(u => u.SubService)
            .Include(us => us.User)
                .ThenInclude(u => u.ManagedSubServices)
                    .ThenInclude(ms => ms.SubService)
                        .ThenInclude(s => s.Service)
            .Where(us => us.SubServiceId == subServiceId)
            .Select(us => us.User)
            .Distinct()
            .ToListAsync(ct);

        return users.Select(u => new UserDto
        {
            Id = u.Id,
            RoleId = u.RoleId,
            RoleName = u.Role?.Name ?? string.Empty,
            SubServiceId = u.SubServiceId,
            SubServiceName = u.SubService?.Name,
            ManagedSubServices = u.ManagedSubServices?.Select(ms => new SubServiceSimpleDto
            {
                Id = ms.SubService.Id,
                Name = ms.SubService.Name,
                ServiceName = ms.SubService.Service?.Name ?? string.Empty
            }).ToList() ?? [],
            FirstName = u.FirstName,
            LastName = u.LastName,
            HireDate = u.HireDate,
            Email = u.Email,
            IsActive = u.IsActive,
            CreatedAt = u.CreatedAt
        }).ToList();
    }
}
