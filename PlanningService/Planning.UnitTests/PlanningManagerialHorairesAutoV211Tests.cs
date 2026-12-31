using Planning.Domain.Entities;
using Planning.Infrastructure.Services.Encadrement;
using Xunit;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.UnitTests;

/// <summary>v211 — Planning managérial par activité : après génération, une heure pour chacun, jamais « présent » seul.</summary>
public class PlanningManagerialHorairesAutoV211Tests
{
    private static readonly DateOnly Lundi = new(2027, 1, 4);
    private const string Rdv = "Gestion des RDV & Réclamations (Tickets qualité)";
    private static readonly string[] Bytel = ["Support technicien", "Malfaçons", Rdv, "Superviseurs"];

    private static G.Horaire H(int id, int debut, int min, string activite) =>
        new(id, new TimeOnly(debut, 0), new TimeOnly(debut + 9, 0), min, 0, id, activite);

    private static readonly G.Horaire[] Horaires =
        [H(1, 8, 2, "Support technicien"), H(2, 9, 1, "Support technicien"), H(3, 11, 1, "Support technicien"), H(4, 8, 1, "Malfaçons"), H(5, 11, 1, "Malfaçons")];

    [Theory]
    [InlineData("Référent technique", "Support technicien", "Support technicien")]
    [InlineData("Référent technique", "MALFACONS", "Malfaçons")]
    [InlineData("Référent technique", "Gestion des RDV", Rdv)]
    [InlineData("Référent technique", "Réclamations (Tickets qualité)", Rdv)]
    [InlineData("Superviseur", "Technicien", "Superviseurs")]
    [InlineData("Superviseur", "Tickets Co", "Superviseurs")]
    [InlineData("Référent technique", "Tickets Co", null)]
    [InlineData("Référent technique", null, null)]
    public void Activite_deduite_de_la_cellule(string role, string? cellule, string? attendue) =>
        Assert.Equal(attendue, EncadrementRegles.ActiviteDeduite(role, cellule, Bytel));

    [Fact]
    public void Superviseur_sans_activite_superviseurs_prend_sa_cellule() =>
        Assert.Equal("Support technicien", EncadrementRegles.ActiviteDeduite("Superviseur", "Technicien", ["Malfaçons", "Support technicien"]));

    [Fact]
    public void Aucune_personne_presente_sans_horaire()
    {
        var gens = new List<G.Membre>
        {
            new(1, 1, Activite: "Support technicien"), new(2, 2, Activite: "Support technicien"), new(3, 1, Activite: "Malfaçons"),
            new(4, 2), new(5, 1, Activite: "Activité retirée"),
        };
        var r = G.GenererParActivite(Lundi, gens, Horaires, new HashSet<(int, DateOnly)>(), [], []);
        Assert.Equal(5 * 6, r.Cases.Count);
        Assert.DoesNotContain(r.Cases, c => c.Statut == EncadrementStatuts.Travail && c.HoraireId is null);
        // Sans activité : rotation sur les trois heures d'arrivée, sans répéter la veille.
        foreach (var u in new[] { 4, 5 })
        {
            var semaine = r.Cases.Where(c => c.UserId == u && c.Jour < Lundi.AddDays(5)).OrderBy(c => c.Jour).Select(c => c.HoraireId).ToList();
            Assert.Equal(3, semaine.Distinct().Count());
            for (var i = 1; i < semaine.Count; i++) Assert.NotEqual(semaine[i - 1], semaine[i]);
        }
    }

    [Fact]
    public void Une_personne_sans_activite_ne_cache_pas_un_minimum_manquant()
    {
        var avec = G.GenererParActivite(Lundi, [new G.Membre(1, 1, Activite: "Malfaçons"), new G.Membre(4, 2)], Horaires, new HashSet<(int, DateOnly)>(), [], []);
        Assert.Contains(avec.Alertes, a => a.Jour == Lundi && a.HoraireId == 1 && a.Effectif == 0);
    }

    [Fact]
    public void Conges_repos_et_cases_a_la_main_gardes()
    {
        var r = G.GenererParActivite(Lundi, [new G.Membre(4, 2)], Horaires, new HashSet<(int, DateOnly)> { (4, Lundi) },
            [new G.CaseFigee(4, Lundi.AddDays(1), 5, EncadrementStatuts.Travail)], []);
        Assert.Equal(EncadrementStatuts.Conge, r.Cases.Single(c => c.Jour == Lundi).Statut);
        var mardi = r.Cases.Single(c => c.Jour == Lundi.AddDays(1));
        Assert.Equal(5, mardi.HoraireId);
        Assert.True(mardi.Manuel);
    }
}
