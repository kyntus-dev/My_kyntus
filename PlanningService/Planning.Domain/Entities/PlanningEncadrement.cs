namespace Planning.Domain.Entities;

/// <summary>
/// v100 — Planning de l'encadrement (RP, superviseurs, référents techniques, formateurs, qualiticiens),
/// un par pôle. Module séparé du planning des agents : ses propres horaires, membres et affectations,
/// générés avec les mêmes règles (minimum par horaire, rotation de l'ouverture et de la fin de service,
/// pas deux jours de suite sur le même horaire, un samedi sur deux en G1 / G2, congés et fériés).
/// </summary>
public static class EncadrementStatuts
{
    public const string Travail = "Travail";
    public const string Repos = "Repos";
    public const string Conge = "Conge";
    public const string Ferie = "Ferie";

    public static readonly string[] Tous = [Travail, Repos, Conge, Ferie];

    public static bool EstValide(string? statut) => statut is not null && Tous.Contains(statut);
}

/// <summary>État d'une semaine de planning d'encadrement.</summary>
public static class EncadrementPlanningStatuts
{
    public const string Brouillon = "Brouillon";
    public const string Publie = "Publie";
}

/// <summary>Horaire de l'encadrement d'un pôle, avec le minimum de personnes exigé par jour.</summary>
public class EncadrementHoraire
{
    public int Id { get; set; }

    /// <summary>Pôle (étage) auquel appartient l'horaire.</summary>
    public int FloorId { get; set; }

    public string Libelle { get; set; } = string.Empty;

    /// <summary>v204 — Activité de l'horaire (« Support technicien », « Malfaçons »…) ; vide : horaire commun à l'équipe.</summary>
    public string? Activite { get; set; }

    public TimeOnly Debut { get; set; }
    public TimeOnly Fin { get; set; }

    /// <summary>v147 — Début de la pause (affiché sous l'arrivée, comme dans le fichier Excel) ; facultatif.</summary>
    public TimeOnly? DebutPause { get; set; }

    /// <summary>Minimum de personnes sur cet horaire, du lundi au vendredi.</summary>
    public int MinSemaine { get; set; }

    /// <summary>Minimum de personnes sur cet horaire le samedi.</summary>
    public int MinSamedi { get; set; }

    public int Ordre { get; set; }
    public bool Actif { get; set; } = true;
}

/// <summary>Membre du planning d'encadrement d'un pôle, avec son groupe du samedi (1 = G1, 2 = G2).</summary>
public class EncadrementMembre
{
    public int FloorId { get; set; }
    public int UserId { get; set; }
    public int GroupeSamedi { get; set; } = 1;
    public DateTime AjouteLe { get; set; } = DateTime.UtcNow;
    public int? AjoutePar { get; set; }

    /// <summary>
    /// v116 — Horaire fixe (superviseurs) : choisi par l'Admin, repris chaque jour travaillé de la semaine,
    /// sans rotation. Null : rotation normale.
    /// </summary>
    public int? HoraireFixeId { get; set; }

    /// <summary>v147 — Samedi : <see cref="EncadrementSamedi"/> (groupe G1 / G2, tous, à tour de rôle, jamais).</summary>
    public string ModeSamedi { get; set; } = EncadrementSamedi.Groupe;

    /// <summary>
    /// v147 — Alterne chaque semaine son horaire fixe avec celui de cette personne (même planning, horaire fixe des
    /// deux côtés) : ex. Hajar ⇄ Jamal.
    /// </summary>
    public int? AlterneAvecUserId { get; set; }

    /// <summary>v204 — Activité tenue dans ce planning : la personne tourne sur les horaires de cette activité.</summary>
    public string? ActivitePlanning { get; set; }
}

/// <summary>v147 — Samedi d'un membre du planning managérial.</summary>
public static class EncadrementSamedi
{
    /// <summary>Un samedi sur deux selon son groupe G1 / G2 (règle d'avant).</summary>
    public const string Groupe = "Groupe";
    /// <summary>Tous les samedis.</summary>
    public const string Tous = "Tous";
    /// <summary>Un samedi à tour de rôle avec les autres « à tour de rôle » (tous plannings confondus) : un par samedi.</summary>
    public const string TourDeRole = "TourDeRole";
    /// <summary>Jamais le samedi (repos).</summary>
    public const string Jamais = "Jamais";

    public static readonly string[] Modes = [Groupe, Tous, TourDeRole, Jamais];

    public static string Normaliser(string? mode) =>
        Modes.FirstOrDefault(m => string.Equals(m, mode?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Groupe;
}

/// <summary>
/// v147 — Équipe managériale : un planning créé par l'Admin pour un responsable (RP et superviseur), numéroté
/// -10, -11… (0 = Encadrement, -1 = Formation, -2 = Qualité).
/// </summary>
public class EncadrementEquipe
{
    public int Numero { get; set; }
    public string Nom { get; set; } = string.Empty;
    public bool Actif { get; set; } = true;
    public DateTime CreeLe { get; set; } = DateTime.UtcNow;
    public int? CreePar { get; set; }
}

/// <summary>
/// v116 — Responsable d'un planning Formation (n° -1) ou Qualité (n° -2) : superviseur désigné par
/// l'Admin ; il génère, corrige, publie et configure ce planning.
/// </summary>
public class EncadrementGestionnaire
{
    public int FloorId { get; set; }
    public int UserId { get; set; }
    public DateTime AjouteLe { get; set; } = DateTime.UtcNow;
    public int? AjoutePar { get; set; }
}

/// <summary>Semaine de planning d'encadrement d'un pôle (lundi de la semaine).</summary>
public class EncadrementPlanning
{
    public int Id { get; set; }
    public int FloorId { get; set; }
    public DateOnly Lundi { get; set; }
    public string Statut { get; set; } = EncadrementPlanningStatuts.Brouillon;
    public DateTime? GenereLe { get; set; }
    public int? GenerePar { get; set; }
    public DateTime? PublieLe { get; set; }
    public int? PubliePar { get; set; }
}

/// <summary>Case du planning d'encadrement : une personne, un jour.</summary>
public class EncadrementAffectation
{
    public long Id { get; set; }
    public int PlanningId { get; set; }
    public int UserId { get; set; }
    public DateOnly Jour { get; set; }

    /// <summary>Horaire travaillé, quand <see cref="Statut"/> vaut « Travail ».</summary>
    public int? HoraireId { get; set; }

    public string Statut { get; set; } = EncadrementStatuts.Travail;

    /// <summary>
    /// v101 — Heures saisies à la main (horaire ajusté, ou horaire libre quand <see cref="HoraireId"/>
    /// est vide). Vides : les heures de l'horaire.
    /// </summary>
    public TimeOnly? Debut { get; set; }
    public TimeOnly? Fin { get; set; }

    /// <summary>Case corrigée à la main : une nouvelle génération ne la touche pas.</summary>
    public bool Manuel { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int? UpdatedBy { get; set; }
}
