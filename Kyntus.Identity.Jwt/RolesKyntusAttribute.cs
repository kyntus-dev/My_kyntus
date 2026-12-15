using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Kyntus.Identity.Jwt;

/// <summary>
/// v122 — Réserve une action (ou un contrôleur) à des rôles de connexion précis.
/// Comparaison insensible à la casse sur le rôle du jeton (<see cref="KyntusJwtExtensions.GetAuthRole"/>),
/// pour ne pas dépendre de la casse exacte du rôle ni du type de claim. Refus : 403 avec un message clair.
/// La connexion reste exigée par le filtre global de chaque service.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RolesKyntusAttribute(params string[] roles) : Attribute, IAsyncAuthorizationFilter
{
    public IReadOnlyList<string> Roles { get; } = roles;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        if (EstAutorise(user.GetAuthRole(), Roles))
            return;

        // v152 — Rôle hors liste : la rubrique de cette API accordée dans « Accès par rôle » / « Accès par
        // compte » suffit (gestionnaire Kyntus.Iam des exigences de rôle ; rien de plus si absent).
        var auth = context.HttpContext.RequestServices.GetService<IAuthorizationService>();
        if (auth is not null
            && (await auth.AuthorizeAsync(user, context.HttpContext, [new RolesAuthorizationRequirement(Roles)])).Succeeded)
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
