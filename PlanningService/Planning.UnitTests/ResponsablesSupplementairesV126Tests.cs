using Planning.Domain.Entities;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v126 — Même format que l'annuaire : {"chefsDeProjet":[…],"superviseurs":[…],"referentsTechniques":[…]}.</summary>
public class ResponsablesSupplementairesV126Tests
{
    [Fact]
    public void Format_identique_a_l_annuaire()
    {
        var a = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var json = ResponsablesSupplementaires.Depuis([a], null, null).EnJson();
        Assert.Equal("{\"chefsDeProjet\":[\"11111111-1111-1111-1111-111111111111\"],\"superviseurs\":[],\"referentsTechniques\":[]}", json);
        Assert.True(ResponsablesSupplementaires.Lire(json).Contient(a));
    }
}
