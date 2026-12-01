using Planning.Domain.Enums;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v99 — Samedis qu'un agent travaille, selon les mêmes règles que la génération du planning :
/// <list type="bullet">
/// <item>poste hors production (encadrement, RH, IT…) ou agent sans service : aucun samedi ;</item>
/// <item>mode « tous les samedis, demi-journée » (niveau 1 par défaut) : chaque samedi, pour 0,5 ;</item>
/// <item>mode « un samedi sur deux » : les samedis de son groupe G1 / G2 (alternance continue,
/// <see cref="AlternanceSamedi"/>), pour 1 ; sans groupe attribué, aucun samedi.</item>
/// </list>
/// Sert au module Congés pour décompter un samedi seulement s'il est travaillé.
/// </summary>
public static class CalendrierSamediAgent
{
    public sealed record Resultat(string Regle, IReadOnlyList<(DateOnly Samedi, double Fraction)> Samedis);

    /// <summary>
    /// Mode du samedi effectif : choix du superviseur, sinon défaut selon le niveau
    /// (1 → tous les samedis en demi-journée ; sinon un samedi sur deux).
    /// </summary>
    public static int ModeEffectif(int? saturdayWorkMode, int level)
    {
        if (saturdayWorkMode == (int)SaturdayWorkMode.EveryHalfDay
            || saturdayWorkMode == (int)SaturdayWorkMode.AlternatingFullDay)
            return saturdayWorkMode.Value;

        return level == 1
            ? (int)SaturdayWorkMode.EveryHalfDay
            : (int)SaturdayWorkMode.AlternatingFullDay;
    }

    public static Resultat Calculer(
        string? role, int? subServiceId, int? saturdayWorkMode, int level, int? groupe, DateOnly du, DateOnly au)
    {
        if (au < du) (du, au) = (au, du);
        if (subServiceId is null || PostesProduction.EstHorsProduction(role))
            return new("aucun samedi (poste hors production ou sans service)", []);

        var samedis = new List<DateOnly>();
        var d = du;
        while (d.DayOfWeek != DayOfWeek.Saturday) d = d.AddDays(1);
        for (; d <= au; d = d.AddDays(7)) samedis.Add(d);

        if (ModeEffectif(saturdayWorkMode, level) == (int)SaturdayWorkMode.EveryHalfDay)
            return new("tous les samedis, demi-journée", samedis.Select(s => (s, 0.5)).ToList());

        if (groupe is not (1 or 2))
            return new("un samedi sur deux, groupe non attribué : aucun samedi", []);

        return new($"un samedi sur deux, groupe G{groupe}",
            samedis.Where(s => AlternanceSamedi.GroupePourSemaine(s) == groupe).Select(s => (s, 1.0)).ToList());
    }
}
