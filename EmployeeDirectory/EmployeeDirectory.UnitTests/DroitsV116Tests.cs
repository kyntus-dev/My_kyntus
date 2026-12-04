using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Infrastructure.Persistence;
using EmployeeDirectory.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EmployeeDirectory.UnitTests;

/// <summary>v116 — Planning managérial : RH en consultation, CP et superviseurs corrigent, Admin configure (une seule fois).</summary>
public class DroitsV116Tests
{
    private static IamPermission Ligne(string role, string action, string scope, bool ok = true) =>
        new() { Id = Guid.NewGuid(), Role = role, Action = action, Scope = scope, IsAllowed = ok };

    [Fact]
    public async Task Droits_du_planning_managerial_alignes_une_seule_fois()
    {
        var db = new DirectoryDbContext(new DbContextOptionsBuilder<DirectoryDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.IamPermissions.AddRange(
            Ligne("RH", "planning-encadrement.View", "Global"),
            Ligne("RH", "planning-encadrement.Act", "Global"),
            Ligne("RH", "planning-encadrement.Configure", "Global"),
            Ligne("RP", "planning-encadrement.Act", "Pole"),
            Ligne("RP", "planning-encadrement.Configure", "Pole"),
            Ligne("Superviseur", "planning-encadrement.View", "Cellule"));
        await db.SaveChangesAsync();

        var svc = new DirectoryIamAdminService(db);
        await svc.AjusterPlanningManagerialAsync();

        bool Ok(string role, string action) => db.IamPermissions.Any(p => p.Role == role && p.Action == action && p.IsAllowed);
        Assert.True(Ok("RH", "planning-encadrement.View"));
        Assert.False(Ok("RH", "planning-encadrement.Act"));
        Assert.False(Ok("RH", "planning-encadrement.Configure"));
        Assert.True(Ok("RP", "planning-encadrement.Act"));
        Assert.False(Ok("RP", "planning-encadrement.Configure"));
        Assert.True(Ok("Superviseur", "planning-encadrement.Act"));

        // Réglage ultérieur de l'Admin : jamais réécrit.
        db.IamPermissions.Single(p => p.Role == "RP" && p.Action == "planning-encadrement.Configure").IsAllowed = true;
        await db.SaveChangesAsync();
        await svc.AjusterPlanningManagerialAsync();
        Assert.True(Ok("RP", "planning-encadrement.Configure"));
        Assert.Equal(1, db.IamPermissions.Count(p => p.Role == "Superviseur" && p.Action == "planning-encadrement.Act"));
    }
}
