using System.Reflection;
using Kyntus.Identity.Jwt;
using Planning.API.Controllers;

namespace PlanningService.CharacterizationTests;

/// <summary>v122 — deux actions Planning qui n'avaient aucun contrôle de rôle.</summary>
public class SecuriteV122Tests
{
    [Theory]
    [InlineData(nameof(UsersController.SetNewEmployeeStatus))]
    [InlineData(nameof(UsersController.GetManagersBySubService))]
    public void Reservees_Admin_RH_Manager(string action)
    {
        var roles = typeof(UsersController).GetMethod(action)!.GetCustomAttribute<RolesKyntusAttribute>()?.Roles.ToArray();
        Assert.Equal(new[] { "Admin", "RH", "Manager" }, roles);
    }
}
