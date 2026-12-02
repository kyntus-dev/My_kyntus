using Conge.Domain.Enums;
using MediatR;

namespace Conge.Application.Commands.ChangerStatutConge;

/// <summary>
/// v111 — Changement de statut d'un congé validé ou suspendu, depuis « Modifier la demande de congé »
/// (droit « Modifier les demandes de congé », dans le périmètre du compte) :
/// <list type="bullet">
/// <item>Suspendue : gelé (jours rendus, retiré du planning), réactivable ;</item>
/// <item>Validee : réactivation d'un congé suspendu (jours de nouveau décomptés, remis au planning) ;</item>
/// <item>EnAttente : « À confirmer plus tard » (repasse par la validation, jours rendus, retiré du planning) ;</item>
/// <item>Annulee : annulation définitive (jours rendus, retiré du planning).</item>
/// </list>
/// L'agent est prévenu ; la décision est inscrite dans l'historique de la demande et au journal d'actions.
/// </summary>
public record ChangerStatutCongeCommand(
    Guid DemandeId,
    StatutDemande NouveauStatut,
    string? Commentaire,
    Guid ActeurId,
    string? ActeurRole,
    string? ActeurEmail = null,
    bool ActeurSuperAdmin = false
) : IRequest<ChangerStatutCongeResult>;

public record ChangerStatutCongeResult(Guid DemandeId, StatutDemande AncienStatut, StatutDemande Statut, double JoursRendus, double JoursDecomptes);
