using Kyntus.Messaging.Contracts;
using Xunit;

namespace Planning.UnitTests;

public class PerimetreFichesV139Tests
{
    [Theory]
    [InlineData("Pilote", 0)]
    [InlineData("Qualiticien", 0)]
    [InlineData(null, 0)]
    [InlineData("Référent technique", 1)]
    [InlineData("Coach", 1)]
    [InlineData("Superviseur", 2)]
    [InlineData("Manager", 2)]
    [InlineData("Chef de projet", 3)]
    [InlineData("RP", 3)]
    [InlineData("Admin", 4)]
    [InlineData("RH", 4)]
    public void Rang_hierarchique(string? role, int rang) =>
        Assert.Equal(rang, KyntusRoleNames.RangHierarchique(role));

    [Fact]
    public void Une_fiche_n_ouvre_jamais_vers_le_haut()
    {
        // Fiche d'un chef de projet qui nomme son superviseur : le superviseur n'obtient pas le chef de projet.
        Assert.False(KyntusRoleNames.RangHierarchique("Chef de projet") < KyntusRoleNames.RangHierarchique("Superviseur"));
        // Fiche d'un agent qui nomme son superviseur : le superviseur l'obtient.
        Assert.True(KyntusRoleNames.RangHierarchique("Pilote") < KyntusRoleNames.RangHierarchique("Superviseur"));
        // Un superviseur obtient un référent technique dont la fiche le désigne.
        Assert.True(KyntusRoleNames.RangHierarchique("Référent technique") < KyntusRoleNames.RangHierarchique("Superviseur"));
    }
}
