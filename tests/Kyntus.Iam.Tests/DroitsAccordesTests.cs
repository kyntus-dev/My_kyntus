using System.Security.Claims;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kyntus.Iam.Tests;

/// <summary>
/// Lot 3 (v161) — Droits accordés dans « Accès par rôle » / « Accès par compte » (v152).
/// Règles protégées : un droit coché ouvre l'API correspondante ; il ne retire jamais rien ; il n'ouvre jamais
/// la gestion des droits elle-même (pas d'auto-attribution) ni les fonctions réservées au Super Admin.
/// </summary>
public class DroitsAccordesTests
{
    // ── Quelle rubrique ouvre quelle API ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("GET", "/api/planning/planning-manuel/equipes", "planning.facturation.View")]
    [InlineData("PUT", "/api/planning/planning-manuel/cases", "planning.facturation.Act")]
    [InlineData("GET", "/api/reclamation", "qualite.admin.View")]
    [InlineData("POST", "/api/newsletter/campaigns/3/publish", "communication.newsletter.Act")]
    [InlineData("GET", "/api/newsletter/campaigns", "communication.newsletter.View")]
    [InlineData("GET", "/api/planning/pointage/equipe", "pointage.equipe.View")]
    [InlineData("GET", "/api/users/export", "admin.users.View")]                 // Exporter suit Consulter
    [InlineData("GET", "/api/planning/app-guides", "aide.guides.View")]
    [InlineData("POST", "/api/planning/app-guides", "aide.guides.Configure")]
    [InlineData("POST", "/api/planning/pointage/synchroniser", "pointage.correspondances.Act")]   // v191
    [InlineData("GET", "/api/planning/pointage/etat", "pointage.correspondances.View")]           // v191
    public void Une_API_est_ouverte_par_sa_rubrique(string methode, string chemin, string cle)
        => Assert.Equal(new[] { cle }, DroitsAccordes.ClesPour(methode, chemin));

    [Theory]
    [InlineData("GET", "/api/iam/permissions")]                  // Accès par rôle
    [InlineData("PUT", "/api/iam/users/x")]                      // Accès par compte
    [InlineData("POST", "/api/roles")]                           // Rôles
    [InlineData("GET", "/api/reclamation/12")]                   // réclamation par numéro : contrôle propre
    [InlineData("GET", "/api/reclamation/historique")]
    [InlineData("GET", "/api/planning/app-guides/mine")]         // pour tous
    public void Ces_API_ne_s_ouvrent_jamais_par_un_droit_accorde(string methode, string chemin)
        => Assert.Empty(DroitsAccordes.ClesPour(methode, chemin));

    [Fact]
    public void Supprimer_un_regime_horaire_reste_reserve_au_Super_Admin()
        => Assert.DoesNotContain("pointage.regimes.Delete", DroitsAccordes.ClesPour("DELETE", "/api/planning/regimes-horaires/5"));

    [Fact]
    public void Aucun_droit_ne_donne_aucun_acces()
        => Assert.False(DroitsAccordes.Accorde(new HashSet<string>(), "GET", "/api/planning/pointage/equipe"));

    [Fact]
    public void Normaliser_retire_le_perimetre_et_le_joker()
    {
        var n = DroitsAccordes.Normaliser(new[] { "planning.facturation.View:Global", "*", "", "  ", "malforme", null! });
        Assert.Equal(new[] { "planning.facturation.View" }, n.ToArray());
    }

    // ── Gestionnaire d'autorisation : strictement additif ──────────────────────────────────────────

    [Fact]
    public async Task Role_dans_la_liste_accepte_sans_interroger_l_annuaire()
    {
        var (ok, appels) = await Essai("RH", "GET", "/api/planning/regimes-horaires", new[] { "Admin", "RH" });
        Assert.True(ok);
        Assert.Equal(0, appels);
    }

    [Fact]
    public async Task Role_hors_liste_sans_droit_refuse_comme_avant()
        => Assert.False((await Essai("Coach", "GET", "/api/planning/regimes-horaires", new[] { "Admin", "RH" })).Ok);

