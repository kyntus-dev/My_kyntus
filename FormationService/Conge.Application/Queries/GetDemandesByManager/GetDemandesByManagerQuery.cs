using Conge.Application.DTOs;
using MediatR;

namespace Conge.Application.Queries.GetDemandesByManager;

/// <param name="ManagerId">Responsable dont on lit la file (identifiant d'employé).</param>
/// <param name="ToutVoir">v166 : Admin (rôle lu dans le jeton) — toutes les demandes de l'entreprise, à chaque étape.</param>
/// <param name="EstRh">v166 : RH (rôle lu dans le jeton) — file RH, même si la fiche locale porte un autre rôle.</param>
public record GetDemandesByManagerQuery(
    Guid ManagerId,
    bool ToutVoir = false,
    bool EstRh = false
) : IRequest<IEnumerable<DemandeCongeDto>>;