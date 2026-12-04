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
}
