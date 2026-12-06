using System.Reflection;
using Formation.API.Controllers;
using Kyntus.Identity.Jwt;

namespace Formation.CharacterizationTests;

/// <summary>v122 — formations : gestion réservée à l'équipe formation et aux RH, validation aux RH.</summary>
public class SecuriteV122GoldenTests
{
    private static string[] Roles(string action) =>
        typeof(FormationsController).GetMethod(action)!.GetCustomAttribute<RolesKyntusAttribute>()?.Roles.ToArray() ?? [];

    [Theory]
    [InlineData("Create")]
    [InlineData("Update")]
    [InlineData("Delete")]
    public void Gestion_reservee_equipe_formation_et_RH(string action) =>
        Assert.Equal(new[] { "Admin", "RH", "Formateur", "Equipe_Formation", "Equipe formation" }, Roles(action));

    [Fact]
    public void Validation_reservee_RH() =>
        Assert.Equal(new[] { "Admin", "RH" }, Roles("Valider"));

    [Fact]
    public void Lecture_inchangee() =>
        Assert.Empty(Roles("GetAll"));
}
