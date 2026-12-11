using Planning.Domain.Entities;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v150 — Demandes exceptionnelles : le superviseur et le RP (chef de projet) valident définitivement, sans
/// attendre RH ; le référent technique transmet toujours à RH.
/// </summary>
public class ExceptionnellesV150Tests
{
    private static User U(string role) => new() { Role = new Role { Name = role } };

    [Theory]
    [InlineData("Superviseur", true)]
    [InlineData("Manager", true)]
    [InlineData("Chef de projet", true)]
    [InlineData("RP", true)]
    [InlineData("Admin", true)]
    [InlineData("Référent technique", false)]
    [InlineData("Coach", false)]
    [InlineData("RH", false)]
    [InlineData("Pilote", false)]
    public void Validation_definitive_sans_RH(string role, bool attendu) =>
        Assert.Equal(attendu, PlanningExceptionalRequestService.ValideSansRh(U(role)));
}
