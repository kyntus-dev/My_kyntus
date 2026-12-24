using MediatR;

namespace Conge.Application.Commands.ValiderConge;

/// <param name="SansEtapeRh">v194 — Collaborateur qui valide lui-même ses congés : décision finale.</param>
public record ValiderCongeSuperviseurCommand(
    Guid DemandeId,
    Guid SuperviseurId,
    string? Commentaire = null,
    bool SansEtapeRh = false
) : IRequest<bool>;

public record ValiderCongeRhCommand(
    Guid DemandeId,
    Guid RhId,
    string? Commentaire = null
) : IRequest<bool>;

/// <summary>Compat : route historique /valider — oriente selon le statut courant.</summary>
public record ValiderCongeCommand(
    Guid DemandeId,
    Guid ManagerId,
    string? Commentaire = null
) : IRequest<bool>;
