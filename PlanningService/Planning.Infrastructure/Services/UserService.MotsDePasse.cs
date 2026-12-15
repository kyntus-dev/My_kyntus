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

// Lot 4 (v165) : partie « MotsDePasse » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    private static string ResolveOrGeneratePassword(string? password) =>
        PasswordGenerator.ResolveOrGenerate(password);

    public Task<ResetPasswordResultDto?> ResetPasswordAsync(int userId, CancellationToken ct = default) =>
        ResetPasswordAsync(userId, null, ct);

    /// <summary>
    /// v135 — « Mot de passe oublié » : mot de passe généré (envoyé par e-mail), et la personne devra choisir le
    /// sien dès sa connexion, comme avec le mot de passe commun de première connexion.
    /// </summary>
    public Task<ResetPasswordResultDto?> ReinitialiserAvecChangementImposeAsync(int userId, CancellationToken ct = default) =>
        ResetPasswordAsync(userId, null, ct, imposerChangement: true);

    /// <param name="motDePasseCommun">v131 — Mot de passe commun de première connexion (null : généré).
    /// La personne devra choisir le sien ; il n'est jamais renvoyé dans le résultat.</param>
    private async Task<ResetPasswordResultDto?> ResetPasswordAsync(int userId, string? motDePasseCommun, CancellationToken ct, bool imposerChangement = false)
    {
        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return null;

        // v38 : un collaborateur désactivé (sortie) ne peut pas se connecter : le dire tout de suite
        // plutôt que de donner un mot de passe qui échouera avec « e-mail ou mot de passe incorrect ».
        if (!user.IsActive)
            throw new InvalidOperationException(
                "Ce collaborateur est désactivé dans l'application : réactivez son compte avant de réinitialiser son mot de passe.");

        // v47 : sans mail interne, il n'y a pas d'identifiant de connexion à réinitialiser.
        if (MailInterne.EstProvisoire(user.Email))
            throw new InvalidOperationException(
                "Ce collaborateur n'a pas encore de mail interne : attribuez-lui son adresse "
                + "(Utilisateurs › Mails internes) avant de réinitialiser son mot de passe.");

        var commun = !string.IsNullOrWhiteSpace(motDePasseCommun);
        var password = commun ? motDePasseCommun!.Trim() : PasswordGenerator.Generate();

        // Le mot de passe Planning n'est changé qu'une fois le compte de connexion (Auth) à jour :
        // un échec côté Auth ne laisse plus deux mots de passe différents.
        var imposer = commun || imposerChangement;
        var auth = await ResetAuthPasswordAsync(user, password, ct, imposer ? true : null);
        if (!auth.Ok && auth.Introuvable)
        {
            // Compte de connexion absent (jamais créé, ou supprimé) : on le recrée, ou on le
            // relie par e-mail, avec ce mot de passe. Le lien AuthUserId est enregistré.
            _logger.LogWarning(
                "PasswordReset: compte Auth introuvable pour {Email} (AuthUserId={AuthUserId}) — réprovisionnement.",
                user.Email, user.AuthUserId);
            auth = await ReprovisionnerAuthAsync(user, password, ct);
            // v131 — Compte recréé : le changement imposé est posé ensuite (même mot de passe).
            if (auth.Ok && imposer)
                auth = await ResetAuthPasswordAsync(user, password, ct, true) is { Ok: true } pose ? pose with { Corrections = auth.Corrections } : auth;
        }
        if (!auth.Ok)
            throw new InvalidOperationException(
                $"La réinitialisation du compte de connexion a échoué : {auth.Message} Réessayez ou contactez l'administrateur.");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
        // v38 : lien vers le compte de connexion enregistré. Sans lui, une synchronisation suivante
        // (rôle, affectation) pouvait recréer un compte et rendre le nouveau mot de passe inutilisable.
        if (auth.AuthUserId is int authId && user.AuthUserId != authId)
        {
            _logger.LogInformation("PasswordReset: AuthUserId {Old} -> {New} pour {Email}", user.AuthUserId, authId, user.Email);
            user.AuthUserId = authId;
        }
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation(
            "PasswordReset: PlanningUserId={UserId} Email={Email} Actor={Actor}",
            user.Id,
            user.Email,
            _httpContextAccessor.HttpContext?.User?.Identity?.Name ?? "unknown");

        return new ResetPasswordResultDto
        {
            UserId = user.Id,
            Email = user.Email,
            // v131 — Le mot de passe commun n'est jamais renvoyé (l'Admin / RH le connaît déjà).
            TemporaryPassword = commun ? string.Empty : password,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Corrections = auth.Corrections.ToList(),
        };
    }

    public async Task<ResetPasswordsByGroupResultDto> ResetPasswordsByGroupAsync(
        ResetPasswordsByGroupRequest request,
        CancellationToken ct = default)
    {
        var scope = (request.Scope ?? string.Empty).Trim();
        var nodeId = (request.NodeId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(scope) || string.IsNullOrWhiteSpace(nodeId))
            throw new ArgumentException("Le type de groupe et l’identifiant sont requis.");
        // v131 — Mot de passe commun : mêmes règles que le compte de connexion (12 à 64 caractères).
        if (!string.IsNullOrWhiteSpace(request.MotDePasseCommun)
            && request.MotDePasseCommun.Trim().Length is < 12 or > 64)
            throw new ArgumentException("Le mot de passe commun doit contenir entre 12 et 64 caractères.");

        var normalized = scope.ToLowerInvariant() switch
        {
            "pole" or "etage" => "Pole",
            "cellule" => "Cellule",
            "service" or "sousservice" or "sous-service" => "Service",
            _ => throw new ArgumentException("Groupe invalide. Utilisez Pole, Cellule ou Service."),
        };

        var hintGuids = new HashSet<Guid>();
        foreach (var raw in request.EmployeeGuids ?? [])
        {
            if (Guid.TryParse(raw, out var g))
                hintGuids.Add(g);
        }

        // v47 : un collaborateur sans mail interne n'a pas de compte de connexion → jamais concerné.
        var suffixeProvisoire = "@" + MailInterne.DomaineProvisoire;
        var query = _context.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.SubService)!.ThenInclude(s => s!.Service)!.ThenInclude(sv => sv.Floor)
            .Where(u => u.IsActive && (u.Role == null || u.Role.Name != KyntusRoleNames.Admin))
            .Where(u => u.Email != string.Empty && !u.Email.EndsWith(suffixeProvisoire));

        query = normalized switch
        {
            "Pole" => query.Where(u =>
                hintGuids.Contains(u.Guid)
                || (u.SubService != null
                    && u.SubService.Service != null
                    && u.SubService.Service.Floor != null
                    && u.SubService.Service.Floor.PrimePoleId == nodeId)),
            "Cellule" => query.Where(u =>
                hintGuids.Contains(u.Guid)
                || (u.SubService != null
                    && u.SubService.Service != null
                    && u.SubService.Service.PrimeCelluleId == nodeId)),
            "Service" => query.Where(u =>
                hintGuids.Contains(u.Guid)
                || (u.SubService != null && u.SubService.PrimeServiceId == nodeId)),
            _ => query.Where(_ => false),
        };

        var matched = await query.ToListAsync(ct);

        const int maxBatch = 200;
        if (matched.Count > maxBatch)
            throw new InvalidOperationException(
                $"Ce groupe contient {matched.Count} employés (max {maxBatch}). Choisissez une cellule ou un service plus petit.");

        var result = new ResetPasswordsByGroupResultDto
        {
            Scope = normalized,
            NodeId = nodeId,
            TargetedCount = matched.Count,
        };

        foreach (var user in matched)
        {
            try
            {
                var reset = await ResetPasswordAsync(user.Id, request.MotDePasseCommun, ct);
                if (reset is null)
                {
                    result.FailedCount++;
                    result.Errors.Add($"{user.Email} : introuvable.");
                    continue;
                }

                result.ResetCount++;
                result.Items.Add(reset);
            }
            catch (Exception ex)
            {
                result.FailedCount++;
                result.Errors.Add($"{user.Email} : {ex.Message}");
                _logger.LogWarning(ex, "Group password reset failed for {Email}", user.Email);
            }
        }

        _logger.LogInformation(
            "PasswordResetGroup: Scope={Scope} Node={Node} Targeted={Targeted} Reset={Reset} Failed={Failed} Actor={Actor}",
            normalized,
            nodeId,
            result.TargetedCount,
            result.ResetCount,
            result.FailedCount,
            _httpContextAccessor.HttpContext?.User?.Identity?.Name ?? "unknown");

        return result;
    }

    private sealed record ResultatAuth(bool Ok, bool Introuvable, string Message)
    {
        /// <summary>v38 : compte Auth réinitialisé et corrections faites (réactivation, e-mail…).</summary>
        public int? AuthUserId { get; init; }
        public IReadOnlyList<string> Corrections { get; init; } = [];
    }

    private sealed class AuthResetReponse
    {
        public int Id { get; set; }
        public List<string>? Corrections { get; set; }
    }

    private async Task<ResultatAuth> ResetAuthPasswordAsync(User user, string newPassword, CancellationToken ct, bool? doitChanger = null)
    {
        try
        {
            var response = await _httpClient.PostAsJsonAsync(
                "api/auth/admin/reset-password",
                new
                {
                    EmployeeId = user.Guid,
                    AuthUserId = user.AuthUserId,
                    Email = user.Email,
                    NewPassword = newPassword,
                    Activer = user.IsActive,
                    DoitChanger = doitChanger,
                },
                ct);

            if (response.IsSuccessStatusCode)
            {
                AuthResetReponse? lu = null;
                try
                {
                    lu = await response.Content.ReadFromJsonAsync<AuthResetReponse>(cancellationToken: ct);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Réponse de réinitialisation Auth illisible pour {Email}", user.Email);
                }
                return new ResultatAuth(true, false, string.Empty)
                {
                    AuthUserId = lu is { Id: > 0 } ? lu.Id : null,
                    Corrections = lu?.Corrections ?? new List<string>(),
                };
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            _logger.LogWarning(
                "Reset Auth password failed for {Email} (AuthUserId={AuthUserId}, Guid={Guid}): {Status} {Body}",
                user.Email,
                user.AuthUserId,
                user.Guid,
                response.StatusCode,
                body);
            return new ResultatAuth(
                false,
                response.StatusCode == System.Net.HttpStatusCode.NotFound,
                MessageAuth(body, $"service d'authentification ({(int)response.StatusCode})."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reset Auth password exception for {Email}", user.Email);
            return new ResultatAuth(false, false, "service d'authentification injoignable.");
        }
    }

    /// <summary>Recrée (ou relie par e-mail) le compte de connexion avec le mot de passe donné.</summary>
    private async Task<ResultatAuth> ReprovisionnerAuthAsync(User user, string password, CancellationToken ct)
    {
        try
        {
            var response = await _httpClient.PostAsJsonAsync(
                "api/auth/register-from-planning",
                new
                {
                    Email = user.Email,
                    DefaultPassword = password,
                    RoleName = user.Role?.Name,
                    EmployeeId = user.Guid,
                    ImposerMotDePasse = true,
                },
                ct);
            if (response.IsSuccessStatusCode
                && await response.Content.ReadFromJsonAsync<AuthRegisterResult>(cancellationToken: ct) is { } result)
            {
                user.AuthUserId = result.Id;
                await _context.SaveChangesAsync(ct);
                if (result.SubjectId != Guid.Empty)
                    await _directoryEmployeeWrite.TryLinkAuthSubjectAsync(user.Guid, result.SubjectId);
                _logger.LogInformation(
                    "PasswordReset: compte Auth réprovisionné pour {Email} (AuthUserId={Id}).", user.Email, result.Id);
                return new ResultatAuth(true, false, string.Empty);
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            _logger.LogWarning("Réprovisionnement Auth échoué pour {Email} : {Status} {Body}", user.Email, response.StatusCode, body);
            return new ResultatAuth(false, false, MessageAuth(body, $"compte de connexion introuvable et recréation impossible ({(int)response.StatusCode})."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Réprovisionnement Auth : exception pour {Email}", user.Email);
            return new ResultatAuth(false, false, "service d'authentification injoignable.");
        }
    }

    /// <summary>Message lisible renvoyé par le service Auth ({ "message": "…" }), sinon <paramref name="defaut"/>.</summary>
    public static string MessageAuth(string? body, string defaut)
    {
        if (string.IsNullOrWhiteSpace(body)) return defaut;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && (doc.RootElement.TryGetProperty("message", out var m) || doc.RootElement.TryGetProperty("Message", out m))
                && m.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrWhiteSpace(m.GetString()))
            {
                var texte = m.GetString()!.Trim();
                return texte.EndsWith('.') ? texte : texte + ".";
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }
        return defaut;
    }
}
