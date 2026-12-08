using System.Reflection;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Mvc.Routing;
using Prime.API.Controllers;
using Prime.API.Securite;

namespace Prime.Tests;

/// <summary>v122 — contrôle des rôles et de l'acteur dans Prime.</summary>
public class SecuriteV122GoldenTests
{
    private static IEnumerable<MethodInfo> ActionsEcriture(Type controleur) =>
        controleur.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>()
                .Any(a => a.HttpMethods.Any(v => v is "POST" or "PUT" or "DELETE" or "PATCH")));

    private static string[] Roles(MethodInfo m) =>
        m.GetCustomAttribute<RolesKyntusAttribute>()?.Roles.ToArray() ?? [];

    [Fact]
    public void Organisation_toutes_les_ecritures_reservees_Admin_RH()
    {
        var actions = ActionsEcriture(typeof(PrimeOrgAssignmentsController)).ToList();
        Assert.Equal(21, actions.Count);
        Assert.All(actions, m => Assert.Equal(new[] { "Admin", "RH" }, Roles(m)));
    }

    [Theory]
    [InlineData(typeof(PrimeConfigController), 3)]
    [InlineData(typeof(WorkflowConfigController), 5)]
    [InlineData(typeof(GlobalPoolWorkflowAdminController), 3)]
    public void Parametrage_ecritures_reservees_Admin(Type controleur, int attendues)
    {
        var actions = ActionsEcriture(controleur).ToList();
        Assert.Equal(attendues, actions.Count);
        Assert.All(actions, m => Assert.Equal(new[] { "Admin" }, Roles(m)));
    }

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("admin", true)]
    [InlineData(" RH ", true)]
    [InlineData("Superviseur", false)]
    [InlineData("Employee", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void RolesKyntus_comparaison_insensible_a_la_casse(string? role, bool attendu) =>
        Assert.Equal(attendu, RolesKyntusAttribute.EstAutorise(role, ["Admin", "RH"]));

    [Fact]
    public void Acteur_identite_d_un_autre_remplacee_par_le_compte_connecte()
    {
        var d = ActeurPrimeFilter.Decider("id-rh", "RH", "id-moi", "Superviseur", "Superviseur", memePersonne: false);
        Assert.Equal("id-moi", d.UserId);
        Assert.Equal("Superviseur", d.Role);
    }

    [Fact]
    public void Acteur_honnete_rien_ne_change()
    {
        var d = ActeurPrimeFilter.Decider("id-moi", "Superviseur", "id-moi", "Superviseur", "Superviseur", memePersonne: true);
        Assert.Null(d.UserId);
        Assert.Null(d.Role);
    }

    [Fact]
    public void Acteur_alias_de_role_acceptes()
    {
        // L'écran envoie « Coach » ou « RP », le jeton donne « Référent technique » ou « Chef de projet ».
        Assert.Null(ActeurPrimeFilter.Decider("id-moi", "Coach", "id-moi", "Référent technique", "Coach", true).Role);
        Assert.Null(ActeurPrimeFilter.Decider("id-moi", "RP", "id-moi", "Chef de projet", "RP", true).Role);
        Assert.Null(ActeurPrimeFilter.Decider("id-moi", "Comptable", "id-moi", "Comptabilité", "Comptable", true).Role);
    }

    [Fact]
    public void Acteur_doublon_de_fiche_meme_personne_garde()
    {
        var d = ActeurPrimeFilter.Decider("id-ancien", "RH", "id-moi", "RH", "RH", memePersonne: true);
        Assert.Null(d.UserId);
        Assert.Null(d.Role);
    }

    [Fact]
    public void Acteur_identifiant_vide_rempli_avec_le_compte()
    {
        Assert.Equal("id-moi", ActeurPrimeFilter.Decider("", null, "id-moi", "RH", "RH", true).UserId);
    }

    [Fact]
    public void Acteur_types_surveilles_existent_tous()
    {
        var noms = typeof(Prime.Application.DTOs.GlobalPoolActingUserRequest).Assembly.GetTypes()
            .Select(t => t.Name).ToHashSet();
        Assert.All(ActeurPrimeFilter.TypesActeur, n => Assert.Contains(n, noms));
        foreach (var n in ActeurPrimeFilter.TypesActeur)
        {
            var t = typeof(Prime.Application.DTOs.GlobalPoolActingUserRequest).Assembly.GetTypes().First(x => x.Name == n);
            Assert.NotNull(t.GetProperty("UserId"));
            Assert.NotNull(t.GetProperty("Role"));
        }
    }
}
