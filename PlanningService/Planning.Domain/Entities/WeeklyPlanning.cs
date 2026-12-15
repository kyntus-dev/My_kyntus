using Planning.Domain.Enums;
using Planning.Domain.Entities;

public class WeeklyPlanning
{
    public int Id { get; set; }
    public int SubServiceId { get; set; }
    public SubService SubService { get; set; }
    public string WeekCode { get; set; }
    public DateOnly WeekStartDate { get; set; }
    public PlanningStatus Status { get; set; } = PlanningStatus.Draft;

    // ? NOUVEAU — effectif total voulu par le manager (Option B)
    public int TotalEffectif { get; set; } = 0;

    // ? NOUVEAU — groupe samedi actif cette semaine (1 ou 2)
    public int SaturdayGroupId { get; set; } = 1;

    public int? ValidatedBy { get; set; }
    public User? Validator { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// v51 : raison du dernier echec de generation (modes non saisis par le superviseur, cellule
    /// vide...). Null apres une generation reussie. Affichee dans la liste et la vue du planning
    /// pour qu'une grille vide ne soit jamais muette.
    /// </summary>
    public string? GenerationErreur { get; set; }
    public DateTime? GenerationErreurLe { get; set; }

    /// <summary>
    /// v125 : planning enregistre (bouton Enregistrer) - ses shifts comptent comme prevu dans le
    /// tableau de presence meme tant qu'il n'est pas envoye aux equipes. Un planning deja envoye puis
    /// corrige (repasse en brouillon) reste enregistre : ses corrections comptent aussitot.
    /// </summary>
    public DateTime? EnregistreLe { get; set; }
    public int? EnregistrePar { get; set; }

    /// <summary>
    /// v125 : dernier envoi aux equipes (bouton Envoyer les plannings : notifications + e-mails).
    /// Enregistrer valide le planning sans prevenir personne ; Envoyer previent seulement.
    /// </summary>
    public DateTime? EnvoyeLe { get; set; }

    public ICollection<ShiftAssignment> ShiftAssignments { get; set; }
    public ICollection<WeeklyShiftConfig> WeeklyShiftConfigs { get; set; }
}