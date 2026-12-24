using Planning.Application.PlanningManuel;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v196 — « Envoyer par e-mail » du planning saisi à la main : semaines du mois non terminées.</summary>
public class PlanningManuelEnvoiV196Tests
{
    private static readonly DateOnly Du = new(2026, 12, 1);
    private static readonly DateOnly Au = new(2026, 12, 31);

    [Theory]
    [InlineData("2026-12-21", "2026-12-24", true)]   // semaine en cours
    [InlineData("2026-12-28", "2026-12-24", true)]   // semaine suivante, à cheval sur janvier
    [InlineData("2026-12-14", "2026-12-24", false)]  // semaine terminée : jamais renvoyée
    [InlineData("2026-11-30", "2026-11-25", true)]   // semaine à cheval sur novembre, pas encore terminée
    [InlineData("2027-01-04", "2026-12-24", false)]  // hors du mois affiché
    [InlineData("2026-11-23", "2026-11-20", false)]  // se termine avant le mois affiché
    public void Semaine_a_envoyer(string lundi, string aujourdhui, bool attendu) =>
        Assert.Equal(attendu, PlanningManuelRegles.SemaineAEnvoyer(DateOnly.Parse(lundi), Du, Au, DateOnly.Parse(aujourdhui)));
}
