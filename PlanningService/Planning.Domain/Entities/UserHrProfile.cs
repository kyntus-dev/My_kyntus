namespace Planning.Domain.Entities;

/// <summary>Projection locale du profil RH canonique (Directory).</summary>
public class UserHrProfile
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid? ChefDeProjetId { get; set; }
    public Guid? SuperviseurId { get; set; }
    public Guid? ReferentTechniqueId { get; set; }
    /// <summary>v126 — Responsables ajoutés au principal (JSON : chefsDeProjet, superviseurs, referentsTechniques).</summary>
    public string? ResponsablesSupplementaires { get; set; }

    public DateOnly? DateNaissance { get; set; }
    public string? VilleNaissance { get; set; }
    public string? Nationalite { get; set; }
    public string? NumeroCarteAutoentrepreneur { get; set; }
    public string? Sexe { get; set; }
    public string? SituationFamiliale { get; set; }
    public int? NombreEnfants { get; set; }
    public string? Cin { get; set; }
    public string? Adresse { get; set; }
    /// <summary>Email personnel (hors compte / login).</summary>
    public string? EmailPersonnel { get; set; }
    public string? Telephone1 { get; set; }
    public string? TelephoneUrgence { get; set; }
    public string? RelationUrgence { get; set; }
    public string? Rib { get; set; }
    public string? ImmatriculationInterne { get; set; }
    public string? ImmatriculationCnss { get; set; }
    public DateOnly? DateEntree { get; set; }
    public DateOnly? DateEmbauche { get; set; }
    public DateOnly? DateAnciennete { get; set; }
    public DateOnly? DateSortie { get; set; }
    public DateOnly? DateEvolutionPoste { get; set; }
    public string? AncienPoste { get; set; }
    /// <summary>v63 : intitulé du poste (« Nomination de poste » du fichier RH de référence).</summary>
    public string? Poste { get; set; }
    /// <summary>v63 : type de contrat tel qu'écrit dans le fichier RH (CDI, CDD, CI-Anapec, CDD-CDI…).</summary>
    public string? TypeContrat { get; set; }
    /// <summary>v63 : boîte d'archivage du dossier papier (« N° BOX »).</summary>
    public string? NumeroBox { get; set; }
    /// <summary>
    /// v64 : « SALARIE » ou « SOUS_TRAITANT » (voir <see cref="TypesEmploye"/>). null sur une fiche antérieure :
    /// le type est alors déduit de la carte d'auto-entrepreneur.
    /// </summary>
    public string? TypeEmploye { get; set; }
    /// <summary>v64 : N° de carte d'immatriculation (pièce d'identité des résidents étrangers).</summary>
    public string? CarteImmatriculation { get; set; }
    /// <summary>v64 : N° de passeport.</summary>
    public string? NumeroPasseport { get; set; }
    public string? AncienService { get; set; }
    public string? NiveauScolaire { get; set; }
    public string? IntitulesEtudes { get; set; }
    public bool EnFormation { get; set; }
    /// <summary>
    /// v48 : « contractuel » (formation prévue au contrat) ou « non-contractuel ».
    /// null tant que rien n'a été choisi (fiches antérieures à la v48).
    /// </summary>
    public string? TypeFormation { get; set; }
    public DateOnly? DateDebutFormation { get; set; }
    public DateOnly? DateFinFormationPrevue { get; set; }
    /// <summary>
    /// v30 : jour où la case « En formation » a été décochée (ou l'agent affecté à un service de
    /// production). L'agent est en production à partir de ce jour ; null tant qu'il est en formation.
    /// </summary>
    public DateOnly? FormationTermineeLe { get; set; }
    /// <summary>
    /// v202 : date d'intégration en production saisie à la main (Admin / RH), pour un agent dont la formation est
    /// terminée. Elle remplace la date automatique (jour où la case a été décochée) ; null : date automatique.
    /// </summary>
    public DateOnly? DateIntegrationProduction { get; set; }
    public int? NiveauExpertiseMetier { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// v30 : change la case « En formation » en gardant la date d'intégration en production :
    /// décochée → intégration le jour donné ; recochée → la formation reprend (date effacée).
    /// </summary>
    public void ChangerEnFormation(bool enFormation, DateOnly aujourdhui)
    {
        if (EnFormation && !enFormation)
            FormationTermineeLe = aujourdhui;
        else if (!EnFormation && enFormation)
        {
            FormationTermineeLe = null;
            DateIntegrationProduction = null;
        }
        EnFormation = enFormation;
    }

    /// <summary>
    /// v30 : dernier jour de formation. Case cochée : null (la formation continue, même au-delà de
    /// la date prévue, puisqu'elle peut être prolongée). Case décochée : la veille de l'intégration,
    /// ou la date de fin saisie si elle est antérieure.
    /// </summary>
    public DateOnly? FinFormationEffective()
    {
        if (EnFormation) return null;
        // v202 : la date saisie à la main prime.
        return DateIntegrationProduction is DateOnly integration ? integration.AddDays(-1) : FinFormationAutomatique();
    }

    /// <summary>v202 : dernier jour de formation d'après la case décochée et la fin prévue (sans la saisie à la main).</summary>
    public DateOnly? FinFormationAutomatique()
    {
        if (EnFormation) return null;
        var veille = FormationTermineeLe?.AddDays(-1);
        if (DateFinFormationPrevue is DateOnly fin && (veille is null || fin < veille.Value)) return fin;
        return veille;
    }

    /// <summary>v30 : le jour donné est-il un jour de formation (hors paie) ?</summary>
    public bool EstEnFormationLe(DateOnly jour)
    {
        if ((DateDebutFormation ?? DateEntree) is DateOnly debut && jour < debut) return false;
        if (EnFormation) return true;
        // Formation terminée : jusqu'à son dernier jour, s'il est connu.
        return FinFormationEffective() is DateOnly fin && jour <= fin;
    }
}
