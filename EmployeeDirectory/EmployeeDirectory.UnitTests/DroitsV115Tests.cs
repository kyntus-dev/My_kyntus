using EmployeeDirectory.Application.Iam;
using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Infrastructure.Persistence;
using EmployeeDirectory.Infrastructure.Services;
using Kyntus.Iam;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EmployeeDirectory.UnitTests;

/// <summary>
/// v115 — « Supprimer les régimes horaires » réservé au Super Admin ; « Mes renforts samedi » et
/// « Renforts samedi » fusionnés en une seule rubrique (Consulter = répondre, Modifier = traiter).
/// </summary>
public class DroitsV115Tests
{
    private static DirectoryDbContext Base() => new(new DbContextOptionsBuilder<DirectoryDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static IamPermission Ligne(string role, string action, string scope, bool ok = true) =>
        new() { Id = Guid.NewGuid(), Role = role, Action = action, Scope = scope, IsAllowed = ok };

    [Fact]
    public void Supprimer_les_regimes_n_est_reglable_pour_aucun_administrateur()
    {
        Assert.False(AdminRestrictionRules.EstReglable("pointage.regimes", "Delete"));
        Assert.True(AdminRestrictionRules.EstReglable("pointage.regimes", "Configure"));
        Assert.DoesNotContain("pointage.regimes.Delete", AdminAccessCatalog.AllActions);
        Assert.False(AdminAccessCatalog.IsKnownAction("pointage.regimes.Delete"));
        Assert.Contains("pointage.regimes.View", AdminAccessCatalog.AllActions);
    }

    [Fact]
    public void Une_seule_rubrique_renforts_samedi()
    {
        var renforts = PlatformAccessCatalog.Screens.Where(s => s.Label.Contains("enforts", StringComparison.Ordinal)).ToList();
        Assert.Single(renforts);
        Assert.Equal("planning.reinforcement", renforts[0].Id);
        Assert.Contains("Pilote", renforts[0].View);
        Assert.DoesNotContain("Pilote", renforts[0].Act);
        Assert.Contains("Superviseur", renforts[0].Act);
        Assert.Contains("planning.renforts-self", PlatformAccessCatalog.RubriquesRetirees);
    }

    [Fact]
    public async Task La_fusion_reporte_les_droits_et_garde_les_reglages_existants()
    {
        var db = Base();
        db.IamPermissions.AddRange(
            Ligne("Pilote", "planning.renforts-self.View", "Self"),
            Ligne("Superviseur", "planning.renforts-self.View", "Cellule"),
            Ligne("Superviseur", "planning.reinforcement.View", "Cellule"),
            Ligne("Superviseur", "planning.reinforcement.Act", "Cellule"),
            // Ancien refus « Renforts samedi » sur Pilote : la réception l'emporte (Consulter = répondre).
            Ligne("Pilote", "planning.reinforcement.View", "Self", ok: false),
            // Employee : aucune ligne → droit par défaut ; Audit : réglage gardé tel quel.
            Ligne("Audit", "planning.renforts-self.View", "Global", ok: false));
        var compte = Guid.NewGuid();
        db.IamUserPermissions.Add(new IamUserPermission { Id = Guid.NewGuid(), SubjectId = compte, Action = "planning.renforts-self.View", IsAllowed = false });
        await db.SaveChangesAsync();

        var svc = new DirectoryIamAdminService(db);
        await svc.FusionnerRubriquesAsync();
        await svc.SupprimerRubriquesRetireesAsync();
        await svc.FusionnerRubriquesAsync();

        Assert.False(await db.IamPermissions.AnyAsync(p => p.Action.StartsWith("planning.renforts-self.")));
        Assert.True(await db.IamPermissions.AnyAsync(p => p.Role == "Pilote" && p.Action == "planning.reinforcement.View" && p.Scope == "Self" && p.IsAllowed));
        Assert.Equal(1, await db.IamPermissions.CountAsync(p => p.Role == "Superviseur" && p.Action == "planning.reinforcement.View"));
        Assert.True(await db.IamPermissions.AnyAsync(p => p.Role == "Superviseur" && p.Action == "planning.reinforcement.Act" && p.IsAllowed));
        Assert.True(await db.IamPermissions.AnyAsync(p => p.Role == "Employee" && p.Action == "planning.reinforcement.View" && p.IsAllowed));
        Assert.False(await db.IamPermissions.AnyAsync(p => p.Role == "Audit" && p.Action == "planning.reinforcement.View"));
        Assert.False(await db.IamPermissions.AnyAsync(p => p.Role == "Pilote" && p.Action == "planning.reinforcement.Act"));
        var exception = await db.IamUserPermissions.SingleAsync(p => p.SubjectId == compte);
        Assert.Equal("planning.reinforcement.View", exception.Action);
        Assert.False(exception.IsAllowed);
    }
}
