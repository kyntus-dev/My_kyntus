using Conge.Domain.Entities;
using Conge.Domain.Enums;

namespace Conge.Domain.Interfaces;

public interface ISoldeCongeRepository
{
    Task<SoldeConge?> GetByEmployeAndAnneeAsync(Guid employeId, int annee, CancellationToken ct = default);
    Task<IEnumerable<SoldeConge>> GetAllByEmployeAsync(Guid employeId, CancellationToken ct = default);
    Task AddAsync(SoldeConge solde, CancellationToken ct = default);
    void Update(SoldeConge solde);

    /// <summary>
    /// v105 — Compteur cumulé de l'employé (null : compteur pas encore ouvert, faute d'historique HTEL
    /// repris — le solde annuel d'avant s'applique).
    /// </summary>
    Task<CompteurCongesEtat?> GetCompteurAsync(Guid employeId, CancellationToken ct = default) =>
        Task.FromResult<CompteurCongesEtat?>(null);
}

/// <summary>
/// v105 — État du compteur cumulé : départ, mois acquis, jours acquis, pris et restants.
/// v186 — <see cref="AvantDepart"/> : jours pris dans l'année du départ mais AVANT la date de départ (période
/// soldée) : ils ne sont plus retirés du compteur (déjà exclus de <see cref="Pris"/>).
/// </summary>
public sealed record CompteurCongesEtat(DateOnly Depart, int Mois, double Acquis, double Pris, double AvantDepart = 0)
{
    public double Restant => Math.Round(Acquis - Pris, 2);
}

public interface IEmployeSnapshotRepository
{
    Task<EmployeSnapshot?> GetByEmployeIdAsync(Guid employeId, CancellationToken ct = default);
    Task<EmployeSnapshot?> GetByEmployeIdOrEmailAsync(Guid employeId, string? email, CancellationToken ct = default);
    Task<IEnumerable<EmployeSnapshot>> GetByManagerIdAsync(Guid managerId, CancellationToken ct = default);
    /// <summary>
    /// Employés du périmètre : ManagerId direct et/ou nœuds org (cellule, service, pôle).
    /// </summary>
    Task<IReadOnlyList<EmployeSnapshot>> GetByPerimeterAsync(
        Guid managerId,
        IReadOnlyList<string>? orgNodeIds,
        CancellationToken ct = default);
    Task<IReadOnlyList<EmployeSnapshot>> GetAllAsync(CancellationToken ct = default);
    Task<IReadOnlyList<EmployeSnapshot>> GetByServiceIdAsync(Guid serviceId, CancellationToken ct = default);
    /// <summary>Employés rattachés à un nœud org (cellule, service Directory ou ServiceId legacy).</summary>
    Task<IReadOnlyList<EmployeSnapshot>> GetByOrgNodeIdAsync(string orgNodeId, CancellationToken ct = default);
    Task AddAsync(EmployeSnapshot employe, CancellationToken ct = default);
    void Update(EmployeSnapshot employe);
    void Remove(EmployeSnapshot employe);
    Task<EmployeSnapshot?> GetAdminOuRhAsync(CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid employeId, CancellationToken ct = default);
}

public interface IOrgNodeCongeRepository
{
    Task<OrgNodeConge?> GetByIdAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<OrgNodeConge>> GetAllActiveAsync(CancellationToken ct = default);
    Task UpsertAsync(string id, string name, string level, string? parentId, CancellationToken ct = default);
    Task MarkDeletedAsync(string id, CancellationToken ct = default);
}

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}