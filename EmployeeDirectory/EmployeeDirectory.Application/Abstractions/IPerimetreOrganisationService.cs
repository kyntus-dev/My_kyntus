using EmployeeDirectory.Application.Org;

namespace EmployeeDirectory.Application.Abstractions;

/// <summary>
/// v117 — Périmètre d'un compte dans l'organisation (responsabilités inscrites dans Organisation RH,
/// contrats dont il est responsable), déjà étendu à tout ce que contiennent ses nœuds.
/// </summary>
public interface IPerimetreOrganisationService
{
    Task<PerimetreOrganisation> CalculerAsync(Guid? subjectId, CancellationToken ct = default);
}
