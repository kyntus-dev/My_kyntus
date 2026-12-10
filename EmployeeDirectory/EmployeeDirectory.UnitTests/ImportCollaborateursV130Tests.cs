using EmployeeDirectory.Application.Org;
using EmployeeDirectory.Infrastructure.Services;
using Xunit;
using static EmployeeDirectory.Application.Org.ImportCollaborateurs;

namespace EmployeeDirectory.UnitTests;

public class ImportCollaborateursV130Tests
{
    private static readonly Guid Orange = Guid.NewGuid();
    private static readonly Guid Sfr = Guid.NewGuid();

    private static Agent A(string nom, string prenom, string role, string? pole = null, string? cellule = null, string? service = null) =>
        new(Guid.NewGuid(), nom, prenom, role, true, Orange, pole, cellule, service, null, null, null);

    [Theory]
    [InlineData("Ticekts Co", "Tickets Co")]
    [InlineData("Pilotage d'acitivité", "Pilotage d'activité")]
    [InlineData("BtoB", "BtoB")]
    public void Fautes_evidentes_corrigees_sinon_nom_du_fichier(string fichier, string attendu) =>
        Assert.Equal(attendu, CorrigerFautes(fichier));

    [Theory]
    [InlineData("Controleur de qualité", "Qualiticien")]
    [InlineData("Formateur", "Formateur")]
    [InlineData("Pilote", "Pilote")]
    [InlineData("Chef de projet", "Chef de projet")]
    [InlineData("Stagiaire", null)]
    public void Fonction_vers_role(string fonction, string? role) => Assert.Equal(role, RoleDeFonction(fonction));

    [Fact]
    public void Responsables_separes_premier_principal()
    {
        Assert.Equal(new[] { "Saber Chaymae", "Khaoula" }, Parties("Saber Chaymae / Khaoula"));
        Assert.Equal(new[] { "ALAMI", "BENNANI" }, Parties("ALAMI - BENNANI"));
        Assert.Equal(new[] { "ECH-CHETOUANI AMAL" }, Parties("ECH-CHETOUANI AMAL"));
        Assert.Empty(Parties(" - "));
    }

    [Fact]
    public void Personne_exacte_puis_approchee()
    {
        var agents = new[] { A("ECH-CHETOUANI", "AMAL", "Pilote"), A("BENABDERAHMANE", "Mohamed", "Superviseur") };
        Assert.Equal("exact", TrouverPersonne("Amal ECH-CHETOUANI", agents).Mode);
        Assert.NotNull(TrouverPersonne("BENABDERAHMANE", agents).Agent);
        Assert.Null(TrouverPersonne("AYACHI Ikram", agents).Agent);
        Assert.True(AvecInitiales("QERRECH FZ", "QERRECH", "Fatima Zahra"));
        Assert.False(AvecInitiales("QERRECH FZ", "QERRECH", "Fatima"));
        Assert.True(RestesProches("Amal ECHETOUANI", "ECH-CHETOUANI AMAL"));
        Assert.True(RestesProches("GUENGOMBE Abed Prince", "GUENGOMBEABED Nego Prince"));
        Assert.False(RestesProches("AYACHI Ikram", "AYACHI Mohamed"));
        var sup = A("BENABDERAHMANE", "Mohamed", "Superviseur");
        Assert.Equal(sup.Id, TrouverResponsable("Benabderahman", "Superviseur", new[] { sup }).Agent?.Id);
    }

