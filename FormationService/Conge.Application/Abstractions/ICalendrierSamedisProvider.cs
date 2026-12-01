using Conge.Domain.Entities;

namespace Conge.Application.Abstractions;

/// <summary>
/// v99 — Samedis travaillés d'un agent sur une période, lus dans le Planning (mode du samedi et groupe
/// G1 / G2). En cas d'échec, l'implémentation renvoie <see cref="CalendrierSamedis.NonVerifie"/> :
/// aucun samedi décompté, comme avant la v99, et le décompte le signale.
/// </summary>
public interface ICalendrierSamedisProvider
{
    Task<CalendrierSamedis> ObtenirAsync(Guid employeId, DateOnly du, DateOnly au, CancellationToken ct = default);
}
