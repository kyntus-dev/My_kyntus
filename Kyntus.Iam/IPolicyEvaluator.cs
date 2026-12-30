namespace Kyntus.Iam;

public sealed record PolicyRequest(
    Guid SubjectId,
    string Role,
    string Action,
    string ResourceType,
    string? ResourceId = null,
    IReadOnlyDictionary<string, string>? Context = null);

public sealed record PolicyDecision(bool Allowed, string? Reason = null);

public interface IPolicyEvaluator
{
    Task<PolicyDecision> EvaluateAsync(PolicyRequest request, CancellationToken ct = default);
}

public interface IRebacClient
{
    Task<bool> IsDescendantAsync(Guid viewerId, Guid targetId, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetManagedNodeIdsAsync(Guid employeeId, string kind, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> GetManagedEmployeeIdsAsync(Guid actorId, CancellationToken ct = default);
    /// <summary>v215 — Validation des congés : seulement son contrat (chef de projet) ou ses pôles et cellules.</summary>
    Task<IReadOnlyList<Guid>> GetManagedEmployeeIdsCongesAsync(Guid actorId, CancellationToken ct = default) =>
        GetManagedEmployeeIdsAsync(actorId, ct);
    Task<bool> CanActOnAsync(Guid actorId, Guid targetEmployeeId, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> GetResponsibleIdsAsync(string kind, string nodeId, CancellationToken ct = default);
}

public interface IPermissionCatalog
{
    Task<bool> RoleHasActionAsync(string role, string action, string scope, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetEffectivePermissionKeysAsync(string role, CancellationToken ct = default);
}

/// <summary>
/// Exceptions de droits par compte (v19), au-dessus des droits du rôle.
/// null : pas d'exception ; true : action accordée au compte ; false : action retirée au compte.
/// </summary>
public interface ISubjectPermissionOverrides
{
    Task<bool?> GetOverrideAsync(Guid subjectId, string action, CancellationToken ct = default);
}

/// <summary>
/// v190 — Périmètre d'un droit accordé à un compte (« Accès par compte ») : Global, Pole, Cellule, Service,
/// Subtree ou Self. null : pas de droit accordé, ou droit enregistré avant v190 sans périmètre (ancienne règle).
/// </summary>
public interface ISubjectPermissionScopes
{
    Task<string?> GetGrantScopeAsync(Guid subjectId, string action, CancellationToken ct = default);
}

/// <summary>v190 — Périmètres connus, du plus large au plus étroit.</summary>
public static class IamScopes
{
    public static readonly string[] Tous = ["Global", "Subtree", "Pole", "Cellule", "Service", "Self"];

    /// <summary>Périmètre reconnu (casse normalisée), sinon « Self ».</summary>
    public static string Normaliser(string? scope) =>
        Tous.FirstOrDefault(s => string.Equals(s, scope?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Self";
}
