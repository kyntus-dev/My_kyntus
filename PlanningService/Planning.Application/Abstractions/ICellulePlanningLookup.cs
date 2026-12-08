namespace Planning.Application.Abstractions;

/// <summary>
/// v115 — Cellule (sous-service) concernée par une écriture sur la grille : sert au contrôle de périmètre
/// des API Planning. Null quand l'élément n'existe pas.
/// </summary>
public interface ICellulePlanningLookup
{
    Task<int?> DuPlanningAsync(int planningId, CancellationToken ct = default);
    Task<int?> DeLAffectationAsync(int shiftAssignmentId, CancellationToken ct = default);
    Task<int?> DeLAgentAsync(int userId, CancellationToken ct = default);

    /// <summary>v117 — Cellule (sous-service) de chaque agent.</summary>
    Task<Dictionary<int, int?>> DesAgentsAsync(IReadOnlyCollection<int> userIds, CancellationToken ct = default);

    /// <summary>
    /// v117 — Compte Planning (id) et sous-services de son périmètre (responsabilités inscrites dans
    /// Organisation RH) pour le compte connecté ; null si le compte Planning est introuvable.
    /// </summary>
    Task<(int Id, HashSet<int> Perimetre)?> PerimetreDuCompteAsync(int authUserId, CancellationToken ct = default);
}
