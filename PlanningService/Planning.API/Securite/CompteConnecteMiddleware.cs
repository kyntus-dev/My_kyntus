using System.Globalization;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;

namespace Planning.API.Securite;

/// <summary>
/// v115 — Le compte qui agit est toujours le compte connecté.
/// <para>
/// Plusieurs API Planning (renforts du samedi, demandes de changement, demandes exceptionnelles,
/// notifications…) lisaient l'identifiant du compte dans l'adresse (<c>?authUserId=</c>,
/// <c>?userId=</c> pour les notifications) : en le modifiant, un compte pouvait consulter ou agir au
/// nom d'un autre. L'identifiant de l'adresse est désormais remplacé par celui du jeton de connexion ;
/// pour les listes de demandes, il est ajouté s'il manque (sans lui, la liste n'était pas filtrée par
/// périmètre). L'interface envoie déjà l'identifiant du compte connecté : rien ne change pour elle.
/// </para>
/// </summary>
public static class CompteConnecteRequete
{
    /// <summary>Listes et actions dont le périmètre dépend du compte : l'identifiant est ajouté s'il manque.</summary>
    private static readonly string[] Obligatoire =
    [
        "/api/planning/change-requests",
        "/api/planning/exceptional-requests",
        "/api/planning/reinforcement-requests",
        "/api/planning/pending-requests-summary",
        "/api/planning/equipe",
    ];

    /// <summary>
    /// Adresse corrigée (null si rien à changer) pour le compte <paramref name="compte"/>. Seules les routes
    /// <c>/api/planning</c> sont concernées.
    /// </summary>
    public static QueryString? Corriger(string? chemin, QueryString requete, int compte)
    {
        var p = (chemin ?? string.Empty).TrimEnd('/');
        if (compte <= 0 || !p.StartsWith("/api/planning", StringComparison.OrdinalIgnoreCase))
            return null;
        var notifications = Sous(p, "/api/planning/notifications");
        var obligatoire = Obligatoire.Any(o => Sous(p, o));
        var valeur = compte.ToString(CultureInfo.InvariantCulture);

        var lu = requete.HasValue
            ? QueryHelpers.ParseQuery(requete.Value)
            : new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>();
        var sortie = new QueryBuilder();
        var change = false;
        var vu = false;
        foreach (var (cle, valeurs) in lu)
        {
            var cible = cle.Equals("authUserId", StringComparison.OrdinalIgnoreCase)
                || (notifications && cle.Equals("userId", StringComparison.OrdinalIgnoreCase));
            if (cle.Equals("authUserId", StringComparison.OrdinalIgnoreCase)) vu = true;
            foreach (var v in valeurs)
            {
                if (cible && v != valeur)
                {
                    sortie.Add(cle, valeur);
                    change = true;
                }
                else
                {
                    sortie.Add(cle, v ?? string.Empty);
                }
            }
        }
        if (obligatoire && !vu)
        {
            sortie.Add("authUserId", valeur);
            change = true;
        }
        return change ? sortie.ToQueryString() : null;
    }

    private static bool Sous(string chemin, string prefixe) =>
        chemin.Equals(prefixe, StringComparison.OrdinalIgnoreCase)
        || chemin.StartsWith(prefixe + "/", StringComparison.OrdinalIgnoreCase);
}

public sealed class CompteConnecteMiddleware(RequestDelegate next, ILogger<CompteConnecteMiddleware> logger)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (context.User.GetAuthUserId() is int compte && compte > 0
            && CompteConnecteRequete.Corriger(context.Request.Path.Value, context.Request.QueryString, compte) is { } corrigee)
        {
            var avant = context.Request.QueryString.Value ?? string.Empty;
            if (avant.Contains("serId=", StringComparison.OrdinalIgnoreCase))
                logger.LogWarning(
                    "Identifiant de compte de l'adresse remplacé par le compte connecté #{Compte} : {Method} {Path}{Avant}",
                    compte, context.Request.Method, context.Request.Path.Value, avant);
            context.Request.QueryString = corrigee;
        }
        return next(context);
    }
}
