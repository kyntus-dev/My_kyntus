using Planning.Infrastructure.Helpers;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// Lot 3 (v161) — Jours fériés français (planning, pointage, paie) : 11 jours par an, dont 3 calculés depuis Pâques.
/// </summary>
public class JoursFeriesV161Tests
{
    [Theory]
    [InlineData(2026, "2026-04-06", "2026-05-14", "2026-05-25")]   // Pâques : 5 avril 2026
    [InlineData(2027, "2027-03-29", "2027-05-06", "2027-05-17")]   // Pâques : 28 mars 2027
    [InlineData(2028, "2028-04-17", "2028-05-25", "2028-06-05")]   // Pâques : 16 avril 2028
    public void Feries_mobiles_calcules_depuis_Paques(int annee, string lundiPaques, string ascension, string lundiPentecote)
    {
        var feries = FrenchHolidayHelper.GetHolidays(annee);
        Assert.Contains(DateOnly.Parse(lundiPaques), feries);
        Assert.Contains(DateOnly.Parse(ascension), feries);
        Assert.Contains(DateOnly.Parse(lundiPentecote), feries);
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2027)]
    public void Onze_jours_feries_dont_les_huit_fixes(int annee)
    {
        var feries = FrenchHolidayHelper.GetHolidays(annee);
        Assert.Equal(11, feries.Count);
        foreach (var (mois, jour) in new[] { (1, 1), (5, 1), (5, 8), (7, 14), (8, 15), (11, 1), (11, 11), (12, 25) })
            Assert.Contains(new DateOnly(annee, mois, jour), feries);
    }

    [Theory]
    [InlineData("2026-01-01", "Jour de l'An")]
    [InlineData("2026-05-01", "Fête du Travail")]
    [InlineData("2026-07-14", "Fête Nationale")]
    [InlineData("2026-12-25", "Noël")]
    [InlineData("2026-04-06", "Lundi de Pâques")]
    [InlineData("2026-05-14", "Ascension")]
    [InlineData("2026-05-25", "Lundi de Pentecôte")]
    public void Nom_affiche_dans_le_planning(string date, string nom)
        => Assert.Equal(nom, FrenchHolidayHelper.GetHolidayName(DateOnly.Parse(date)));

    [Theory]
    [InlineData("2026-12-24", false)]
    [InlineData("2026-12-25", true)]
    [InlineData("2026-04-05", false)]   // dimanche de Pâques : pas férié en plus
    public void Est_ferie(string date, bool attendu)
        => Assert.Equal(attendu, FrenchHolidayHelper.IsHoliday(DateOnly.Parse(date)));
}
