using EmployeeDirectory.Application.Iam;
using Xunit;

namespace EmployeeDirectory.UnitTests;

/// <summary>v100 — « Planning de l'encadrement » dans « Accès par rôle » : formation et qualité comprises.</summary>
public class PlanningEncadrementCatalogV100Tests
{
    [Theory]
    [InlineData("RP")]
    [InlineData("Superviseur")]
    [InlineData("Référent technique")]
    [InlineData("Formateur")]
    [InlineData("Equipe_Formation")]
    [InlineData("Qualiticien")]
    [InlineData("RH")]
    [InlineData("Audit")]
    public void L_encadrement_voit_le_planning(string role) =>
        Assert.Contains("planning-encadrement.View", PlatformAccessCatalog.SeedRowsForRole(role).Select(r => r.Action));

    /// <summary>v116 : CP et superviseurs corrigent (les référents de leur périmètre), l'Admin configure, la RH consulte.</summary>
    [Fact]
    public void CP_et_superviseurs_corrigent_la_RH_et_les_autres_consultent()
    {
        foreach (var role in new[] { "RP", "Superviseur" })
        {
            var a = PlatformAccessCatalog.SeedRowsForRole(role).Select(r => r.Action).ToList();
            Assert.Contains("planning-encadrement.Act", a);
            Assert.DoesNotContain("planning-encadrement.Configure", a);
        }
        foreach (var role in new[] { "RH", "Référent technique", "Formateur", "Qualiticien", "Audit" })
        {
            var a = PlatformAccessCatalog.SeedRowsForRole(role).Select(r => r.Action).ToList();
            Assert.DoesNotContain("planning-encadrement.Act", a);
            Assert.DoesNotContain("planning-encadrement.Configure", a);
        }
    }

    [Theory]
    [InlineData("Pilote")]
    [InlineData("Employee")]
    [InlineData("Ingénieur")]
    [InlineData("Comptabilité")]
    public void Les_agents_n_y_ont_pas_acces(string role) =>
        Assert.DoesNotContain(PlatformAccessCatalog.SeedRowsForRole(role), r => r.Action.StartsWith("planning-encadrement."));

    [Fact]
    public void Droits_poses_sur_une_base_existante() =>
        Assert.Contains("planning-encadrement", PlatformAccessCatalog.RubriquesAjoutees);

    [Fact]
    public void Accordable_par_compte()
    {
        Assert.True(PlatformAccessCatalog.TryNormalizeGrant("formateur", "planning-encadrement.act", "Self", out var role, out var action, out _, out var err));
        Assert.Null(err);
        Assert.Equal("Formateur", role);
        Assert.Equal("planning-encadrement.Act", action);
    }
}
