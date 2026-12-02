using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services.Notifications;

/// <summary>
/// v109 — Auteur des notifications : toute notification enregistrée pendant une action d'un utilisateur
/// connecté (publier un planning, valider une demande…) porte son nom, affiché sur la carte de
/// notification. Sans utilisateur connecté (rappels automatiques, messages entre services) la notification
/// reste sans auteur, sauf si l'appelant l'a fourni. Ne bloque jamais l'enregistrement.
/// </summary>
public sealed class AuteurNotificationsInterceptor(
    IHttpContextAccessor http,
    IServiceScopeFactory scopes,
    ILogger<AuteurNotificationsInterceptor> logger) : SaveChangesInterceptor
{
    private const string CleCache = "kyntus.v109.auteur";

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        try
        {
            var aRenseigner = ARenseigner(eventData.Context);
            if (aRenseigner.Count > 0 && Acteur() is { } a)
                Appliquer(aRenseigner, a.AuthId, NomCache() ?? NomDepuis(a.AuthId, a.Repli));
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Auteur de notification non renseigné.");
        }
        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        try
        {
            var aRenseigner = ARenseigner(eventData.Context);
            if (aRenseigner.Count > 0 && Acteur() is { } a)
                Appliquer(aRenseigner, a.AuthId, NomCache() ?? await NomDepuisAsync(a.AuthId, a.Repli, cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Auteur de notification non renseigné.");
        }
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static List<PlanningNotification> ARenseigner(DbContext? ctx) =>
        ctx is null
            ? []
            : ctx.ChangeTracker.Entries<PlanningNotification>()
                .Where(e => e.State == EntityState.Added && e.Entity.AuteurAuthId is null && string.IsNullOrWhiteSpace(e.Entity.AuteurNom))
                .Select(e => e.Entity)
                .ToList();

    private (int AuthId, string Repli)? Acteur()
    {
        var u = http.HttpContext?.User;
        if (u?.Identity?.IsAuthenticated != true || u.GetAuthUserId() is not int authId) return null;
        var repli = u.FindFirst("name")?.Value ?? u.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? u.GetEmail() ?? string.Empty;
        return (authId, repli);
    }

    private string? NomCache() => http.HttpContext?.Items[CleCache] as string;

    private void Appliquer(List<PlanningNotification> notifs, int authId, string nom)
    {
        if (http.HttpContext is { } h) h.Items[CleCache] = nom;
        var n = nom.Length > 150 ? nom[..150] : nom;
        foreach (var x in notifs)
        {
            x.AuteurAuthId = authId;
            x.AuteurNom = n.Length > 0 ? n : null;
        }
    }

    // Nom lu dans un contexte séparé : jamais de requête sur le contexte en cours d'enregistrement.
    private async Task<string> NomDepuisAsync(int authId, string repli, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var u = await db.Users.AsNoTracking()
            .Where(x => x.AuthUserId == authId)
            .Select(x => new { x.FirstName, x.LastName })
            .FirstOrDefaultAsync(ct);
        return Format(u?.FirstName, u?.LastName, repli);
    }

    private string NomDepuis(int authId, string repli)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var u = db.Users.AsNoTracking()
            .Where(x => x.AuthUserId == authId)
            .Select(x => new { x.FirstName, x.LastName })
            .FirstOrDefault();
        return Format(u?.FirstName, u?.LastName, repli);
    }

    /// <summary>« Prénom NOM » ; à défaut l'identifiant de connexion.</summary>
    public static string Format(string? prenom, string? nom, string repli)
    {
        var p = (prenom ?? string.Empty).Trim();
        var n = (nom ?? string.Empty).Trim().ToUpperInvariant();
        var complet = $"{p} {n}".Trim();
        return complet.Length > 0 ? complet : (repli ?? string.Empty).Trim();
    }
}
