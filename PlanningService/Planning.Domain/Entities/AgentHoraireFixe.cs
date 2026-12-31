namespace Planning.Domain.Entities;

/// <summary>
/// v219 — Horaire fixe d'un agent, choisi dans « Configuration des shifts » de sa cellule : appliqué à chaque
/// génération jusqu'à ce qu'il soit modifié ou retiré. L'agent ne participe plus à la rotation ; les autres, si.
/// </summary>
public class AgentHoraireFixe
{
    /// <summary>Un seul horaire fixe par agent.</summary>
    public int UserId { get; set; }

    /// <summary>Cellule où il a été choisi : sans effet si l'agent change de cellule.</summary>
    public int SubServiceId { get; set; }

    /// <summary>Lundi → vendredi.</summary>
    public TimeOnly HeureDebut { get; set; }
    public TimeOnly HeureFin { get; set; }

    /// <summary>Samedis travaillés ; null = horaires du samedi par rotation, comme avant.</summary>
    public TimeOnly? SamediDebut { get; set; }
    public TimeOnly? SamediFin { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int? UpdatedBy { get; set; }
}
