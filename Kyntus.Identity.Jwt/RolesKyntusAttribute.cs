using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Kyntus.Identity.Jwt;

/// <summary>
/// v122 — Réserve une action (ou un contrôleur) à des rôles de connexion précis.
/// Comparaison insensible à la casse sur le rôle du jeton (<see cref="KyntusJwtExtensions.GetAuthRole"/>),
/// pour ne pas dépendre de la casse exacte du rôle ni du type de claim. Refus : 403 avec un message clair.
/// La connexion reste exigée par le filtre global de chaque service.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RolesKyntusAttribute(params string[] roles) : Attribute, IAuthorizationFilter
{
    public IReadOnlyList<string> Roles { get; } = roles;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        if (EstAutorise(user.GetAuthRole(), Roles))
            return;

        context.Result = new ObjectResult(new
        {
            code = "ROLE_REQUIS",
            error = "Action réservée à un autre rôle.",
            message = $"Action réservée : {string.Join(", ", Roles)}.",
        })
        { StatusCode = 403 };
    }

    public static bool EstAutorise(string? role, IEnumerable<string> roles) =>
        !string.IsNullOrWhiteSpace(role)
        && roles.Any(r => string.Equals(r.Trim(), role.Trim(), StringComparison.OrdinalIgnoreCase));
}
