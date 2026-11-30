namespace Glpi.API.Donnees;

/// <summary>Réglages du service (variables d'environnement Glpi__…). Aucun secret n'est envoyé au navigateur.</summary>
public sealed class GlpiOptions
{
    /// <summary>Chaîne de connexion MySQL d'un compte en LECTURE SEULE sur la base GLPI. Vide = non configuré.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>Nom du groupe GLPI de l'équipe Support IT (validé : « Groupe IT »).</summary>
    public string GroupeSupport { get; set; } = "Groupe IT";

    /// <summary>Fréquence de relecture de GLPI, en minutes (une seule lecture pour tous les utilisateurs).</summary>
    public int ActualisationMinutes { get; set; } = 5;

    /// <summary>Fuseau des dates GLPI (« aujourd'hui », « cette semaine »…).</summary>
    public string Fuseau { get; set; } = "Africa/Casablanca";

    /// <summary>
    /// GLPI enregistre-t-il ses dates en UTC (option « fuseaux horaires » de GLPI activée) ? Si oui, elles sont
    /// converties dans <see cref="Fuseau"/> à la lecture. Par défaut : dates déjà à l'heure locale.
    /// </summary>
    public bool DatesEnUtc { get; set; }

    /// <summary>Adresse web de GLPI pour le lien « ouvrir dans GLPI » (facultatif), ex. http://10.10.10.55/glpi.</summary>
    public string UrlWeb { get; set; } = string.Empty;
}
