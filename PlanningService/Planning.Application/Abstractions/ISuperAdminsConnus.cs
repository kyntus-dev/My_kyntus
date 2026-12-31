namespace Planning.Application.Abstractions;

/// <summary>
/// v191 — Comptes Super Admin (identifiants Planning et sujets). Le Super Admin est invisible pour les autres
/// comptes : listes d'utilisateurs, fiches, comptes à régler.
/// </summary>
public interface ISuperAdminsConnus
{
    Task<(IReadOnlySet<int> Ids, IReadOnlySet<Guid> Guids)> GetAsync(CancellationToken ct = default);
}
