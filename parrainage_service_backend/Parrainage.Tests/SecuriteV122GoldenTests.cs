using System.Reflection;
using Parrainage.API.Controllers;
using Parrainage.API.Securite;

namespace ParrainageBackend.Tests;

/// <summary>v122 — règles, configuration et changement de statut : RH et Admin, comme le circuit RH.</summary>
public class SecuriteV122GoldenTests
{
    [Theory]
    [InlineData(typeof(RulesController), "Upsert")]
    [InlineData(typeof(RulesController), "Delete")]
    [InlineData(typeof(ConfigController), "Update")]
    [InlineData(typeof(ReferralsController), "ChangeStatus")]
    public void Reservees_RH(Type controleur, string action) =>
        Assert.NotNull(controleur.GetMethod(action)!.GetCustomAttribute<RhParrainageAttribute>());

    [Theory]
    [InlineData(typeof(RulesController), "List")]
    [InlineData(typeof(ConfigController), "Get")]
    public void Lectures_inchangees(Type controleur, string action) =>
        Assert.Null(controleur.GetMethod(action)!.GetCustomAttribute<RhParrainageAttribute>());
}
