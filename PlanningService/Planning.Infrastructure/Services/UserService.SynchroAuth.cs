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

// Lot 4 (v165) : partie « SynchroAuth » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    private sealed record AuthBatchSyncItem(User User, string? DefaultPassword);
    private sealed record AuthBatchSyncResult(string Email, bool Success, int? AuthUserId, string? Message);

    public async Task SyncUserRoleToAuthAsync(int userId, CancellationToken ct = default)
    {
        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            _logger.LogWarning("SyncUserRoleToAuth: utilisateur Planning {UserId} introuvable", userId);
            return;
        }

        await SyncToAuthServiceAsync(user);
    }

    public async Task SyncMissingAuthUsersAsync()
    {
        var users = await _context.Users
            .Where(u => u.AuthUserId == null && u.IsActive)
            .ToListAsync();

        _logger.LogInformation("{Count} users sans AuthUserId à synchroniser", users.Count);

        foreach (var user in users)
            await SyncToAuthServiceAsync(user);
    }

    /// <summary>
    /// Compte Planning sans lien Auth (AuthUserId vide) dont le rôle change : le compte Auth est
    /// retrouvé par e-mail et son rôle aligné, <b>sans mot de passe</b> (Auth ne le modifie pas et
    /// ne crée aucun compte dans ce cas). Le lien AuthUserId est enregistré au passage.
    /// </summary>
    private async Task<bool> SyncRoleToAuthByEmailAsync(User user, bool journaliserEchec = true)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return false;
        try
        {
            var response = await _httpClient.PostAsJsonAsync(
                "api/auth/register-from-planning",
                new { Email = user.Email, DefaultPassword = (string?)null, RoleName = user.Role?.Name, EmployeeId = user.Guid });
            if (!response.IsSuccessStatusCode)
            {
                if (journaliserEchec)
                    _logger.LogWarning("Auth : rôle {Role} non appliqué à {Email} ({Status}) : {Body}",
                        user.Role?.Name, user.Email, (int)response.StatusCode, await response.Content.ReadAsStringAsync());
                return false;
            }
            var result = await response.Content.ReadFromJsonAsync<AuthRegisterResult>();
            if (result is not { Id: > 0 }) return false;
            user.AuthUserId = result.Id;
            await _context.SaveChangesAsync();
            if (result.SubjectId != Guid.Empty)
                await _directoryEmployeeWrite.TryLinkAuthSubjectAsync(user.Guid, result.SubjectId);
            _logger.LogInformation("Auth : rôle {Role} appliqué à {Email} (AuthUserId={Id}).", user.Role?.Name, user.Email, result.Id);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auth : synchronisation du rôle impossible pour {Email}.", user.Email);
            return false;
        }
    }

    private async Task SyncToAuthServiceAsync(User user, string? defaultPassword = null)
    {
        // Compte non lié et aucun mot de passe imposé : si un compte Auth existe déjà pour cet
        // e-mail, seul son rôle est aligné (aucun mot de passe envoyé, donc jamais réinitialisé).
        // Le provisionnement avec mot de passe généré ne sert que si le compte n'existe pas.
        if (!user.AuthUserId.HasValue && string.IsNullOrWhiteSpace(defaultPassword)
            && await SyncRoleToAuthByEmailAsync(user, journaliserEchec: false))
            return;

        var maxRetries = 3;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                // Une synchronisation de rôle/affectation ne doit jamais changer
                // le mot de passe d'un compte Auth existant. Générer un mot de
                // passe uniquement lors du provisionnement initial.
                var password = !user.AuthUserId.HasValue || !string.IsNullOrWhiteSpace(defaultPassword)
                    ? ResolveOrGeneratePassword(defaultPassword)
                    : null;
                var response = await _httpClient.PostAsJsonAsync(
                    "api/auth/register-from-planning",
                    new
                    {
                        Email = user.Email,
                        DefaultPassword = password,
                        RoleName = user.Role?.Name,
                        EmployeeId = user.Guid,
                        // v38 : mot de passe généré (aucun choisi) : il ne sert qu'à créer un compte
                        // absent, jamais à remplacer le mot de passe d'un compte existant.
                        ImposerMotDePasse = !string.IsNullOrWhiteSpace(defaultPassword),
                    });

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content
                        .ReadFromJsonAsync<AuthRegisterResult>();
                    if (result != null)
                    {
                        user.AuthUserId = result.Id;
                        await _context.SaveChangesAsync();
                        if (result.SubjectId != Guid.Empty)
                            await _directoryEmployeeWrite.TryLinkAuthSubjectAsync(user.Guid, result.SubjectId);
                        _logger.LogInformation("AuthUserId={Id} lié à {Email}",
                            result.Id, user.Email);
                        return;
                    }
                }

                var body = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Tentative {Attempt} → {Status} : {Body}",
                    attempt, response.StatusCode, body);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Tentative {Attempt}/{Max} sync Auth", attempt, maxRetries);
            }

            if (attempt < maxRetries)
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2));
        }

        _logger.LogError("Sync Auth échouée après {Max} tentatives pour {Email}",
            maxRetries, user.Email);
    }

    private async Task<IReadOnlyList<AuthBatchSyncResult>> SyncToAuthServiceBatchAsync(
        IReadOnlyList<AuthBatchSyncItem> items,
        bool linkSubjectsInParallel = false,
        CancellationToken ct = default)
    {
        if (items.Count == 0)
            return Array.Empty<AuthBatchSyncResult>();

        var maxRetries = 3;

        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                var payload = new
                {
                    Items = items.Select(i => new
                    {
                        Email = i.User.Email,
                        DefaultPassword = ResolveOrGeneratePassword(i.DefaultPassword),
                        RoleName = i.User.Role?.Name,
                        EmployeeId = i.User.Guid,
                        ImposerMotDePasse = true,
                    }).ToList(),
                };

                var response = await _httpClient.PostAsJsonAsync(
                    "api/auth/register-from-planning-batch",
                    payload,
                    ct);

                if (response.IsSuccessStatusCode)
                {
                    var results = await response.Content
                        .ReadFromJsonAsync<List<AuthBatchSyncResult>>(cancellationToken: ct);

                    if (results is not null)
                    {
                        var toLink = new List<User>();
                        foreach (var item in items)
                        {
                            var match = results.FirstOrDefault(r =>
                                string.Equals(r.Email, item.User.Email, StringComparison.OrdinalIgnoreCase));
                            if (match is { Success: true, AuthUserId: not null })
                            {
                                item.User.AuthUserId = match.AuthUserId;
                                toLink.Add(item.User);
                            }
                        }

                        await _context.SaveChangesAsync(ct);

                        if (toLink.Count > 0)
                        {
                            if (linkSubjectsInParallel)
                            {
                                await Parallel.ForEachAsync(
                                    toLink,
                                    new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                                    async (user, token) =>
                                    {
                                        await _directoryEmployeeWrite.TryLinkAuthSubjectAsync(
                                            user.Guid, user.Guid, token);
                                    });
                            }
                            else
                            {
                                foreach (var user in toLink)
                                    await _directoryEmployeeWrite.TryLinkAuthSubjectAsync(user.Guid, user.Guid, ct);
                            }
                        }

                        foreach (var r in results.Where(r => r.Success && r.AuthUserId.HasValue))
                            _logger.LogInformation("AuthUserId={Id} lié à {Email}", r.AuthUserId, r.Email);

                        return results;
                    }
                }

                var body = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning("Tentative {Attempt} batch sync Auth → {Status} : {Body}",
                    attempt, response.StatusCode, body);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Tentative {Attempt}/{Max} batch sync Auth", attempt, maxRetries);
            }

            if (attempt < maxRetries)
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
        }

        _logger.LogError(
            "Batch sync Auth échouée après {Max} tentatives pour {Count} utilisateurs",
            maxRetries,
            items.Count);

        return items
            .Select(i => new AuthBatchSyncResult(i.User.Email, false, null, "Batch sync Auth échouée"))
            .ToList();
    }

    public async Task SyncAllEmployesToCongeAsync()
    {
        var users = await _context.Users
            .Include(u => u.Role)
            .Include(u => u.SubService)
            .Where(u => u.IsActive)
            .ToListAsync();

        foreach (var user in users)
            await PublishEmployeCreatedForUserAsync(user, user.SubServiceId);
    }

    /// <summary>Aligne l'état « compte actif » d'Auth sur Planning (connexion et renouvellement de session).</summary>
    private async Task SyncAuthActiveAsync(User user, CancellationToken ct = default)
    {
        if (!user.AuthUserId.HasValue)
            return;
        try
        {
            var response = await _httpClient.PutAsJsonAsync(
                $"api/auth/users/from-planning/{user.AuthUserId.Value}/active",
                new { isActive = user.IsActive },
                ct);
            if (!response.IsSuccessStatusCode && response.StatusCode != System.Net.HttpStatusCode.NotFound)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning(
                    "Auth : état actif={Active} non appliqué pour {Email} ({Status}) : {Body}",
                    user.IsActive,
                    user.Email,
                    response.StatusCode,
                    body);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auth indisponible : état actif={Active} non appliqué pour {Email}", user.IsActive, user.Email);
        }
    }

    public async Task<UserDto?> GetOrLinkUserForAuthAsync(int authUserId, string? email)
    {
        var user = authUserId > 0 ? await GetUserByAuthIdAsync(authUserId) : null;
        if (user is not null)
            return user;

        if (string.IsNullOrWhiteSpace(email))
            return null;

        var row = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == email.Trim().ToLowerInvariant());
        if (row is null)
            return null;

        if (authUserId > 0 && row.AuthUserId != authUserId)
        {
            row.AuthUserId = authUserId;
            await _context.SaveChangesAsync();
            _logger.LogInformation("AuthUserId={AuthId} lié à {Email} (planning id={PlanningId})",
                authUserId, row.Email, row.Id);
        }

        return (authUserId > 0 ? await GetUserByAuthIdAsync(authUserId) : null)
            ?? await GetUserByEmailAsync(email);
    }

    public async Task<UserDto?> GetOrEnsureUserForAuthAsync(
        int authUserId,
        string? email,
        string? authRole,
        Guid? subjectId,
        CancellationToken ct = default)
    {
        var linked = await GetOrLinkUserForAuthAsync(authUserId, email);
        if (linked is not null)
            return linked;

        if (subjectId is { } sid && sid != Guid.Empty)
        {
            var byGuidId = await _context.Users.AsNoTracking()
                .Where(u => u.Guid == sid)
                .Select(u => u.Id)
                .FirstOrDefaultAsync(ct);
            if (byGuidId > 0)
                return await GetUserByIdAsync(byGuidId);
        }

        if (authUserId <= 0 || string.IsNullOrWhiteSpace(email))
            return null;

        return await CreateStubUserFromAuthAsync(authUserId, email.Trim(), authRole, subjectId, ct);
    }

    private async Task<UserDto?> CreateStubUserFromAuthAsync(
        int authUserId,
        string email,
        string? authRole,
        Guid? subjectId,
        CancellationToken ct)
    {
        var needle = email.ToLowerInvariant();
        var existingByEmail = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == needle, ct);
        if (existingByEmail is not null)
        {
            if (existingByEmail.AuthUserId != authUserId)
            {
                existingByEmail.AuthUserId = authUserId;
                await _context.SaveChangesAsync(ct);
            }
            return await GetUserByAuthIdAsync(authUserId) ?? await GetUserByEmailAsync(email);
        }

        var roleName = NormalizeAuthRoleToPlanningRole(authRole);
        var role = await _context.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Name.ToLower() == roleName.ToLower(), ct)
            ?? await _context.Roles.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Name.ToLower() == KyntusRoleNames.Pilote.ToLower(), ct);
        if (role is null)
        {
            _logger.LogError("Impossible de provisionner {Email} : aucun rôle Planning « {Role} ».", email, roleName);
            return null;
        }

        var (firstName, lastName) = SplitNameFromEmail(email);
        var guid = subjectId is { } g && g != Guid.Empty ? g : Guid.NewGuid();
        var user = new User
        {
            Guid = guid,
            AuthUserId = authUserId,
            RoleId = role.Id,
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            HireDate = DateTime.UtcNow.Date,
            Level = 1,
        };

        _context.Users.Add(user);
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Conflit création stub Planning pour {Email} — relecture.", email);
            _context.ChangeTracker.Clear();
            return await GetOrLinkUserForAuthAsync(authUserId, email);
        }

        await _context.Entry(user).Reference(u => u.Role).LoadAsync(ct);
        try
        {
            await PublishEmployeCreatedForUserAsync(user, subServiceId: null, skipRemoteSupervisorLookup: true);
            await _context.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Stub Planning créé pour {Email} mais publish EmployeCreated a échoué.", email);
        }

        _ = await _directoryEmployeeEnsure.TryEnsureFromPlanningAsync(user);

        _logger.LogInformation(
            "Fiche Planning auto-provisionnée depuis Auth JWT : {Email} authId={AuthId} role={Role} planningId={Id}",
            email,
            authUserId,
            role.Name,
            user.Id);

        return await GetUserByIdAsync(user.Id);
    }

    private static string NormalizeAuthRoleToPlanningRole(string? authRole)
    {
        if (string.IsNullOrWhiteSpace(authRole))
            return KyntusRoleNames.Employee;
        var r = authRole.Trim().ToLowerInvariant().Replace('_', ' ');
        return r switch
        {
            "admin" => "Admin",
            "rh" => "RH",
            "manager" => "Manager",
            "coach" or "referent technique" => KyntusRoleNames.ReferentTechnique,
            "rp" or "chef de projet" => KyntusRoleNames.ChefDeProjet,
            "audit" => "Audit",
            "superviseur" => KyntusRoleNames.Superviseur,
            "pilote" => KyntusRoleNames.Pilote,
            "employee" or "user" => KyntusRoleNames.Pilote,
            "equipe formation" or "equipeformation" => "EquipeFormation",
            _ => authRole.Trim(),
        };
    }

    private static (string FirstName, string LastName) SplitNameFromEmail(string email)
    {
        var local = email.Split('@')[0];
        var parts = local.Split('.', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        static string Cap(string s) =>
            string.IsNullOrWhiteSpace(s) ? "User" : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
        if (parts.Length >= 2)
            return (Cap(parts[0]), Cap(parts[1]));
        return (Cap(local), "Auth");
    }
}
