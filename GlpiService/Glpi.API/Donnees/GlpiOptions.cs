namespace Glpi.API.Donnees;

/// <summary>Réglages du service (variables d'environnement Glpi__…). Aucun secret n'est envoyé au navigateur.</summary>
public sealed class GlpiOptions
{
    /// <summary>Chaîne de connexion MySQL d'un compte en LECTURE SEULE sur la base GLPI. Vide = non configuré.</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>Nom du groupe GLPI de l'équipe Support IT (validé : « Groupe IT »).</summary>
    public string GroupeSupport { get; set; } = "Groupe IT";

    /// <summary>
    /// Fréquence de relecture de GLPI, en secondes (une seule lecture pour tous les utilisateurs) : 60 par
    /// défaut, de 15 à 3600. Remplace l'ancien réglage en minutes.
    /// </summary>
    public int ActualisationSecondes { get; set; } = 60;

    /// <summary>Ancien réglage (minutes), conservé pour compatibilité ; n'est plus utilisé.</summary>
    public int ActualisationMinutes { get; set; } = 5;

    public int DelaiActualisation() => Math.Clamp(ActualisationSecondes <= 0 ? 60 : ActualisationSecondes, 15, 3600);

    /// <summary>Fuseau des dates GLPI (« aujourd'hui », « cette semaine »…).</summary>
    public string Fuseau { get; set; } = "Africa/Casablanca";

    /// <summary>
    /// GLPI enregistre-t-il ses dates en UTC (option « fuseaux horaires » de GLPI activée) ? Si oui, elles sont
    /// converties dans <see cref="Fuseau"/> à la lecture. Par défaut : dates déjà à l'heure locale.
    /// </summary>
    public bool DatesEnUtc { get; set; }

    /// <summary>Adresse web de GLPI pour le lien « ouvrir dans GLPI » (facultatif), ex. http://10.10.10.55/glpi.</summary>
    public string UrlWeb { get; set; } = string.Empty;

    /// <summary>Serveur d'envoi des alertes mail (v93d), propre à ce service : Glpi__Smtp__….</summary>
    public SmtpGlpi Smtp { get; set; } = new();

    /// <summary>Alertes mail (v93d) : Glpi__Alertes__….</summary>
    public AlertesGlpiOptions Alertes { get; set; } = new();
}
