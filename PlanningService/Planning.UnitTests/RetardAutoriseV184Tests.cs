using Planning.Application.Pointage;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v184 — Un retard autorisé au tableau de présence (arrivée ou retour de pause) n'est plus compté au pointage
/// (suivi, « Mon suivi », alertes) : le jour est « à l'heure » si rien d'autre n'est en retard.
/// </summary>
public class RetardAutoriseV184Tests
{
    private static readonly DateOnly Jour = new(2026, 12, 15);
    private static readonly PlanningJour Planning = new(new TimeOnly(9, 0), 60, false, false, "9h-18h");
    // Arrivée 09:20 (20 min de retard), pause 12:00 → 13:30 (30 min de trop), départ 18:00.
    private static readonly DateTime[] Badges =
    [
        Jour.ToDateTime(new TimeOnly(9, 20)), Jour.ToDateTime(new TimeOnly(12, 0)),
        Jour.ToDateTime(new TimeOnly(13, 30)), Jour.ToDateTime(new TimeOnly(18, 0)),
    ];

    private static PointageJourResult Calculer(bool arrivee, bool pause) =>
        PointageCalculator.CalculerJour(Jour, Badges, Planning, Jour.AddDays(1), 5, 0, 60, arrivee, pause);

    [Fact]
    public void Sans_autorisation_les_deux_retards_comptent()
    {
        var r = Calculer(true, true);
        Assert.Equal(20, r.RetardEntreeMinutes);
        Assert.True(r.RetardPauseMinutes > 0);
        Assert.Equal(PointageJourStatuts.Retard, r.Statut);
    }

    [Fact]
    public void Retour_de_pause_autorise_seul_l_arrivee_compte()
    {
        var r = Calculer(true, false);
        Assert.Equal(20, r.RetardEntreeMinutes);
        Assert.Equal(0, r.RetardPauseMinutes);
    }

    [Fact]
    public void Tout_autorise_le_jour_est_a_l_heure()
    {
        var r = Calculer(false, false);
        Assert.Equal(0, r.RetardTotalMinutes);
        Assert.Equal(PointageJourStatuts.AHeure, r.Statut);
    }
}
