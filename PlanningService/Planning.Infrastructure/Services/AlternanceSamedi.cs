using System.Globalization;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v92 — Alternance des samedis G1 / G2 sans rupture au passage d'année.
///
/// Avant : groupe = parité du numéro de semaine ISO (paire → G1, impaire → G2). Une année ISO de
/// 53 semaines (2026) enchaîne la S53 (impaire) et la S01 suivante (impaire) : le groupe G2 aurait
/// travaillé deux samedis de suite (02/01 et 09/01/2027) et G1 serait resté trois semaines sans samedi.
///
/// Maintenant : parité d'un compteur de semaines continu. Il est calé pour donner exactement le même
/// groupe que l'ancienne règle pour toutes les semaines du 04/01/2021 au 27/12/2026 (S53 incluse) :
/// rien ne change pour les plannings existants ; l'alternance continue simplement sans à-coup ensuite.
/// </summary>
public static class AlternanceSamedi
{
    /// <summary>Lundi de 2021-S01 : semaine n° 1 du compteur continu.</summary>
    private static readonly DateOnly LundiReference = new(2021, 1, 4);

    /// <summary>Numéro de semaine continu (1 pour 2021-S01, +1 chaque lundi, jamais remis à zéro).</summary>
    public static int IndexSemaine(DateOnly jourDeLaSemaine)
    {
        var lundi = LundiDe(jourDeLaSemaine);
        return (lundi.DayNumber - LundiReference.DayNumber) / 7 + 1;
    }

    /// <summary>Groupe samedi de la semaine : 1 (G1) ou 2 (G2).</summary>
    public static int GroupePourSemaine(DateOnly jourDeLaSemaine)
        => Modulo(IndexSemaine(jourDeLaSemaine), 2) == 0 ? 1 : 2;

    /// <summary>
    /// Rang d'horaire du samedi : avance d'un cran à chaque samedi travaillé (un sur deux),
    /// sans rupture en fin d'année. Toujours dans [0, nombreHoraires).
    /// </summary>
    public static int RangHoraireSamedi(int rangAgent, DateOnly jourDeLaSemaine, int nombreHoraires)
    {
        if (nombreHoraires <= 0) return 0;
        var cran = (int)Math.Floor(IndexSemaine(jourDeLaSemaine) / 2.0);
        return Modulo(rangAgent + cran, nombreHoraires);
    }

    /// <summary>Code de la semaine précédente (« 2027-W01 » → « 2026-W53 »).</summary>
    public static string SemainePrecedente(string weekCode)
    {
        var parts = weekCode.Split('-');
        var year = int.Parse(parts[0]);
        var week = int.Parse(parts[1].Replace("W", "", StringComparison.OrdinalIgnoreCase));
        var lundiPrecedent = ISOWeek.ToDateTime(year, week, System.DayOfWeek.Monday).AddDays(-7);
        return $"{ISOWeek.GetYear(lundiPrecedent)}-W{ISOWeek.GetWeekOfYear(lundiPrecedent):D2}";
    }

    private static DateOnly LundiDe(DateOnly jour)
        => jour.AddDays(-(((int)jour.DayOfWeek + 6) % 7));

    private static int Modulo(int a, int b) => ((a % b) + b) % b;
}
