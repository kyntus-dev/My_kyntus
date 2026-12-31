using Planning.Domain.Entities;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v202 — Date d'intégration en production saisie à la main : elle prime sur la date automatique.</summary>
public class DateIntegrationV202Tests
{
    private static UserHrProfile Forme(DateOnly decochee)
    {
        var p = new UserHrProfile { DateEntree = new DateOnly(2026, 11, 17), EnFormation = true };
        p.ChangerEnFormation(false, decochee);
        return p;
    }

    [Fact]
    public void Sans_saisie_rien_ne_change()
    {
        var p = Forme(new DateOnly(2026, 12, 11));
        Assert.Equal(new DateOnly(2026, 12, 10), p.FinFormationEffective());
        Assert.False(p.EstEnFormationLe(new DateOnly(2026, 12, 11)));
    }

    [Theory]
    [InlineData("2026-12-11")] // case décochée trop tôt
    [InlineData("2026-12-24")] // case décochée trop tard
    public void La_date_saisie_prime(string decochee)
    {
        var p = Forme(DateOnly.Parse(decochee));
        p.DateFinFormationPrevue = new DateOnly(2026, 12, 5);
        p.DateIntegrationProduction = new DateOnly(2026, 12, 17);
        Assert.True(p.EstEnFormationLe(new DateOnly(2026, 12, 16)));
        Assert.False(p.EstEnFormationLe(new DateOnly(2026, 12, 17)));

        p.ChangerEnFormation(false, new DateOnly(2026, 12, 28)); // fiche réenregistrée : date gardée
        Assert.Equal(new DateOnly(2026, 12, 16), p.FinFormationEffective());
    }

    [Fact]
    public void Formation_reprise_efface_la_date()
    {
        var p = Forme(new DateOnly(2026, 12, 11));
        p.DateIntegrationProduction = new DateOnly(2026, 12, 17);
        p.ChangerEnFormation(true, new DateOnly(2026, 12, 28));
        Assert.Null(p.DateIntegrationProduction);
        Assert.Null(p.FinFormationEffective());
    }
}
