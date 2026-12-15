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

// Lot 4 (v165) : partie « Creation » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    public async Task<UserDto> CreateUserAsync(CreateUserDto dto)
    {
        // v47 : le mail interne est facultatif. Sans adresse, une adresse provisoire réservée est
        // posée (fiche unique en base, aucun compte de connexion, aucun e-mail envoyé) ; elle sera
        // remplacée par la vraie adresse à l'import (Utilisateurs › Mails internes).
        PreparerMailInterneCreation(dto);
        if (!await IsEmailUniqueAsync(dto.Email))
            throw new InvalidOperationException($"L'adresse email « {dto.Email.Trim()} » est déjà utilisée.");

        ValidateCreateUserHrDates(dto);
        // v64 : date d'embauche, d'entrée et de sortie jamais un dimanche (saisie de l'écran Employés).
        RefuserDimanche(DateOnly.FromDateTime(dto.HireDate.Date), null, "La date d'embauche");
        RefuserDimanche(dto.HrProfile?.DateEntree, null, "La date d'entrée");
        RefuserDimanche(dto.HrProfile?.DateSortie, null, "La date de sortie");
        await _fieldService.ValidateCustomFieldsForCreateAsync(dto.CustomFields);

        if (IsDirectoryWriteMaster())
            return await CreateUserDirectoryFirstAsync(dto, null, requireAuthSuccess: true);

        var password = PasswordGenerator.Generate();
        var user = new User
        {
            RoleId = dto.RoleId,
            SubServiceId = dto.SubServiceId,
            FirstName = dto.FirstName,
            LastName = dto.LastName,
            Email = dto.Email,
            HireDate = dto.HireDate,
            Level = dto.Level,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        await _context.Entry(user).Reference(u => u.Role).LoadAsync();
        // v47 : sans mail interne, aucun compte de connexion n'est créé.
        if (MailInterne.EstReel(user.Email))
            await SyncToAuthServiceAsync(user, password);

        await PublishEmployeCreatedForUserAsync(user, dto.SubServiceId);
        await _context.SaveChangesAsync();

        var directoryOk = await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);
        if (!directoryOk && IsDirectoryEnsureRequired())
        {
            await RollbackCreatedUserAsync(user);
            throw new InvalidOperationException(
                "L'employé a été créé localement mais la synchronisation avec l'annuaire (Directory) a échoué. Réessayez ou contactez l'administrateur.");
        }

        await _fieldService.UpsertCustomFieldsAsync(user.Id, dto.CustomFields, isCreate: true);

        if (user.SubServiceId is int subId)
            await EnsureBalancedSaturdayGroupAsync(user.Id, subId);

        var created = await GetUserByIdAsync(user.Id)
            ?? throw new Exception("Erreur création utilisateur.");
        created.GeneratedPassword = MailInterne.EstReel(user.Email) ? password : null;
        return created;
    }

    private async Task<UserDto> CreateUserDirectoryFirstAsync(
        CreateUserDto dto,
        string? importPassword,
        bool requireAuthSuccess = false)
    {
        if (dto is CreateUserFromImportDto importDto)
            return await CreateUserDirectoryFirstFromImportAsync(importDto, requireAuthSuccess);

        return await CreateUserDirectoryFirstCoreAsync(dto, importPassword, requireAuthSuccess);
    }

    /// <summary>v64 : refuse une date (nouvelle ou modifiée) tombant un dimanche.</summary>
    internal static void RefuserDimanche(DateOnly? valeur, DateOnly? actuelle, string libelle)
    {
        if (valeur is DateOnly d && d.DayOfWeek == DayOfWeek.Sunday && d != actuelle)
            throw new InvalidOperationException($"{libelle} ne peut pas être un dimanche ({d:dd/MM/yyyy}).");
    }

    private static void ValidateCreateUserHrDates(CreateUserDto dto)
    {
        var hr = dto.HrProfile;
        if (hr is null || !hr.EnFormation)
            return;

        if (hr.DateDebutFormation is null)
            throw new InvalidOperationException("La date de début de formation est obligatoire.");
        if (hr.DateFinFormationPrevue is null)
            throw new InvalidOperationException("La date de fin de formation prévue est obligatoire.");
        if (hr.DateFinFormationPrevue < hr.DateDebutFormation)
            throw new InvalidOperationException(
                "La date de fin de formation doit être postérieure ou égale à la date de début.");
        if (hr.DateEntree is not null && hr.DateDebutFormation < hr.DateEntree)
            throw new InvalidOperationException(
                "La date de début de formation doit être postérieure ou égale à la date d'entrée.");

        var hire = DateOnly.FromDateTime(dto.HireDate.Date);
        if (hr.DateFinFormationPrevue < hire)
            throw new InvalidOperationException(
                "La date de fin de formation doit être postérieure ou égale à la date d'embauche.");
    }

    private async Task<UserDto> CreateUserDirectoryFirstCoreAsync(
        CreateUserDto dto,
        string? importPassword,
        bool requireAuthSuccess = false,
        bool isActive = true)
    {
        ValidateCreateUserHrDates(dto);

        var role = await _context.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == dto.RoleId);
        var roleName = role?.Name ?? KyntusRoleNames.Employee;

        string? primeServiceId = null;
        if (dto.SubServiceId.HasValue)
        {
            primeServiceId = await _context.SubServices.AsNoTracking()
                .Where(ss => ss.Id == dto.SubServiceId.Value)
                .Select(ss => ss.PrimeServiceId)
                .FirstOrDefaultAsync();
        }

        var directoryResult = await _directoryEmployeeWrite.TryCreateEmployeeAsync(
            dto.FirstName,
            dto.LastName,
            dto.Email,
            roleName,
            primeServiceId,
            dto.HireDate);

        if (!directoryResult.Success)
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(directoryResult.ErrorMessage)
                    ? "La création dans l'annuaire (Directory) a échoué. Réessayez ou contactez l'administrateur."
                    : directoryResult.ErrorMessage);

        var password = ResolveOrGeneratePassword(importPassword);
        User? user = null;
        var committed = false;

        try
        {
            user = new User
            {
                Guid = directoryResult.EmployeeId,
                RoleId = dto.RoleId,
                SubServiceId = dto.SubServiceId,
                FirstName = dto.FirstName,
                LastName = dto.LastName,
                Email = dto.Email,
                HireDate = dto.HireDate,
                Level = dto.Level,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
                IsActive = isActive,
                CreatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            await _context.Entry(user).Reference(u => u.Role).LoadAsync();

            // v47 : sans mail interne, aucun compte de connexion n'est créé.
            if (MailInterne.EstReel(user.Email))
            {
                await SyncToAuthServiceAsync(user, password);

                if (requireAuthSuccess && !user.AuthUserId.HasValue)
                {
                    throw new InvalidOperationException(
                        "La synchronisation Auth a échoué. L'employé n'a pas été conservé.");
                }
            }

            await _fieldService.UpsertCustomFieldsAsync(user.Id, dto.CustomFields, isCreate: true);
            await UpsertLocalHrProfileAsync(user.Id, dto.ChefDeProjetId, dto.SuperviseurId, dto.ReferentTechniqueId, dto.HrProfile, dto.NiveauExpertiseMetier, dto.ResponsablesSupplementaires);

            // Un seul write Directory supplémentaire seulement si mentors / formation à pousser.
            var needsHrDirectorySync = dto.ChefDeProjetId.HasValue
                || dto.SuperviseurId.HasValue
                || dto.ReferentTechniqueId.HasValue
                || dto.ResponsablesSupplementaires is { ChefsDeProjet.Count: > 0 } or { Superviseurs.Count: > 0 } or { ReferentsTechniques.Count: > 0 }
                || dto.NiveauExpertiseMetier is not null
                || dto.HrProfile is { EnFormation: true };
            if (needsHrDirectorySync)
                await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user);

            await PublishEmployeCreatedForUserAsync(user, dto.SubServiceId, skipRemoteSupervisorLookup: true);
            await _context.SaveChangesAsync();

            if (user.SubServiceId is int subId)
                await EnsureBalancedSaturdayGroupAsync(user.Id, subId);

            // Import hot path : pas de GetUserById / LoadOrgNameContext (GET all employees Directory).
            var hrProfile = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id);
            var resultDto = ToDto(user, null, EmptyOrgNameContext, hrProfile);
            resultDto.GeneratedPassword = MailInterne.EstReel(user.Email) ? password : null;
            committed = true;
            return resultDto;
        }
        catch
        {
            if (!committed)
            {
                try
                {
                    if (user is { Id: > 0 })
                        await RollbackImportCreatedUserCoreAsync(user);
                    else
                        await _directoryEmployeeWrite.TryDeleteEmployeeAsync(directoryResult.EmployeeId);
                }
                catch (Exception rollbackEx)
                {
                    _logger.LogWarning(
                        rollbackEx,
                        "Rollback create Directory-first échoué pour {Email}",
                        dto.Email);
                }
            }

            throw;
        }
    }

    public async Task<bool> RollbackFailedCreationAsync(int id, CancellationToken ct = default)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return false;
        if (DateTime.UtcNow - user.CreatedAt > TimeSpan.FromMinutes(30))
            throw new InvalidOperationException(
                "Ce compte n'est pas une création en cours : il ne peut pas être supprimé, seulement désactivé.");

        _logger.LogWarning("Annulation de la création incomplète de {Email} (id {Id}).", user.Email, user.Id);
        await RollbackImportCreatedUserCoreAsync(user, ct);
        return true;
    }

    private async Task RollbackCreatedUserAsync(User user)
    {
        var managedLinks = _context.UserSubServices.Where(us => us.UserId == user.Id);
        _context.UserSubServices.RemoveRange(managedLinks);
        var managedServiceLinks = _context.UserManagedServices.Where(us => us.UserId == user.Id);
        _context.UserManagedServices.RemoveRange(managedServiceLinks);
        _context.Users.Remove(user);
        await _context.SaveChangesAsync();

        if (user.AuthUserId.HasValue)
        {
            try
            {
                await _httpClient.DeleteAsync($"api/auth/users/from-planning/{user.AuthUserId.Value}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Rollback Auth échoué pour {Email}", user.Email);
            }
        }
    }

    /// <summary>
    /// Place l'employé dans le groupe samedi minoritaire (ex. 2:3 → 3:3).
    /// No-op s'il a déjà un SaturdayGroup.
    /// </summary>
    private async Task EnsureBalancedSaturdayGroupAsync(int userId, int subServiceId)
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

        var groupNumber = group1Count <= group2Count ? 1 : 2;
        _context.SaturdayGroups.Add(new SaturdayGroup
        {
            UserId = userId,
            GroupNumber = groupNumber,
            IsNewEmployee = false,
            ManagerOverride = false,
            AssignedAt = DateTime.UtcNow,
            AssignedBy = 0
        });
        await _context.SaveChangesAsync();
    }

    public async Task<SetNewEmployeeStatusResultDto?> SetNewEmployeeStatusAsync(
        int id,
        SetNewEmployeeDto dto,
        CancellationToken ct = default)
    {
        var user = await _context.Users.FindAsync([id], ct);
        if (user is null)
            return null;

        user.IsNewEmployee = dto.IsNewEmployee;
        await _context.SaveChangesAsync(ct);

        return new SetNewEmployeeStatusResultDto(
            user.Id,
            $"{user.FirstName} {user.LastName}",
            user.IsNewEmployee,
            user.HireDate);
    }
}