    [Fact]
    public async Task Role_hors_liste_avec_la_rubrique_accordee_accepte()
        => Assert.True((await Essai("Coach", "GET", "/api/planning/regimes-horaires", new[] { "Admin", "RH" }, "pointage.regimes.View")).Ok);

    [Fact]
    public async Task Acces_par_role_accorde_a_RH_reste_refuse()
        => Assert.False((await Essai("RH", "PUT", "/api/iam/permissions", new[] { "Admin" }, "admin.access.Configure")).Ok);

    // v191 — Plus de liste réservée : « Correspondance pointeuses › Modifier » ouvre la synchronisation, et
    // « Pointages de l'équipe » (plus large, donné aux encadrants) ne l'ouvre pas.
    [Fact]
    public async Task Synchronisation_des_pointeuses_par_la_rubrique_correspondances()
    {
        Assert.True((await Essai("Coach", "POST", "/api/planning/pointage/synchroniser", new[] { "Admin" }, "pointage.correspondances.Act")).Ok);
        Assert.False((await Essai("Coach", "POST", "/api/planning/pointage/synchroniser", new[] { "Admin" }, "pointage.correspondances.View")).Ok);
        Assert.False((await Essai("Superviseur", "GET", "/api/planning/pointage/etat", new[] { "Admin", "RH" }, "pointage.equipe.View")).Ok);
    }

    [Theory]
    [InlineData("GET", "formation.planification.View", true)]
    [InlineData("GET", "formation.planification.Act", true)]
    [InlineData("POST", "formation.planification.View", false)]
    [InlineData("POST", "formation.planification.Act", true)]
    [InlineData("GET", "formation.self.View", false)]
    public async Task V191_rubrique_accordee_pour_une_politique_en_code(string methode, string droit, bool attendu)
    {
        var (_, http, _) = Contexte("Formateur", methode, "/api/formations/catalog", [droit]);
        Assert.Equal(attendu, await DroitsAccordes.RubriqueAccordeeAsync(http, "formation.planification"));
    }

    // ── [RolesKyntus] : même règle ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("RH", true, null)]
    [InlineData("Coach", false, null)]
    [InlineData("Coach", true, "admin.users.View")]
    public async Task RolesKyntus_accepte_le_role_ou_la_rubrique_accordee(string role, bool attendu, string? droit)
        => Assert.Equal(attendu, await EssaiFiltre(role, "/api/users/export", droit is null ? [] : [droit]));

    // ── Outils ─────────────────────────────────────────────────────────────────────────────────────

    private sealed class Fournisseur(string[] droits) : IDroitsAccordesProvider
    {
        public int Appels { get; private set; }
        public Task<IReadOnlySet<string>> GetAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            Appels++;
            return Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(droits));
        }
    }

    private static (IServiceProvider Services, DefaultHttpContext Http, Fournisseur Fournisseur) Contexte(
        string role, string methode, string chemin, string[] droits)
    {
        var f = new Fournisseur(droits);
        var sc = new ServiceCollection();
        sc.AddLogging(); sc.AddAuthorization(); sc.AddHttpContextAccessor();
        sc.AddScoped<IAuthorizationHandler, DroitAccordeAuthorizationHandler>();
        sc.AddSingleton<IDroitsAccordesProvider>(f);
        var sp = sc.BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = sp };
        http.Request.Method = methode;
        http.Request.Path = chemin;
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Role, role), new Claim("sub", Guid.NewGuid().ToString()) }, "jwt"));
        sp.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        return (sp, http, f);
    }

    private static async Task<(bool Ok, int Appels)> Essai(string role, string methode, string chemin, string[] roles, params string[] droits)
    {
        var (sp, http, f) = Contexte(role, methode, chemin, droits);
        var r = await sp.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(http.User, http, new IAuthorizationRequirement[] { new RolesAuthorizationRequirement(roles) });
        return (r.Succeeded, f.Appels);
    }

    private static async Task<bool> EssaiFiltre(string role, string chemin, string[] droits)
    {
        var (_, http, _) = Contexte(role, "GET", chemin, droits);
        var ctx = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>());
        await new RolesKyntusAttribute("Admin", "RH").OnAuthorizationAsync(ctx);
        return ctx.Result is null;
    }
}
