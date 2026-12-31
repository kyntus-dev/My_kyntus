using Conge.Domain.Entities;
using Xunit;

namespace Conge.UnitTests;

/// <summary>v187 — Pas de plafond : le bonus d'ancienneté (1,5 j par tranche de 5 ans) s'ajoute sans limite.</summary>
public class SansPlafondV187Tests
{
    [Fact]
    public void Droit_annuel_sans_plafond_de_30_jours()
    {
        Assert.Equal(30, PolitiqueConge.CalculerSoldeAnnuel(40, false));    // 18 + 8 × 1,5
        Assert.Equal(31.5, PolitiqueConge.CalculerSoldeAnnuel(45, false));  // 18 + 9 × 1,5 (plafonné à 30 avant)
        Assert.Equal(37.5, PolitiqueConge.CalculerSoldeAnnuel(45, true));   // mineur : 24 + 9 × 1,5
    }

    [Fact]
    public void Acquis_mensuel_sans_plafond()
    {
        // Ancienneté de 45 ans : 1,5 + 9 × 1,5 / 12 = 2,625 j par mois, 12 mois = 31,5 j.
        var anc = new DateOnly(1980, 1, 1);
        Assert.Equal(31.5, CompteurConges.Acquis(anc, anc, new DateOnly(2026, 1, 1), false)
                           - CompteurConges.Acquis(anc, anc, new DateOnly(2025, 1, 1), false), 2);
    }
}
