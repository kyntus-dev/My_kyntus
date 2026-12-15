using Planning.Application.PlanningManuel;
using Xunit;
using R = Planning.Application.PlanningManuel.PlanningManuelRegles;

namespace Planning.UnitTests;

public class PlanningManuelV131Tests
{
    [Theory]
    [InlineData("9h30", "Travail", 9, 30)]
    [InlineData("09:30", "Travail", 9, 30)]
    [InlineData("10H", "Travail", 10, 0)]
    [InlineData("OFF", "Off", null, null)]
    [InlineData("", "Off", null, null)]
    [InlineData("Ferié", "Ferie", null, null)]
    [InlineData("Férié", "Ferie", null, null)]
    public void Cases_du_modele_excel(string brut, string type, int? h, int? m)
    {
        var v = R.Lire(brut);
        Assert.NotNull(v);
        Assert.Equal(type, v!.Type);
        Assert.Equal(h is null ? (TimeOnly?)null : new TimeOnly(h.Value, m!.Value), v.Arrivee);
    }

    [Fact]
    public void Journee_9h30_18h30_pause_1h_et_libelle()
    {
        // v144 : 8 h 40 de production + 1 h 20 de pause.
        Assert.Equal(new TimeOnly(19, 30), R.Fin(new TimeOnly(9, 30)));
        Assert.Equal(520, R.MinutesProduction);
        Assert.Equal("8 h 40", R.Duree(R.MinutesProduction));
        Assert.Equal("1 h 20", R.Duree(R.PauseMinutes));
        Assert.Equal("9h30", R.Libelle(new TimeOnly(9, 30)));
        Assert.Equal(new TimeOnly(13, 0), R.Pause(new TimeOnly(9, 30)));
    }

    [Fact]
    public void Dimanche_seulement_OFF_et_valeur_illisible()
    {
        var dimanche = new DateOnly(2026, 12, 6);
        Assert.NotNull(R.Controler(dimanche, R.Lire("9h30")));
        Assert.Null(R.Controler(dimanche, R.Lire("OFF")));
        Assert.NotNull(R.Controler(new DateOnly(2026, 12, 7), R.Lire("abc")));
        Assert.Equal("2026-W49", R.CodeSemaine(R.Lundi(new DateOnly(2026, 12, 3))));
    }
}

public class PlanningManuelV137Tests
{
    [Theory]
    [InlineData("Facturation", true)]
    [InlineData("Facturation Bytel", true)]
    [InlineData("Facturation  Orange", true)]
    [InlineData("facturation orange", true)]
    [InlineData("Pré-facturation", false)]
    [InlineData("FacturationX", false)]
    public void Toutes_les_unites_Facturation_forment_une_equipe(string nom, bool concerne) =>
        Assert.Equal(concerne, Planning.Infrastructure.Services.PlanningManuel.PlanningManuelEquipes.Concerne("FACTURATION", nom));
}
