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

// Lot 4 (v165) : partie « ImportEmployes » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    public async Task<UserDto> CreateUserFromImportAsync(CreateUserFromImportDto dto)
    {
        // Import : unicité locale uniquement (évite GET check-email Directory × N).
        var email = dto.Email.Trim();
        var existsLocal = await _context.Users.AnyAsync(u => u.Email.ToLower() == email.ToLower());
        if (existsLocal)
            throw new InvalidOperationException($"L'adresse email « {email} » est déjà utilisée.");

        if (!IsDirectoryWriteMaster())
            throw new InvalidOperationException(
                "L'import guidé requiert Directory__WriteMaster=true pour garantir la synchronisation plateforme.");

        return await CreateUserDirectoryFirstAsync(dto, ResolveOrGeneratePassword(dto.Password), requireAuthSuccess: true);
    }

    public async Task<IReadOnlyList<ImportChunkCreateResultDto>> CreateUsersFromImportChunkAsync(
        IReadOnlyList<ImportChunkCreateItemDto> items,
        CancellationToken ct = default)
    {
        if (items.Count == 0)
            return Array.Empty<ImportChunkCreateResultDto>();

        if (!IsDirectoryWriteMaster())
            throw new InvalidOperationException(
                "L'import guidé requiert Directory__WriteMaster=true pour garantir la synchronisation plateforme.");

        var results = new List<ImportChunkCreateResultDto>(items.Count);
        var usersToInsert = new List<(User User, CreateUserFromImportDto Dto, string Password)>();

        // Dedup email dans le chunk uniquement. Les Users déjà projetés par
        // DirectoryEmployeeProjectionConsumer sont adoptés dans PersistImportUsersHandlingConflictsAsync
        // (ne plus échouer en « email déjà utilisée » — fausse erreur de course async).
        var seenInChunk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Hash BCrypt en parallèle (CPU-bound) avant les écritures DB.
        var passwordByIndex = new string[items.Count];
        var hashByIndex = new string[items.Count];
        var passwordErrors = new string?[items.Count];
        Parallel.For(0, items.Count, i =>
        {
            if (!PasswordGenerator.TryResolveOrGenerate(items[i].Dto.Password, out var password, out var error))
            {
                passwordErrors[i] = error;
                return;
            }

            passwordByIndex[i] = password;
            hashByIndex[i] = BCrypt.Net.BCrypt.HashPassword(password);
        });

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var email = item.Dto.Email.Trim().ToLowerInvariant();
            if (passwordErrors[i] is { } pwdError)
            {
                results.Add(new ImportChunkCreateResultDto
                {
                    Email = email,
                    Success = false,
                    ErrorMessage = pwdError,
                });
                continue;
            }

            if (item.DirectoryEmployeeId == Guid.Empty)
            {
                results.Add(new ImportChunkCreateResultDto
                {
                    Email = email,
                    Success = false,
                    ErrorMessage = "Identifiant Directory manquant.",
                });
                continue;
            }

            if (!seenInChunk.Add(email))
            {
                results.Add(new ImportChunkCreateResultDto
                {
                    Email = email,
                    Success = false,
                    ErrorMessage = "Email en double dans le même chunk d'import.",
                });
                continue;
            }

            var password = passwordByIndex[i];
            var isActive = item.Dto.IsActiveOnImport ?? true;
            var user = new User
            {
                Guid = item.DirectoryEmployeeId,
                RoleId = item.Dto.RoleId,
                SubServiceId = item.Dto.SubServiceId,
                FirstName = item.Dto.FirstName,
                LastName = item.Dto.LastName,
                Email = item.Dto.Email.Trim(),
                HireDate = item.Dto.HireDate,
                Level = item.Dto.Level,
                PasswordHash = hashByIndex[i],
                IsActive = isActive,
                CreatedAt = DateTime.UtcNow,
            };
            usersToInsert.Add((user, item.Dto, password));
        }

        if (usersToInsert.Count == 0)
            return results;

        var insertedUsers = await PersistImportUsersHandlingConflictsAsync(usersToInsert, results, ct);
        if (insertedUsers.Count == 0)
            return results;

        var roleIds = insertedUsers.Select(u => u.User.RoleId).Distinct().ToList();
        var rolesById = await _context.Roles
            .Where(r => roleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, ct);
        foreach (var (user, _, _) in insertedUsers)
        {
            if (rolesById.TryGetValue(user.RoleId, out var role))
                _context.Entry(user).Reference(u => u.Role).CurrentValue = role;
        }

        var authItems = insertedUsers
            .Select(u => new AuthBatchSyncItem(u.User, u.Password))
            .ToList();
        var authResults = await SyncToAuthServiceBatchAsync(authItems, linkSubjectsInParallel: true, ct);

        var saturdayAssignments = new List<(int UserId, int SubServiceId)>();

        foreach (var (user, dto, password) in insertedUsers)
        {
            var auth = authResults.FirstOrDefault(r =>
                string.Equals(r.Email, user.Email, StringComparison.OrdinalIgnoreCase));

            if (auth is not { Success: true, AuthUserId: not null })
            {
                if (user.AuthUserId is null && user.CreatedAt >= DateTime.UtcNow.AddMinutes(-10))
                    await RollbackImportUserAsync(user);

                results.Add(new ImportChunkCreateResultDto
                {
                    Email = user.Email.ToLowerInvariant(),
                    Success = false,
                    ErrorMessage = auth?.Message
                        ?? "La synchronisation Auth a échoué. L'employé n'a pas été conservé.",
                });
                continue;
            }

            try
            {
                DetachPendingAddedUsers();

                if (dto.CustomFields is { Count: > 0 })
                    await _fieldService.UpsertCustomFieldsAsync(user.Id, dto.CustomFields, isCreate: true);

                if (NeedsLocalHrUpsertOnImport(dto))
                {
                    await UpsertLocalHrProfileAsync(
                        user.Id, dto.ChefDeProjetId, dto.SuperviseurId, dto.ReferentTechniqueId,
                        dto.HrProfile, dto.NiveauExpertiseMetier);
                }

                var needsHrDirectorySync = dto.ChefDeProjetId.HasValue
                    || dto.SuperviseurId.HasValue
                    || dto.ReferentTechniqueId.HasValue
                    || dto.NiveauExpertiseMetier is not null
                    || dto.HrProfile is { EnFormation: true };
                if (needsHrDirectorySync)
                    await _directoryEmployeeWrite.TryUpdateEmployeeAsync(user, ct);

                await PublishEmployeCreatedForUserAsync(user, dto.SubServiceId, skipRemoteSupervisorLookup: true);

                if (user.SubServiceId is int subId)
                    saturdayAssignments.Add((user.Id, subId));

                results.Add(new ImportChunkCreateResultDto
                {
                    Email = user.Email.ToLowerInvariant(),
                    Success = true,
                    PlanningUserId = user.Id,
                    EmployeeGuid = user.Guid,
                    AuthUserId = user.AuthUserId,
                    TemporaryPassword = password,
                });
            }
            catch (Exception ex)
            {
                DetachPendingHrProfile(user.Id);
                results.Add(new ImportChunkCreateResultDto
                {
                    Email = user.Email.ToLowerInvariant(),
                    Success = false,
                    ErrorMessage = FormatPersistenceError(ex),
                });
            }
        }

        if (saturdayAssignments.Count > 0)
        {
            DetachPendingAddedUsers();
            await EnsureBalancedSaturdayGroupsBatchAsync(saturdayAssignments, ct);
        }

        try
        {
            DetachPendingAddedUsers();
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            _logger.LogWarning(ex, "Conflit unique en fin de chunk import — résultats partiels conservés.");
        }

        return results;
    }

    /// <summary>
    /// Insert Planning en batch (1 SaveChanges). Repli un-par-un seulement si course
    /// avec DirectoryEmployeeProjectionConsumer (IX_Users_Email / Guid).
    /// </summary>
    private async Task<List<(User User, CreateUserFromImportDto Dto, string Password)>> PersistImportUsersHandlingConflictsAsync(
        List<(User User, CreateUserFromImportDto Dto, string Password)> usersToInsert,
        List<ImportChunkCreateResultDto> results,
        CancellationToken ct)
    {
        var guids = usersToInsert.Select(u => u.User.Guid).ToList();
        var emails = usersToInsert
            .Select(u => u.User.Email.Trim().ToLowerInvariant())
            .ToList();

        var existingRows = await _context.Users
            .Where(u => guids.Contains(u.Guid) || emails.Contains(u.Email.ToLower()))
            .ToListAsync(ct);

        var byGuid = existingRows.ToDictionary(u => u.Guid);
        var byEmail = existingRows
            .GroupBy(u => u.Email.Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var inserted = new List<(User User, CreateUserFromImportDto Dto, string Password)>();
        var toAdd = new List<(User User, CreateUserFromImportDto Dto, string Password)>();
        var adoptedDirty = false;

        foreach (var (user, dto, password) in usersToInsert)
        {
            var emailKey = user.Email.Trim().ToLowerInvariant();

            if (byGuid.TryGetValue(user.Guid, out var existingByGuid))
            {
                ApplyImportCreateOntoExisting(existingByGuid, user);
                adoptedDirty = true;
                inserted.Add((existingByGuid, dto, password));
                continue;
            }

            if (byEmail.TryGetValue(emailKey, out var existingByEmail))
            {
                // Course avec DirectoryEmployeeProjectionConsumer : même email déjà projeté.
                // On adopte et on aligne le Guid Directory (source de vérité WriteMaster).
                if (existingByEmail.Guid != user.Guid && byGuid.ContainsKey(user.Guid))
                {
                    results.Add(new ImportChunkCreateResultDto
                    {
                        Email = emailKey,
                        Success = false,
                        ErrorMessage =
                            $"L'adresse email « {emailKey} » est déjà utilisée (conflit IX_Users_Email).",
                    });
                    continue;
                }

                existingByEmail.Guid = user.Guid;
                ApplyImportCreateOntoExisting(existingByEmail, user);
                byGuid[user.Guid] = existingByEmail;
                adoptedDirty = true;
                inserted.Add((existingByEmail, dto, password));
                _logger.LogInformation(
                    "User {Email} adopté après projection Directory (Guid aligné).",
                    emailKey);
                continue;
            }

            toAdd.Add((user, dto, password));
        }

        if (adoptedDirty)
        {
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                _logger.LogWarning(ex, "Conflit unique en adoptant {Count} user(s) d'import — repli un-par-un.", inserted.Count);
                foreach (var entry in _context.ChangeTracker.Entries<User>().ToList())
                {
                    if (entry.State is EntityState.Added or EntityState.Modified)
                        entry.State = EntityState.Detached;
                }

                var adopted = inserted.ToList();
                inserted.Clear();
                inserted.AddRange(await PersistImportUsersOneByOneAsync(adopted, results, ct));
            }
        }

        if (toAdd.Count == 0)
            return inserted;

        foreach (var (user, _, _) in toAdd)
            _context.Users.Add(user);

        try
        {
            await _context.SaveChangesAsync(ct);
            inserted.AddRange(toAdd);
            return inserted;
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            _logger.LogWarning(
                ex,
                "Conflit unique sur insert batch import ({Count}) — repli un-par-un.",
                toAdd.Count);

            foreach (var entry in _context.ChangeTracker.Entries<User>().ToList())
            {
                if (entry.State is EntityState.Added or EntityState.Modified)
                    entry.State = EntityState.Detached;
            }

            // Les adopés déjà sauvegardés restent dans inserted ; on rejoue seulement toAdd.
            var oneByOne = await PersistImportUsersOneByOneAsync(toAdd, results, ct);
            inserted.AddRange(oneByOne);
            return inserted;
        }
    }

    private async Task<List<(User User, CreateUserFromImportDto Dto, string Password)>> PersistImportUsersOneByOneAsync(
        List<(User User, CreateUserFromImportDto Dto, string Password)> usersToInsert,
        List<ImportChunkCreateResultDto> results,
        CancellationToken ct)
    {
        var inserted = new List<(User User, CreateUserFromImportDto Dto, string Password)>();

        foreach (var (user, dto, password) in usersToInsert)
        {
            var emailKey = user.Email.Trim().ToLowerInvariant();

            var existing = await _context.Users
                .FirstOrDefaultAsync(
                    u => u.Guid == user.Guid || u.Email.ToLower() == emailKey,
                    ct);

            if (existing is not null)
            {
                // Guid égal OU même email (projection async) → adopter.
                var guidTakenByOther = existing.Guid != user.Guid
                    && await _context.Users.AnyAsync(
                        u => u.Guid == user.Guid && u.Id != existing.Id, ct);
                if (guidTakenByOther)
                {
                    results.Add(new ImportChunkCreateResultDto
                    {
                        Email = emailKey,
                        Success = false,
                        ErrorMessage =
                            $"L'adresse email « {emailKey} » est déjà utilisée (conflit IX_Users_Email).",
                    });
                    continue;
                }

                existing.Guid = user.Guid;
                ApplyImportCreateOntoExisting(existing, user);
                await _context.SaveChangesAsync(ct);
                inserted.Add((existing, dto, password));
                continue;
            }

            _context.Users.Add(user);
            try
            {
                await _context.SaveChangesAsync(ct);
                inserted.Add((user, dto, password));
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                _context.Entry(user).State = EntityState.Detached;

                existing = await _context.Users
                    .FirstOrDefaultAsync(
                        u => u.Guid == user.Guid || u.Email.ToLower() == emailKey,
                        ct);

                if (existing is not null)
                {
                    var guidTakenByOther = existing.Guid != user.Guid
                        && await _context.Users.AnyAsync(
                            u => u.Guid == user.Guid && u.Id != existing.Id, ct);
                    if (guidTakenByOther)
                    {
                        results.Add(new ImportChunkCreateResultDto
                        {
                            Email = emailKey,
                            Success = false,
                            ErrorMessage =
                                $"L'adresse email « {emailKey} » est déjà utilisée (conflit IX_Users_Email).",
                        });
                    }
                    else
                    {
                        existing.Guid = user.Guid;
                        ApplyImportCreateOntoExisting(existing, user);
                        await _context.SaveChangesAsync(ct);
                        inserted.Add((existing, dto, password));
                        _logger.LogInformation(
                            "User {Email} adopté après conflit IX_Users_Email (projection Directory).",
                            emailKey);
                    }
                }
                else
                {
                    results.Add(new ImportChunkCreateResultDto
                    {
                        Email = emailKey,
                        Success = false,
                        ErrorMessage =
                            $"L'adresse email « {emailKey} » est déjà utilisée (conflit IX_Users_Email).",
                    });
                }
            }
        }

        return inserted;
    }

    private static void ApplyImportCreateOntoExisting(User existing, User imported)
    {
        existing.FirstName = imported.FirstName;
        existing.LastName = imported.LastName;
        existing.RoleId = imported.RoleId;
        existing.SubServiceId = imported.SubServiceId;
        existing.HireDate = imported.HireDate;
        existing.Level = imported.Level;
        existing.IsActive = imported.IsActive;
        // Toujours aligner le hash sur le MDP d'import (sinon Excel ≠ Auth après projection Directory).
        if (!string.IsNullOrWhiteSpace(imported.PasswordHash))
            existing.PasswordHash = imported.PasswordHash;
    }

    private async Task EnsureBalancedSaturdayGroupsBatchAsync(
        IReadOnlyList<(int UserId, int SubServiceId)> assignments,
        CancellationToken ct)
    {
        if (assignments.Count == 0)
            return;

        var userIds = assignments.Select(a => a.UserId).ToList();
        var already = (await _context.SaturdayGroups.AsNoTracking()
                .Where(sg => userIds.Contains(sg.UserId))
                .Select(sg => sg.UserId)
                .ToListAsync(ct))
            .ToHashSet();

        var pending = assignments.Where(a => !already.Contains(a.UserId)).ToList();
        if (pending.Count == 0)
            return;

        foreach (var group in pending.GroupBy(a => a.SubServiceId))
        {
            var subServiceId = group.Key;
            var peerUserIds = await _context.Users.AsNoTracking()
                .Where(u => u.SubServiceId == subServiceId && u.IsActive)
                .Select(u => u.Id)
                .ToListAsync(ct);

            var counts = await _context.SaturdayGroups.AsNoTracking()
                .Where(sg => peerUserIds.Contains(sg.UserId))
                .GroupBy(sg => sg.GroupNumber)
                .Select(g => new { GroupNumber = g.Key, Count = g.Count() })
                .ToListAsync(ct);

            var group1Count = counts.FirstOrDefault(c => c.GroupNumber == 1)?.Count ?? 0;
            var group2Count = counts.FirstOrDefault(c => c.GroupNumber == 2)?.Count ?? 0;

            foreach (var (userId, _) in group)
            {
                var groupNumber = group1Count <= group2Count ? 1 : 2;
                if (groupNumber == 1) group1Count++;
                else group2Count++;

                _context.SaturdayGroups.Add(new SaturdayGroup
                {
                    UserId = userId,
                    GroupNumber = groupNumber,
                    IsNewEmployee = false,
                    ManagerOverride = false,
                    AssignedAt = DateTime.UtcNow,
                    AssignedBy = 0,
                });
            }
        }

        await _context.SaveChangesAsync(ct);
    }

    private static bool NeedsLocalHrUpsertOnImport(CreateUserFromImportDto dto)
    {
        if (dto.ChefDeProjetId.HasValue
            || dto.SuperviseurId.HasValue
            || dto.ReferentTechniqueId.HasValue
            || dto.NiveauExpertiseMetier is not null)
            return true;

        var p = dto.HrProfile;
        if (p is null) return false;

        return p.EnFormation
            || p.DateNaissance.HasValue
            || p.DateDebutFormation.HasValue
            || p.DateFinFormationPrevue.HasValue
            || p.DateEntree.HasValue
            || p.DateSortie.HasValue
            || !string.IsNullOrWhiteSpace(p.Cin)
            || !string.IsNullOrWhiteSpace(p.Telephone1)
            || !string.IsNullOrWhiteSpace(p.EmailPersonnel)
            || !string.IsNullOrWhiteSpace(p.Adresse)
            || !string.IsNullOrWhiteSpace(p.VilleNaissance)
            || !string.IsNullOrWhiteSpace(p.Nationalite)
            || !string.IsNullOrWhiteSpace(p.Rib)
            || !string.IsNullOrWhiteSpace(p.ImmatriculationInterne)
            || !string.IsNullOrWhiteSpace(p.ImmatriculationCnss);
    }

    private void DetachPendingHrProfile(int userId)
    {
        var tracked = _context.UserHrProfiles.Local.FirstOrDefault(p => p.UserId == userId);
        if (tracked is not null)
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private async Task<UserDto> CreateUserDirectoryFirstFromImportAsync(
        CreateUserFromImportDto dto,
        bool requireAuthSuccess)
    {
        var isActive = dto.IsActiveOnImport ?? true;
        var userDto = await CreateUserDirectoryFirstCoreAsync(dto, ResolveOrGeneratePassword(dto.Password), requireAuthSuccess, isActive);

        if (!isActive && userDto.Id > 0)
        {
            var updateDto = new UpdateUserDto
            {
                RoleId = dto.RoleId,
                SubServiceId = dto.SubServiceId,
                FirstName = dto.FirstName,
                LastName = dto.LastName,
                Email = dto.Email,
                HireDate = dto.HireDate,
                Level = dto.Level,
                IsActive = false,
            };
            return await UpdateUserAsync(userDto.Id, updateDto)
                ?? throw new InvalidOperationException("Mise à jour isActive après import échouée.");
        }

        return userDto;
    }

    public async Task RollbackImportCreatedUserAsync(int planningUserId, CancellationToken ct = default)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == planningUserId, ct);
        if (user is null)
            return;

        await RollbackImportCreatedUserCoreAsync(user, ct);
    }

    public async Task RollbackImportUpdatedUserAsync(
        int planningUserId,
        UpdateUserDto previousState,
        Dictionary<string, string?> previousCustomFields,
        CancellationToken ct = default)
    {
        await UpdateUserAsync(planningUserId, previousState);
        await _fieldService.UpsertCustomFieldsAsync(planningUserId, previousCustomFields, isCreate: false);
    }

    private async Task RollbackImportUserAsync(User user) =>
        await RollbackImportCreatedUserCoreAsync(user);

    private async Task RollbackImportCreatedUserCoreAsync(User user, CancellationToken ct = default)
    {
        var employeeGuid = user.Guid;
        var authUserId = user.AuthUserId;

        var managedLinks = _context.UserSubServices.Where(us => us.UserId == user.Id);
        _context.UserSubServices.RemoveRange(managedLinks);
        var managedServiceLinks = _context.UserManagedServices.Where(us => us.UserId == user.Id);
        _context.UserManagedServices.RemoveRange(managedServiceLinks);
        _context.Users.Remove(user);
        await _context.SaveChangesAsync(ct);

        await _directoryEmployeeWrite.TryDeleteEmployeeAsync(employeeGuid, ct);

        if (authUserId.HasValue)
        {
            try
            {
                await _httpClient.DeleteAsync($"api/auth/users/from-planning/{authUserId.Value}", ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Rollback Auth échoué pour {Email}", user.Email);
            }
        }
    }
}
