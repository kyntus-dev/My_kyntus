namespace Conge.Domain.Entities;

/// <summary>
/// v105 — Compteur cumulé des congés annuels : 1,5 jour acquis par mois complet depuis la date
/// d'ancienneté (2 jours pour un mineur), plus le bonus d'ancienneté de 1,5 jour par an et par tranche
/// de 5 ans (acquis lui aussi mois par mois), sans remise à zéro au 1er janvier : 1 an = 18 j,
/// 1 an et 1 mois = 19,5 j, 1 an et 2 mois = 21 j…
/// <para>
/// Le compteur part de la date d'ancienneté, au plus tôt du début de l'historique repris de l'API HTEL
/// (<c>debutHistorique</c>) : avant cette date, l'application ne connaît pas les congés pris, la période
/// est donc considérée comme soldée. Restant = acquis − congés annuels pris depuis ce départ.
/// </para>
/// </summary>
public static class CompteurConges
{
    /// <summary>Plafond mensuel (30 jours par an).</summary>
    public const double PlafondMensuel = PolitiqueConge.JoursMaximumAnnuel / 12.0;

    /// <summary>
    /// Point de départ du compteur : la date d'ancienneté de la fiche.
    /// v187 — Toujours la date d'ancienneté (plus de report au début de l'historique HTEL).
    /// </summary>
    public static DateOnly Depart(DateOnly anciennete, DateOnly debutHistorique) => anciennete;

    /// <summary>
    /// v107 — Début effectif du compteur : la date fixée (reprise HTEL ou RH), reculée au plus tard au
    /// 1er janvier de l'année précédente (cumul sur deux années consécutives). Ainsi un agent arrivé
    /// l'an dernier cumule depuis sa date d'ancienneté même si seul l'historique de cette année est repris
    /// (ex. ancienneté 10/08/2025 → 22,5 j au 01/12/2026, et non 16,5 j depuis le 01/01/2026).
    /// </summary>
    public static DateOnly DebutEffectif(DateOnly debutFixe, DateOnly aujourdhui)
    {
        var fenetre = new DateOnly(aujourdhui.Year - 1, 1, 1);
        return debutFixe < fenetre ? debutFixe : fenetre;
    }

    /// <summary>Mois complets écoulés de <paramref name="debut"/> à <paramref name="fin"/> (fin de mois gérée).</summary>
    public static int MoisComplets(DateOnly debut, DateOnly fin)
    {
        if (fin <= debut) return 0;
        var n = (fin.Year - debut.Year) * 12 + fin.Month - debut.Month + 1;
        while (n > 0 && debut.AddMonths(n) > fin) n--;
        return n;
    }

    /// <summary>
    /// v186 — Part d'un congé prise AVANT le départ du compteur (période soldée), au prorata des jours
    /// calendaires : tout le congé s'il finit avant, une partie s'il chevauche, rien s'il commence après.
    /// </summary>
    public static double PartAvantDepart(DateOnly debut, DateOnly fin, double jours, DateOnly depart)
    {
        if (jours <= 0 || debut >= depart) return 0;
        if (fin < depart) return jours;
        var total = fin.DayNumber - debut.DayNumber + 1;
        return Math.Round(jours * (depart.DayNumber - debut.DayNumber) / (double)total, 2);
    }

    /// <summary>Années complètes d'ancienneté à une date.</summary>
    public static int AnneesCompletes(DateOnly anciennete, DateOnly date)
    {
        var a = date.Year - anciennete.Year;
        if (anciennete.AddYears(a) > date) a--;
        return Math.Max(0, a);
    }

    /// <summary>Jours acquis du départ du compteur jusqu'à <paramref name="aujourdhui"/>.</summary>
    public static double Acquis(DateOnly anciennete, DateOnly debutHistorique, DateOnly aujourdhui, bool estMineur)
    {
        var depart = Depart(anciennete, debutHistorique);
        var mois = MoisComplets(depart, aujourdhui);
        var base_ = estMineur ? PolitiqueConge.JoursParMoisMineur : PolitiqueConge.JoursParMoisAdulte;
        double total = 0;
        for (var k = 1; k <= mois; k++)
        {
            var tranches = AnneesCompletes(anciennete, depart.AddMonths(k)) / 5;
            // v187 : pas de plafond — le bonus d'ancienneté s'ajoute sans limite.
            total += base_ + tranches * PolitiqueConge.JoursBonusAnciennetePar5Ans / 12.0;
        }
        return Math.Round(total, 2, MidpointRounding.AwayFromZero);
    }
}