    [Fact]
    public void Meme_nom_de_pole_sous_deux_contrats_et_cellule_reprise_par_majorite()
    {
        var a1 = A("UN", "Agent", "Pilote", "p-orange", "c-old", "s-1");
        var a2 = A("DEUX", "Agent", "Pilote", "p-orange", "c-old", "s-1");
        var sup = A("CHEF", "Cellule", "Superviseur", "p-orange", "c-old");
        var etat = new Etat(new[] { a1, a2, sup },
            new[] { new Contrat(Orange, "Orange"), new Contrat(Sfr, "SFR") },
            new[] { new Pole("p-orange", "Pôle Support", new[] { Orange }, false) },
            new[] { new Cellule("c-old", "Ticekts", "p-orange", false) },
            new[] { new Service("s-1", "Matin", "c-old", false) },
            Array.Empty<Affectation>());
        var lignes = new[]
        {
            new Ligne("UN Agent", "Pilote", "Orange", "Pôle Support", "Ticekts Co", "", "CHEF Cellule", ""),
            new Ligne("DEUX Agent", "Controleur de qualité", "Orange", "Pôle Support", "Ticekts Co", "", "CHEF Cellule / INCONNU", ""),
            new Ligne("CHEF Cellule", "Superviseur", "SFR", "Pôle Support", "Ticekts Co", "", "", ""),
        };

        var plan = Calculer(lignes, etat);

        Assert.Empty(plan.ContratsACreer);
        Assert.Equal(2, plan.Poles.Count);
        Assert.Contains(plan.Poles, p => p.IdExistant == "p-orange" && p.Action == "identique");
        Assert.Contains(plan.Poles, p => p.Contrat == "SFR" && p.IdExistant is null && p.Action == "créer");
        var cellule = Assert.Single(plan.Cellules, c => c.IdExistant == "c-old");
        Assert.Equal("Tickets Co", cellule.Nom);
        Assert.Equal("s-1", cellule.UniteId);
        Assert.Equal("Qualiticien", plan.Agents[1].RoleApres);
        Assert.Contains(plan.NonApplique, m => m.Contains("INCONNU"));
        var aff = Assert.Single(plan.Affectations, f => f.Kind == "Superviseur");
        Assert.Equal(sup.Id, aff.ResponsableId);
        Assert.True(aff.AFaire);
    }

    [Fact]
    public void Case_vide_ne_change_rien_et_role_protege()
    {
        var rh = A("RH", "Personne", "RH", "p", "c", "s");
        var etat = new Etat(new[] { rh }, new[] { new Contrat(Orange, "Orange") },
            new[] { new Pole("p", "P", new[] { Orange }, false) }, new[] { new Cellule("c", "C", "p", false) },
            new[] { new Service("s", "S", "c", false) }, Array.Empty<Affectation>());

        var plan = Calculer(new[] { new Ligne("RH Personne", "Pilote", "Orange", "-", "", "-", "", "") }, etat);

        var agent = Assert.Single(plan.Agents);
        Assert.Null(agent.CibleCle);
        Assert.Null(agent.RoleApres);
        var (principal, ajoutes) = ReorganisationCollaborateursService.Responsables(agent.Superviseurs);
        Assert.Null(principal);
        Assert.Null(ajoutes);
    }

    [Fact]
    public void Noms_non_reconnus_suggeres_puis_confirmes()
    {
        var guengombe = A("GUENGOMBEABED", "Nego Prince", "Pilote");
        var amal = A("ECH-CHETOUANI", "AMAL", "Superviseur");
        var autre = A("AMRANI", "Amal", "Pilote");
        var agents = new[] { guengombe, amal, autre };

        Assert.Null(TrouverPersonne("GUENGOMBE Abed Prince", agents).Agent);
        Assert.Equal(guengombe.Id, Suggerer("GUENGOMBE Abed Prince", agents)[0].Id);
        Assert.Equal(amal.Id, Suggerer("Amal ECHETOUANI", agents)[0].Id);

        var etat = new Etat(agents, Array.Empty<Contrat>(), Array.Empty<Pole>(), Array.Empty<Cellule>(), Array.Empty<Service>(), Array.Empty<Affectation>());
        var plan = Calculer(new[] { new Ligne("GUENGOMBE Abed Prince", "", "", "", "", "", "Amal ECHETOUANI", "") }, etat,
            new Dictionary<string, Guid> { ["GUENGOMBE Abed Prince"] = guengombe.Id, ["amal echetouani"] = amal.Id });
        Assert.Equal(guengombe.Id, plan.Agents[0].Id);
        Assert.Equal(amal.Id, plan.Agents[0].Superviseurs[0].Id);
        Assert.Empty(plan.NonApplique);
    }
}
