using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kyntus.Iam;

/// <summary>
/// v152 — Droits accordés à l'appelant dans « Accès par rôle » et « Accès par compte » (rôle + exceptions du
/// compte, retraits déjà déduits), sous la forme « écran.Verbe » (sans le périmètre).
/// </summary>
public interface IDroitsAccordesProvider
{
    Task<IReadOnlySet<string>> GetAsync(ClaimsPrincipal user, CancellationToken ct = default);
}

/// <summary>
/// v152 — « Accorder » fonctionne enfin pour les API dont les rôles étaient écrits en dur
/// (<c>[Authorize(Roles = …)]</c>, <c>[RolesKyntus(…)]</c>) : quand le rôle de connexion n'est pas dans la liste,
/// la requête passe si la rubrique de cette API (table <see cref="AdminFeatureRouteMap"/>) est accordée à son rôle ou
/// à son compte. Strictement additif : un appel déjà permis ne change pas (et n'interroge rien) ; seul un appel
/// qui aurait été refusé peut passer, et seulement par un droit coché.
/// <para>
/// Jamais par ce biais : « Accès par rôle », « Accès par compte », « Rôles » (pas d'auto-attribution de droits),
/// les fonctionnalités du seul Super Admin, et le joker « tous les droits » de l'administrateur.
/// </para>
/// </summary>
public static class DroitsAccordes
{
    public static readonly IReadOnlySet<string> EcransExclus = new HashSet<string>(
        ["admin.access", "admin.comptes", "admin.roles", "perimetre.global"],
        StringComparer.Ordinal);

    /// <summary>
    /// API dont la rubrique de la table générale est plus large que la liste de rôles écrite en dur (l'ouvrir par
    /// droit accordé élargirait l'accès dès l'installation) : rubrique précise ci-dessous, ou aucune ouverture.
    /// Contrôlé par les tests (aucun rôle ne gagne d'accès avec les droits par défaut).
    /// </summary>
    private static readonly (string Methode, string Prefixe, string? Ecran)[] Precises =
    [
        // Réclamations / idées : seul « Traiter les demandes » ouvre la liste et le traitement.
        ("GET", "/api/reclamation/historique", null),
        ("GET", "/api/reclamation/reporting", "qualite.admin"),
        ("GET", "/api/reclamation", "qualite.admin"),
        ("*", "/api/reclamation/*/traiter", "qualite.admin"),
        ("*", "/api/reclamation/*/assigner", "qualite.admin"),
        ("*", "/api/reclamation/*/prioriser", "qualite.admin"),
        ("GET", "/api/proposition", null),
        ("*", "/api/proposition/*/evaluer", "qualite.admin"),
        ("*", "/api/proposition/*/assigner", "qualite.admin"),
        ("*", "/api/proposition/*/prioriser", "qualite.admin"),
        // Étape RH du circuit des congés : contrôlée dans le service (v191 : Admin, RH ou validation « Toute l'entreprise »).
        ("*", "/api/conges/*/valider-rh", null),
        // v191 — Pointeuses : « Correspondance pointeuses » seulement (pas « Pointages de l'équipe », plus large).
        ("*", "/api/planning/pointage/etat", "pointage.correspondances:View"),
        ("*", "/api/planning/pointage/synchroniser", "pointage.correspondances:Act"),
        // Prime / parrainage : journaux d'audit = rubriques de l'Audit ; écrans d'administration Prime : inchangés.
        ("GET", "/api/audit", "audit.dashboard"),
        ("GET", "/api/prime/admin/audit-logs", "audit.journal"),
        ("GET", "/api/parrainage/audit", "audit.journal"),
        ("*", "/api/prime/config", null),
        ("GET", "/api/admin", null),
        // Campagnes (brouillons, statistiques) : « Nouvelle publication » seulement, pas le fil d'actualités.
        ("GET", "/api/newsletter/campaigns", "communication.newsletter"),
        // La rubrique n'a pas de verbe « Valider » : publier une campagne relève de « Modifier ».
        ("*", "/api/newsletter/campaigns/*/publish", "communication.newsletter:Act"),
    ];

    private static (bool Trouve, string? Ecran) Precise(string method, string[] segments)
    {
        foreach (var (m, prefixe, ecran) in Precises)
        {
            if (m != "*" && !string.Equals(m, method, StringComparison.OrdinalIgnoreCase)) continue;
            var p = prefixe.Trim('/').Split('/');
            if (segments.Length < p.Length) continue;
            var ok = true;
            for (var i = 0; i < p.Length && ok; i++)
                ok = p[i] == "*" || string.Equals(p[i], segments[i], StringComparison.Ordinal);
            // « GET /api/reclamation » : la liste elle-même (pas « /api/reclamation/{id} »).
            if (ok && prefixe is "/api/reclamation" or "/api/proposition" && segments.Length > p.Length && method == "GET"
                && int.TryParse(segments[p.Length], out _))
                return (true, null);
            if (ok) return (true, ecran);
        }
        return (false, null);
    }

