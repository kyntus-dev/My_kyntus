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

// Lot 4 (v165) : partie « CycleDeVie » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    public async Task<bool> ChangerRoleAsync(int userId, int roleId, CancellationToken ct = default)
    {
        var user = await _context.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return false;
        if (user.RoleId == roleId) return true;

        user.RoleId = roleId;
        var ancienService = user.SubServiceId;
        // v27 : un poste hors production quitte son service de production.
        var nomRole = await _context.Roles.AsNoTracking().Where(r => r.Id == roleId).Select(r => r.Name).FirstOrDefaultAsync(ct);
        if (ancienService is not null && PostesProduction.QuitteLeService(nomRole))
            user.SubServiceId = null;
        await _context.SaveChangesAsync(ct);
        await _context.Entry(user).Reference(u => u.Role).LoadAsync(ct);

        // Jamais de mot de passe ni de création de compte : seul le rôle de connexion change.
        if (user.AuthUserId.HasValue)
            await SyncToAuthServiceAsync(user);
        else
            await SyncRoleToAuthByEmailAsync(user);

        if (IsDirectoryWriteMaster())
            await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user, ct);
        else
        {
            await PublishEmployeUpdatedForUserAsync(user, user.SubServiceId);
            await _context.SaveChangesAsync(ct);
        }
        if (ancienService is int ancienSs && user.SubServiceId is null)
        {
            await JournaliserChangementServiceAsync(user, ancienSs, ct);
            var ancien = await _context.SubServices.AsNoTracking().Include(s => s.Service).ThenInclude(s => s.Floor)
                .FirstOrDefaultAsync(s => s.Id == ancienSs, ct);
            await ApresChangementDeServiceAsync(user, ancien, ct);
        }
        return true;
    }
    public async Task<UserDto?> UpdateUserAsync(int id, UpdateUserDto dto)
    {
        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return null;

        var callerRole = _httpContextAccessor.HttpContext?.User?.FindFirst(ClaimTypes.Role)?.Value
            ?? _httpContextAccessor.HttpContext?.User?.FindFirst("role")?.Value
            ?? string.Empty;
        if (dto.NiveauExpertiseMetier.HasValue && !IsHrOrAdminRole(callerRole))
            throw new UnauthorizedAccessException("Seuls RH et Admin peuvent modifier l'expertise métier.");

        // v64 : une date d'entrée, de sortie ou d'embauche modifiée ne peut pas tomber un dimanche
        // (une date déjà enregistrée, issue d'un ancien import, reste acceptée telle quelle).
        RefuserDimanche(DateOnly.FromDateTime(dto.HireDate.Date), DateOnly.FromDateTime(user.HireDate.Date), "La date d'embauche");
        if (dto.HrProfile is not null)
        {
            var profilActuel = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == id);
            RefuserDimanche(dto.HrProfile.DateEntree, profilActuel?.DateEntree, "La date d'entrée");
            RefuserDimanche(dto.HrProfile.DateSortie, profilActuel?.DateSortie, "La date de sortie");
        }

        var ancienSubServiceId = user.SubServiceId;
        var ancienRoleId = user.RoleId;
        user.RoleId = dto.RoleId;
        user.SubServiceId = dto.SubServiceId;
        // v27 : un poste hors production (équipe formation, RH…) quitte le service de production,
        // sauf si un autre service est choisi en même temps.
        if (dto.RoleId != ancienRoleId && user.SubServiceId is not null && dto.SubServiceId == ancienSubServiceId)
        {
            var nouveauRoleNom = await _context.Roles.AsNoTracking()
                .Where(r => r.Id == dto.RoleId).Select(r => r.Name).FirstOrDefaultAsync();
            if (PostesProduction.QuitteLeService(nouveauRoleNom))
                user.SubServiceId = null;
        }
        user.FirstName = dto.FirstName;
        user.LastName = dto.LastName;
        // v47 : champ laissé vide = adresse inchangée (jamais effacée par mégarde).
        user.Email = PreparerMailInterneMiseAJour(dto.Email, user.Email);
        user.HireDate = dto.HireDate;
        var activeChanged = user.IsActive != dto.IsActive;
        user.IsActive = dto.IsActive;
        user.Level = dto.Level;

        var existing = _context.UserSubServices.Where(us => us.UserId == id);
        _context.UserSubServices.RemoveRange(existing);

        var existingServices = _context.UserManagedServices.Where(us => us.UserId == id);
        _context.UserManagedServices.RemoveRange(existingServices);

        await _context.SaveChangesAsync();
        await _context.Entry(user).Reference(u => u.Role).LoadAsync();

        // La fiche fait foi : chaque enregistrement réaligne le rôle de connexion, même sans
        // changement (un compte resté désynchronisé se corrige en ré-enregistrant sa fiche).
        if (user.AuthUserId.HasValue)
            await SyncToAuthServiceAsync(user);
        else
            await SyncRoleToAuthByEmailAsync(user);
        if (activeChanged)
            await SyncAuthActiveAsync(user);

        if (!IsDirectoryWriteMaster())
        {
            await PublishEmployeUpdatedForUserAsync(user, user.SubServiceId);
            await _context.SaveChangesAsync();
            await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);
        }

        await _fieldService.UpsertCustomFieldsAsync(id, dto.CustomFields, isCreate: false);
        await UpsertLocalHrProfileAsync(id, dto.ChefDeProjetId, dto.SuperviseurId, dto.ReferentTechniqueId, dto.HrProfile, dto.NiveauExpertiseMetier, dto.ResponsablesSupplementaires);
        if (IsDirectoryWriteMaster())
            await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user);

        if (user.SubServiceId is int subId)
            await EnsureBalancedSaturdayGroupAsync(user.Id, subId);
        if (ancienSubServiceId != user.SubServiceId)
        {
            await JournaliserChangementServiceAsync(user, ancienSubServiceId);
            // v26 : comme une réaffectation — plannings à venir de l'ancien service, annuaire.
            var ancienService = ancienSubServiceId is int ancienSs
                ? await _context.SubServices.AsNoTracking().Include(s => s.Service).ThenInclude(s => s.Floor)
                    .FirstOrDefaultAsync(s => s.Id == ancienSs)
                : null;
            await ApresChangementDeServiceAsync(user, ancienService, CancellationToken.None);
        }

        // Évite LoadOrgNameContext (GET Directory complet) sur le chemin import / update fréquent.
        var hrProfile = await _context.UserHrProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == id);
        var custom = await _fieldService.LoadCustomFieldsForUsersAsync([id]);
        return ToDto(user, custom.GetValueOrDefault(id), EmptyOrgNameContext, hrProfile);
    }

    public async Task<bool> SetUserActiveAsync(
        int id,
        bool isActive,
        DateOnly? dateSortie = null,
        CancellationToken ct = default)
    {
        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null) return false;

        user.IsActive = isActive;
        var profile = await _context.UserHrProfiles.FirstOrDefaultAsync(p => p.UserId == id, ct);
        if (!isActive)
        {
            if (profile is null)
            {
                profile = new UserHrProfile { UserId = id };
                _context.UserHrProfiles.Add(profile);
            }
            profile.ChangerEnFormation(false, DateOnly.FromDateTime(DateTime.UtcNow));
            // v64 : sortie par défaut aujourd'hui, ramenée au samedi si l'on est dimanche.
            var sortieParDefaut = DateOnly.FromDateTime(DateTime.UtcNow);
            if (sortieParDefaut.DayOfWeek == DayOfWeek.Sunday) sortieParDefaut = sortieParDefaut.AddDays(-1);
            profile.DateSortie = dateSortie ?? profile.DateSortie ?? sortieParDefaut;
        }
        else if (profile is not null)
        {
            // Réintégration : la date de sortie précédente ne s'applique plus.
            profile.DateSortie = null;
        }

        await _context.SaveChangesAsync(ct);

        // v61 — Agent sorti : retiré des plannings à venir après sa date de sortie (journées non
        // déclarées seulement). Les journées passées et déclarées restent : historique conservé.
        if (!isActive && profile?.DateSortie is DateOnly sortieAgent)
        {
            try
            {
                var lendemain = sortieAgent.AddDays(1);
                var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
                var depuis = lendemain > aujourdhui ? lendemain : aujourdhui.AddDays(1);
                var futures = await _context.ShiftAssignments
                    .Where(a => a.UserId == id && a.AssignedDate >= depuis && !a.Declarations.Any())
                    .ToListAsync(ct);
                if (futures.Count > 0)
                {
                    _context.ShiftAssignments.RemoveRange(futures);
                    await _context.SaveChangesAsync(ct);
                    _logger.LogInformation(
                        "Sortie : {Nombre} journée(s) à venir retirée(s) des plannings pour l'agent {UserId}.",
                        futures.Count, id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Plannings à venir non nettoyés après la sortie de l'agent {UserId}.", id);
            }
        }

        // Connexion bloquée (ou rétablie) côté Auth ; le compte n'est jamais supprimé.
        await SyncAuthActiveAsync(user, ct);

        if (IsDirectoryWriteMaster())
        {
            await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user, ct);
        }
        else
        {
            await PublishEmployeUpdatedForUserAsync(user, user.SubServiceId);
            await _context.SaveChangesAsync(ct);
            await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);
        }

        _logger.LogInformation(
            "Collaborateur {UserId} ({Email}) {Etat}.",
            user.Id,
            user.Email,
            isActive ? "réactivé" : $"désactivé (sortie le {profile?.DateSortie:dd/MM/yyyy})");
        return true;
    }

    public async Task<bool> ExitAfterInitialTrainingRejectionAsync(
        Guid employeeGuid,
        string reason,
        CancellationToken ct = default)
    {
        if (employeeGuid == Guid.Empty) return false;

        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Guid == employeeGuid, ct);
        if (user is null) return false;

        user.IsActive = false;

        var profile = await _context.UserHrProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id, ct);
        if (profile is null)
        {
            profile = new UserHrProfile { UserId = user.Id };
            _context.UserHrProfiles.Add(profile);
        }

        profile.ChangerEnFormation(false, DateOnly.FromDateTime(DateTime.UtcNow));
        profile.DateSortie ??= DateOnly.FromDateTime(DateTime.UtcNow);

        await _context.SaveChangesAsync(ct);

        if (IsDirectoryWriteMaster())
            await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user, ct);
        else
            await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);

        // Compte bloqué, jamais supprimé : l'historique reste consultable.
        await SyncAuthActiveAsync(user, ct);

        _logger.LogInformation(
            "Sortie employé {Guid} ({Email}) après rejet formation initiale. Motif: {Reason}",
            employeeGuid,
            user.Email,
            reason);
        return true;
    }

    public async Task<bool> CompleteInitialTrainingAsync(
        Guid employeeGuid,
        int niveauExpertiseMetier,
        DateOnly productionStartDate,
        CancellationToken ct = default)
    {
        if (employeeGuid == Guid.Empty) return false;

        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Guid == employeeGuid, ct);
        if (user is null) return false;

        var profile = await _context.UserHrProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id, ct);
        if (profile is null)
        {
            profile = new UserHrProfile { UserId = user.Id };
            _context.UserHrProfiles.Add(profile);
        }

        var debutProduction = productionStartDate == default
            ? DateOnly.FromDateTime(DateTime.UtcNow)
            : productionStartDate;
        profile.ChangerEnFormation(false, debutProduction);
        profile.FormationTermineeLe = debutProduction;
        profile.DateFinFormationPrevue = debutProduction;

        var expertise = niveauExpertiseMetier is >= 1 and <= 3
            ? niveauExpertiseMetier
            : 1;
        profile.NiveauExpertiseMetier = expertise;

        await _context.SaveChangesAsync(ct);

        if (IsDirectoryWriteMaster())
            await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user, ct);
        else
            await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);

        _logger.LogInformation(
            "Passage production employé {Guid} ({Email}) — EnFormation=false, expertise={Expertise}.",
            employeeGuid,
            user.Email,
            expertise);
        return true;
    }

    public async Task<UserDto?> UpdateContractualLevelAsync(
        int targetUserId,
        int level,
        Guid actorSubjectId,
        string actorRole,
        CancellationToken ct = default)
    {
        if (level is < 1 or > 3)
            throw new InvalidOperationException("Niveau contractuel invalide.");

        var target = await _context.Users
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
            .FirstOrDefaultAsync(u => u.Id == targetUserId, ct);
        if (target is null) return null;

        var role = actorRole.Trim();
        if (!ContractualLevelAccess.IsPrivileged(role))
        {
            if (!ContractualLevelAccess.IsAllowedOperationalRole(role))
                throw new UnauthorizedAccessException(ContractualLevelAccess.RoleDeniedMessage);

            var actor = await ResolveContractualLevelActorAsync(actorSubjectId, ct);
            if (actor is null)
                throw new UnauthorizedAccessException(ContractualLevelAccess.ActorNotFoundMessage);

            var rebacAllowed = false;
            var rebacUnavailable = false;
            try
            {
                rebacAllowed = await _rebac.CanActOnAsync(actor.Guid, target.Guid, ct);
            }
            catch (Exception ex)
            {
                rebacUnavailable = true;
                _logger.LogWarning(ex, "Directory CanActOn indisponible pour le niveau contractuel.");
            }

            var localOk = KyntusRoleNames.IsSuperviseur(role)
                ? await IsUserInSupervisorCelluleAsync(actor, target, ct)
                : await IsUserInReferentServiceResponsibilityAsync(actor, target, ct);

            if (!ContractualLevelAccess.AllowUpdate(rebacAllowed, rebacUnavailable, localOk))
                throw new UnauthorizedAccessException(ContractualLevelAccess.DeniedMessage);
        }

        target.Level = level;
        await _context.SaveChangesAsync(ct);
        return await GetUserByIdAsync(targetUserId);
    }

    private async Task<User?> ResolveContractualLevelActorAsync(Guid actorSubjectId, CancellationToken ct)
    {
        var principal = _httpContextAccessor.HttpContext?.User;
        var jwtEmail = principal.GetEmail();
        var jwtAuthUserId = principal.GetAuthUserId();

        var query = _context.Users.AsNoTracking()
            .Include(u => u.SubService)
                .ThenInclude(ss => ss!.Service)
            .Include(u => u.ManagedSubServices)
                .ThenInclude(us => us.SubService)
                    .ThenInclude(s => s.Service);

        if (jwtAuthUserId is > 0)
        {
            var byAuth = await query.FirstOrDefaultAsync(u => u.AuthUserId == jwtAuthUserId, ct);
            if (byAuth is not null)
                return byAuth;
        }

        if (!string.IsNullOrWhiteSpace(jwtEmail))
        {
            var needle = jwtEmail.Trim().ToLowerInvariant();
            var byEmail = await query.FirstOrDefaultAsync(u => u.Email.ToLower() == needle, ct);
            if (byEmail is not null)
                return byEmail;
        }

        if (actorSubjectId != Guid.Empty)
            return await query.FirstOrDefaultAsync(u => u.Guid == actorSubjectId, ct);

        return null;
    }

    private static bool IsHrOrAdminRole(string role) =>
        string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);
}
