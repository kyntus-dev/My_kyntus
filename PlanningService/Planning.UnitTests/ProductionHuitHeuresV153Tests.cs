using Planning.Application.Pointage;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v153 — Une journée prévue à 8 h de travail attend 7 h 40 de production.</summary>
public class ProductionHuitHeuresV153Tests
{
    private static readonly DateOnly Jour = new(2026, 12, 14);
    private static DateTime T(int h, int m) => Jour.ToDateTime(new TimeOnly(h, m));
    private static PlanningJour Planning(int? production) =>
        new(new TimeOnly(9, 0), 60, false, false, "9h", production, PlanningSources.Publie);

    [Fact]
    public void Huit_heures_prevues_attendent_sept_heures_quarante()
    {
        var r = PointageCalculator.CalculerJour(Jour, [T(9, 0), T(12, 0), T(13, 0), T(17, 43)], Planning(480), Jour.AddDays(1));
        Assert.Equal(460, r.ProductionPrevueMinutes);
        Assert.Equal(463, r.ProductionMinutes);
        Assert.Equal(3, r.EcartProductionMinutes);
    }

    [Theory]
    [InlineData(460)]
    [InlineData(520)]
    [InlineData(360)]
    public void Les_autres_durees_ne_changent_pas(int production) =>
        Assert.Equal(production, PointageCalculator.CalculerJour(Jour, [], Planning(production), Jour.AddDays(1)).ProductionPrevueMinutes);

    [Fact]
    public void Une_recuperation_de_huit_heures_deduit_sept_heures_quarante()
    {
        var recup = new PlanningJour(null, 60, false, false, "Récup", 0, PlanningSources.PlanningIt, Planifie: false, RecupMinutes: 480);
        Assert.Equal(460, PointageCalculator.CalculerJour(Jour, [], recup, Jour.AddDays(1)).RecupMinutes);
    }
}
