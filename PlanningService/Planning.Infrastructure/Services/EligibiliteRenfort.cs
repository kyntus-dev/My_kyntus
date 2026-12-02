namespace Planning.Infrastructure.Services;

/// <summary>
/// v108 — Qui est appelé pour un renfort du samedi. Mêmes règles que la génération du planning :
/// pilotes (postes de production) actifs de la cellule, samedi compris dans leur période sous contrat,
/// pas en congé ni en absence, pas déjà au travail ce samedi. Les agents « tous les samedis en
/// demi-journée » travaillent déjà chaque samedi : ils ne sont pas appelés (règle inchangée).
/// </summary>
public static class EligibiliteRenfort
{
    public enum Motif
    {
        Eligible,
        HorsContrat,
        ChaqueSamediDemiJournee,
        Conge,
        Ferie,
        TravailleCeSamedi,
    }

    /// <summary>Ce que montre le planning de la semaine pour cet agent ce samedi.</summary>
    public enum Grille
    {
        /// <summary>Pas de samedi généré pour cette cellule, ou agent absent du planning de la semaine.</summary>
        PasDeGrille,
        Travaille,
        Conge,
        Ferie,
        /// <summary>Présent dans le planning de la semaine sans horaire ce samedi (la génération ne crée pas de ligne pour un samedi OFF).</summary>
        Off,
    }

    public static Motif Evaluer(bool couvertParContrat, bool chaqueSamediDemiJournee, bool enConge, Grille grille, bool rotationTravaille)
    {
        if (!couvertParContrat) return Motif.HorsContrat;
        if (chaqueSamediDemiJournee) return Motif.ChaqueSamediDemiJournee;
        if (enConge) return Motif.Conge;
        return grille switch
        {
            Grille.Travaille => Motif.TravailleCeSamedi,
            Grille.Conge => Motif.Conge,
            Grille.Ferie => Motif.Ferie,
            Grille.Off => Motif.Eligible,
            _ => rotationTravaille ? Motif.TravailleCeSamedi : Motif.Eligible,
        };
    }

    /// <summary>Lignes du planning de l'agent ce samedi → état de la grille.</summary>
    public static Grille LireGrille(bool samediGenere, bool presentDansLaSemaine, IEnumerable<(bool AvecHoraire, bool Conge, bool Ferie)> lignesSamedi)
    {
        if (!samediGenere) return Grille.PasDeGrille;
        var lignes = lignesSamedi.ToList();
        if (lignes.Any(l => l.AvecHoraire)) return Grille.Travaille;
        if (lignes.Any(l => l.Conge)) return Grille.Conge;
        if (lignes.Any(l => l.Ferie)) return Grille.Ferie;
        if (lignes.Count > 0 || presentDansLaSemaine) return Grille.Off;
        return Grille.PasDeGrille;
    }

    /// <summary>Message quand personne ne peut être appelé : le décompte dit pourquoi.</summary>
    public static string MessageAucun(DateOnly samedi, IReadOnlyCollection<Motif> motifs)
    {
        if (motifs.Count == 0)
            return $"Aucun pilote n'est rattaché à cette cellule dans le Planning : personne à appeler pour le samedi {samedi:dd/MM}.";
        var parties = new List<string>();
        void Ajouter(Motif m, string un, string plusieurs)
        {
            var n = motifs.Count(x => x == m);
            if (n > 0) parties.Add($"{n} {(n == 1 ? un : plusieurs)}");
        }
        Ajouter(Motif.TravailleCeSamedi, "travaille déjà ce samedi", "travaillent déjà ce samedi");
        Ajouter(Motif.ChaqueSamediDemiJournee, "travaille tous les samedis en demi-journée", "travaillent tous les samedis en demi-journée");
        Ajouter(Motif.Conge, "est en congé ou absent", "sont en congé ou absents");
        Ajouter(Motif.Ferie, "a ce samedi férié", "ont ce samedi férié");
        Ajouter(Motif.HorsContrat, "est hors période de contrat", "sont hors période de contrat");
        return $"Aucun pilote OFF ce samedi {samedi:dd/MM} dans cette cellule ({motifs.Count} pilote{(motifs.Count > 1 ? "s" : "")}) : {string.Join(", ", parties)}.";
    }
}
