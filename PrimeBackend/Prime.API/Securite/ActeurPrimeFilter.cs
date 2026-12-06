using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Prime.Application.Abstractions;
using Prime.Infrastructure.Persistence;

namespace Prime.API.Securite;

/// <summary>
/// v122 — L'acteur d'une validation Prime est le compte connecté, pas celui écrit dans la requête.
/// <para>
/// Plusieurs actions de validation (pool global, fiches de service, paiements) recevaient l'identité de
/// l'acteur dans le corps (<c>UserId</c>, <c>Role</c>) et s'y fiaient : un compte pouvait y mettre
/// l'identifiant d'un RH et valider à sa place. Ce filtre ramène ces deux champs au compte du jeton.
/// </para>
/// <para>
/// Sans effet pour l'utilisateur honnête : l'écran envoie déjà son propre identifiant et son rôle.
/// L'Admin n'est pas concerné (il peut agir pour le compte d'un autre, comme avant).
/// </para>
/// </summary>
public sealed class ActeurPrimeFilter(ILogger<ActeurPrimeFilter> logger) : IAsyncActionFilter
{
    /// <summary>Corps de requête qui portent l'identité de l'acteur (et non une personne visée).</summary>
    public static readonly IReadOnlySet<string> TypesActeur = new HashSet<string>(StringComparer.Ordinal)
    {
        "GlobalPoolActingUserRequest",
        "GlobalPoolApproveStepRequest",
        "RejectSynthesisLineRequest",
        "SetSynthesisLinePaymentRequest",
        "UpdateSynthesisLineAdjustmentsRequest",
        "SavePrimeAbsenceSanctionConfigRequest",
        "PaySynthesisAllRequest",
        "ApproveServiceFicheRequest",
        "RejectServiceFicheRequest",
        "BulkApproveServiceFicheRequest",
    };

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var corps = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)
            ? []
            : context.ActionArguments.Values.Where(v => v is not null && TypesActeur.Contains(v.GetType().Name)).ToList();

        if (corps.Count == 0
            || http.User?.Identity?.IsAuthenticated != true
            || KyntusAdminRole(http.User.GetAuthRole()))
        {
            await next();
            return;
        }

        var resolver = http.RequestServices.GetService<IPrimeRequestUserResolver>();
        if (resolver is null)
        {
            await next();
            return;
        }

        var moi = await resolver.TryResolveAsync(http.Request, null, null, http.RequestAborted);
        if (moi is null)
        {
            context.Result = new ObjectResult(new
            {
                code = "ACTEUR_INCONNU",
                error = "Compte non reconnu dans Prime.",
                message = "Votre compte n'est pas reconnu dans Prime : action refusée.",
            })
            { StatusCode = 403 };
            return;
        }

        foreach (var body in corps)
        {
            var propId = body!.GetType().GetProperty("UserId");
            var propRole = body.GetType().GetProperty("Role");
            var idEcrit = propId?.GetValue(body) as string;
            var roleEcrit = propRole?.GetValue(body) as string;

            var memePersonne = await MemePersonneAsync(http, idEcrit, moi, http.RequestAborted);
            var decision = Decider(idEcrit, roleEcrit, moi.UserId, moi.Role, moi.Employee.Role, memePersonne);

            if (decision.UserId is not null && propId?.CanWrite == true)
                propId.SetValue(body, decision.UserId);
            if (decision.Role is not null && propRole?.CanWrite == true)
                propRole.SetValue(body, decision.Role);

            if (decision.UserId is not null || decision.Role is not null)
                logger.LogWarning(
                    "Prime : identité d'acteur corrigée sur {Path} (écrit {IdEcrit}/{RoleEcrit} → compte {Id}/{Role})",
                    http.Request.Path.Value, idEcrit, roleEcrit, moi.UserId, moi.Role);
        }

        await next();
    }

    /// <summary>Ce qu'il faut réécrire (null = garder la valeur envoyée).</summary>
    public sealed record DecisionActeur(string? UserId, string? Role);

    public static DecisionActeur Decider(
        string? idEcrit,
        string? roleEcrit,
        string monId,
        string monRoleJeton,
        string? monRoleFiche,
        bool memePersonne)
    {
        string? id = null;
        if (!string.IsNullOrWhiteSpace(idEcrit)
            && !string.Equals(idEcrit.Trim(), monId.Trim(), StringComparison.OrdinalIgnoreCase)
            && !memePersonne)
            id = monId;
        if (string.IsNullOrWhiteSpace(idEcrit))
            id = monId;

        string? role = null;
        if (!string.IsNullOrWhiteSpace(roleEcrit)
            && !IPrimeRequestUserResolver.RolesMatch(roleEcrit, monRoleJeton)
            && (string.IsNullOrWhiteSpace(monRoleFiche) || !IPrimeRequestUserResolver.RolesMatch(roleEcrit, monRoleFiche)))
            role = monRoleJeton;

        return new DecisionActeur(id, role);
    }

    private static bool KyntusAdminRole(string? role) =>
        string.Equals(role?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Doublon de fiche : l'identifiant écrit désigne une autre fiche Prime de la même personne
    /// (même e-mail que le jeton) — on le garde, comme avant.
    /// </summary>
    private static async Task<bool> MemePersonneAsync(HttpContext http, string? idEcrit, PrimeResolvedUser moi, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idEcrit)
            || string.Equals(idEcrit.Trim(), moi.UserId.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        var email = http.User.GetEmail()?.Trim();
        if (string.IsNullOrWhiteSpace(email)) return false;
        var db = http.RequestServices.GetService<PrimeDbContext>();
        if (db is null) return false;
        var id = idEcrit.Trim();
        var emailFiche = await db.Employees.AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => e.Email)
            .FirstOrDefaultAsync(ct);
        return !string.IsNullOrWhiteSpace(emailFiche)
            && string.Equals(emailFiche.Trim(), email, StringComparison.OrdinalIgnoreCase);
    }
}
