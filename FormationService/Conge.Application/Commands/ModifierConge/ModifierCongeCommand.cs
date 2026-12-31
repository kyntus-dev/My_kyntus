using MediatR;

namespace Conge.Application.Commands.ModifierConge;

/// <summary>
/// v64.2 — Modification des dates d'une demande de congé (en attente ou validée) ; v67 : par tout compte
/// ayant le droit « Modifier les demandes de congé », dans son périmètre.
/// <paramref name="DateFin"/> est ignorée pour un congé exceptionnel (durée fixe).
/// </summary>
public record ModifierCongeCommand(
    Guid DemandeId,
    DateTime DateDebut,
    DateTime? DateFin,
    string? Commentaire,
    Guid ActeurId,
    string? ActeurRole,
    string? ActeurEmail = null,
    // v67 — Action du Super Admin : pas d'inscription au journal d'actions.
    bool ActeurSuperAdmin = false,
    // v199 — Droit « Modifier un congé à une date passée » (Admin / RH par défaut ; par rôle et par compte).
    bool DebutPasseAutorise = false
) : IRequest<ModifierCongeResult>;

public record ModifierCongeResult(
    Guid DemandeId,
    DateTime DateDebut,
    DateTime DateFin,
    double NombreJours,
    double AncienNombreJours);
