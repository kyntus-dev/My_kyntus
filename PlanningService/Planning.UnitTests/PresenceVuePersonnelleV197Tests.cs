using Planning.Infrastructure.Services.Presence;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v197 — « Tableau de présence : sa ligne seulement » : adresses normalisées.</summary>
public class PresenceVuePersonnelleV197Tests
{
    [Theory]
    [InlineData(" Prenom.Nom@Kyntus.com ", "prenom.nom@kyntus.com")]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void Adresse_normalisee(string? brut, string attendu) =>
        Assert.Equal(attendu, PresenceVuePersonnelle.Normaliser(brut));
}
