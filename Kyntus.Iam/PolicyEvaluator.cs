using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kyntus.Iam;

public sealed class PolicyEvaluator(
    IPermissionCatalog catalog,
    IRebacClient rebac,
    ILogger<PolicyEvaluator> logger,
    ISubjectPermissionOverrides? overrides = null,
    IAdminRestrictionProvider? adminRestrictions = null,
    ISubjectPermissionScopes? grantScopes = null) : IPolicyEvaluator
{
    public async Task<PolicyDecision> EvaluateAsync(PolicyRequest request, CancellationToken ct = default)
    {
        var role = request.Role.Trim();
        var action = request.Action.Trim();

        if (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            // v60 — Tous les droits, sauf les fonctionnalités retirées par le Super Admin.
            if (adminRestrictions is not null && request.SubjectId != Guid.Empty)
            {
                var restrictions = await adminRestrictions.GetAsync(request.SubjectId, ct);
                if (restrictions.IsDenied(action))
                    return new PolicyDecision(false, "Fonctionnalité retirée");
            }
            return new PolicyDecision(true);
        }

        // Exceptions du compte (v19) : un retrait l'emporte sur le rôle ; un ajout ouvre l'écran
        // (et les ressources du compte lui-même), le périmètre des données restant celui du rôle.
        if (overrides is not null && request.SubjectId != Guid.Empty)
        {
            var exception = await overrides.GetOverrideAsync(request.SubjectId, action, ct);
            if (exception == false)
                return new PolicyDecision(false, "Retiré pour ce compte");
            // v66 — « Consulter » retiré au compte = écran entier retiré : Modifier / Valider / Configurer
            // ne peuvent plus passer par le rôle.
            var parts = AdminRestrictionRules.Split(action);
            if (exception is null
                && parts.HasValue
                && parts.Value.Verb != "View"
                && await overrides.GetOverrideAsync(request.SubjectId, parts.Value.Screen + ".View", ct) == false)
                return new PolicyDecision(false, "Écran retiré pour ce compte");
            // v191 — Droit réglé pour le compte avec un périmètre (Accès par compte) : ce périmètre fait foi pour
            // cette action, à la place de celui du rôle (ni plus, ni moins).
            if (exception == true && grantScopes is not null
                && await grantScopes.GetGrantScopeAsync(request.SubjectId, action, ct) is { } porteeCompte)
            {
                return await CouvreAsync(IamScopes.Normaliser(porteeCompte), request, ct)
                    ? new PolicyDecision(true)
                    : new PolicyDecision(false, "Hors du périmètre accordé à ce compte");
            }
            if (exception == true
                && (string.IsNullOrWhiteSpace(request.ResourceId)
                    || (Guid.TryParse(request.ResourceId, out var own) && own == request.SubjectId)))
                return new PolicyDecision(true);
        }

        var scopes = new[] { "Global", "Self", "Subtree", "Pole", "Cellule", "Service" };
        foreach (var scope in scopes)
        {
            if (!await catalog.RoleHasActionAsync(role, action, scope, ct))
                continue;
            if (await CouvreAsync(scope, request, ct))
                return new PolicyDecision(true);
        }

        logger.LogDebug("Policy denied {Role} {Action} on {ResourceType}/{ResourceId}", role, action, request.ResourceType, request.ResourceId);
        return new PolicyDecision(false, "Permission denied");
    }

    /// <summary>Le périmètre couvre-t-il la ressource demandée ? (pas de ressource : droit d'écran.)</summary>
    private async Task<bool> CouvreAsync(string scope, PolicyRequest request, CancellationToken ct)
    {
        // Droit d'écran (matrice Admin) : pas de ressource = le rôle a l'action.
        if (scope == "Global" || string.IsNullOrWhiteSpace(request.ResourceId))
            return true;

        if (scope == "Self")
            return Guid.TryParse(request.ResourceId, out var rid) && rid == request.SubjectId;

        if (scope == "Subtree")
            return Guid.TryParse(request.ResourceId, out var targetId)
                   && await rebac.IsDescendantAsync(request.SubjectId, targetId, ct);

        if (scope is "Pole" or "Cellule" or "Service")
        {
            var kind = scope switch
            {
                "Pole" => "ChefDeProjet",
                "Cellule" => "Superviseur",
                _ => "ReferentTechnique",
            };
            var nodes = await rebac.GetManagedNodeIdsAsync(request.SubjectId, kind, ct);
            return nodes.Contains(request.ResourceId, StringComparer.OrdinalIgnoreCase);
        }
        return false;
    }
}

public static class IamServiceCollectionExtensions
{
    public static IServiceCollection AddKyntusIam(this IServiceCollection services)
    {
        services.AddScoped<IPolicyEvaluator, PolicyEvaluator>();
        return services;
    }
}
