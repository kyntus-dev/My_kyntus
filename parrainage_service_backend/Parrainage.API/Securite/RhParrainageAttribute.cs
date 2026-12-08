using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Parrainage.Application.Abstractions;
using Parrainage.Application.Authorization;

namespace Parrainage.API.Securite;

/// <summary>
/// v122 — Action réservée au RH (et à l'Admin), avec la même règle que le circuit RH existant
/// (<c>ExecuteRhWorkflow</c>) : rôle effectif Parrainage (jeton + rôle du portail), <see cref="ParrainageRoleGuard.IsRh"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RhParrainageAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        if (http.User?.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        var resolver = http.RequestServices.GetService<IParrainageRequestUserResolver>();
        var role = resolver?.Resolve(null, null, null).Role ?? string.Empty;
        if (ParrainageRoleGuard.IsRh(role))
            return;

        context.Result = new ObjectResult(new
        {
            code = "ROLE_REQUIS",
            error = "Action réservée aux RH.",
            message = "Action réservée aux RH et à l'administrateur.",
        })
        { StatusCode = 403 };
    }
}