    /// <summary>Clés « écran.Verbe » qui ouvriraient cette requête (vide : aucune).</summary>
    public static IReadOnlyList<string> ClesPour(string method, string? path)
    {
        var feature = AdminFeatureRouteMap.Resolve(method, path);
        if (feature is not null)
        {
            var segments = (path ?? string.Empty).Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.ToLowerInvariant()).ToArray();
            var (trouve, ecran) = Precise(method.ToUpperInvariant(), segments);
            if (trouve)
            {
                if (ecran is null) return [];
                var parts = ecran.Split(':');
                return EcransExclus.Contains(parts[0])
                    ? []
                    : [$"{parts[0]}.{(parts.Length > 1 ? parts[1] : AdminRestrictionRules.VerbePourRole(feature.Verb))}"];
            }
        }
        if (feature is null) return [];
        return feature.Screens
            .Where(s => !EcransExclus.Contains(s) && AdminRestrictionRules.EstReglable(s, feature.VerbePour(s)))
            .Select(s => $"{s}.{AdminRestrictionRules.VerbePourRole(feature.VerbePour(s))}")
            .ToList();
    }

    public static bool Accorde(IReadOnlySet<string> droits, string method, string? path) =>
        droits.Count > 0 && ClesPour(method, path).Any(droits.Contains);

    public static async Task<bool> AccordeAsync(HttpContext? http, CancellationToken ct = default)
    {
        if (http?.User?.Identity?.IsAuthenticated != true) return false;
        if (KyntusAdminClaims.SubjectId(http.User) is null) return false;
        var cles = ClesPour(http.Request.Method, http.Request.Path.Value);
        if (cles.Count == 0) return false;
        var provider = http.RequestServices.GetService<IDroitsAccordesProvider>();
        if (provider is null) return false;
        var droits = await provider.GetAsync(http.User, ct);
        return cles.Any(droits.Contains);
    }

    /// <summary>
    /// v191 — La rubrique est-elle accordée à l'appelant (rôle ou compte) pour cette requête ? Lecture : n'importe
    /// quel verbe de la rubrique ; écriture : Modifier, Valider ou Configurer. Pour les contrôles écrits en code
    /// (politiques « RequireAssertion ») : strictement additif, comme <see cref="DroitAccordeAuthorizationHandler"/>.
    /// </summary>
    public static async Task<bool> RubriqueAccordeeAsync(HttpContext? http, string ecran, CancellationToken ct = default)
    {
        if (http?.User?.Identity?.IsAuthenticated != true || KyntusAdminClaims.SubjectId(http.User) is null) return false;
        if (EcransExclus.Contains(ecran)) return false;
        var provider = http.RequestServices.GetService<IDroitsAccordesProvider>();
        if (provider is null) return false;
        IReadOnlySet<string> droits;
        try
        {
            droits = await provider.GetAsync(http.User, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
        var lecture = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
        return lecture
            ? droits.Any(d => d.StartsWith(ecran + ".", StringComparison.Ordinal))
            : droits.Contains($"{ecran}.Act") || droits.Contains($"{ecran}.Validate") || droits.Contains($"{ecran}.Configure");
    }

    /// <summary>« écran.Verbe:Périmètre » → « écran.Verbe » ; le joker « * » est ignoré.</summary>
    public static IReadOnlySet<string> Normaliser(IEnumerable<string>? cles) =>
        (cles ?? [])
            .Select(k => (k ?? string.Empty).Split(':')[0].Trim())
            .Where(k => k.Length > 0 && k != "*" && AdminRestrictionRules.Split(k) is not null)
            .ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// v152 — Complète les contrôles <c>[Authorize(Roles = …)]</c> : si le rôle n'est pas dans la liste, la rubrique
/// accordée (rôle ou compte) suffit. Ne refuse jamais rien.
/// </summary>
public sealed class DroitAccordeAuthorizationHandler(IHttpContextAccessor accessor) : AuthorizationHandler<RolesAuthorizationRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, RolesAuthorizationRequirement requirement)
    {
        var user = context.User;
        if (user?.Identity?.IsAuthenticated != true) return;
        if (!context.PendingRequirements.Contains(requirement)) return;
        var role = KyntusAdminClaims.Role(user);
        if (requirement.AllowedRoles.Any(r => user.IsInRole(r) || string.Equals(r?.Trim(), role, StringComparison.OrdinalIgnoreCase)))
            return;
        var http = context.Resource as HttpContext ?? accessor.HttpContext;
        if (http is null) return;
        try
        {
            if (await DroitsAccordes.AccordeAsync(http, http.RequestAborted))
                context.Succeed(requirement);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            http.RequestServices.GetService<ILogger<DroitAccordeAuthorizationHandler>>()
                ?.LogWarning(ex, "Droits accordés indisponibles : contrôle par rôle seul.");
        }
    }
}

/// <summary>
/// v152 — Droits accordés lus dans Employee Directory (<c>GET /api/iam/effective-permissions</c>, JWT relayé),
/// gardés 10 secondes par compte. Annuaire indisponible : aucun droit en plus (comportement historique).
/// </summary>
public sealed class DirectoryHttpDroitsAccordesProvider(
    HttpClient http,
    IMemoryCache cache,
    IHttpContextAccessor accessor,
    ILogger<DirectoryHttpDroitsAccordesProvider> logger) : IDroitsAccordesProvider
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(10);
    private static readonly IReadOnlySet<string> Aucun = new HashSet<string>();

    public async Task<IReadOnlySet<string>> GetAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var subject = KyntusAdminClaims.SubjectId(user);
        // Seuls les droits de l'appelant sont lisibles (JWT relayé).
        if (subject is null || KyntusAdminClaims.SubjectId(accessor.HttpContext?.User) != subject)
            return Aucun;
        var key = $"kyntus:droits-accordes:{subject:N}:{KyntusAdminClaims.Role(user)}";
        if (cache.TryGetValue(key, out IReadOnlySet<string>? cached) && cached is not null)
            return cached;
        try
        {
            var dto = await http.GetFromJsonAsync<EffectivePermissionsReponse>("api/iam/effective-permissions", ct);
            var droits = DroitsAccordes.Normaliser(dto?.Permissions);
            cache.Set(key, droits, Ttl);
            return droits;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Droits accordés indisponibles (annuaire) pour {SubjectId}.", subject);
            cache.Set(key, Aucun, TimeSpan.FromSeconds(5));
            return Aucun;
        }
    }

    private sealed record EffectivePermissionsReponse(IReadOnlyList<string>? Permissions);
}
