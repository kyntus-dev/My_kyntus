using Xunit;
using D = Planning.Infrastructure.Services.Encadrement.DroitsManagerial;

namespace Planning.UnitTests;

/// <summary>
/// v149 — Planning managérial : chaque RP ou superviseur crée son équipe et la planifie ; les plannings
/// automatiques (Encadrement, Formation, Qualité) sont retirés.
/// </summary>
public class PlanningManagerialV149Tests
{
    private static D.Lecteur L(string role, int id = 1, int[]? responsable = null) =>
        new(id, role, false, new HashSet<int>(), new HashSet<int>(responsable ?? []), new HashSet<int>());

    [Fact]
    public void Plannings_automatiques_retires()
    {
        Assert.True(D.EstRetire(D.Encadrement));
        Assert.True(D.EstRetire(D.Formation));
        Assert.True(D.EstRetire(D.Qualite));
        Assert.False(D.EstRetire(-10));
    }

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("Chef de projet", true)]
    [InlineData("RP", true)]
    [InlineData("Superviseur", true)]
    [InlineData("Référent technique", false)]
    [InlineData("Pilote", false)]
    [InlineData("RH", false)]
    public void Qui_cree_une_equipe(string role, bool attendu) => Assert.Equal(attendu, D.CreeEquipe(L(role)));

    [Fact]
    public void Equipe_geree_par_ses_responsables_et_l_admin()
    {
        Assert.True(D.GereEquipe(L("Superviseur", 3, [-10]), -10));
        Assert.False(D.GereEquipe(L("Superviseur", 3, [-10]), -11));
        Assert.False(D.GereEquipe(L("Chef de projet", 2), -10));
        Assert.True(D.GereEquipe(L("Admin"), -10));
        Assert.True(D.DesigneResponsables(L("Superviseur", 3, [-10]), -10));
        Assert.False(D.DesigneResponsables(L("Superviseur", 3, [-10]), D.Formation));
    }

    [Theory]
    [InlineData("Superviseur", D.Categorie.Referent, true)]
    [InlineData("Superviseur", D.Categorie.Qualite, true)]
    [InlineData("Superviseur", D.Categorie.Formation, true)]
    [InlineData("Superviseur", D.Categorie.Superviseur, false)]
    [InlineData("Superviseur", D.Categorie.ChefDeProjet, false)]
    [InlineData("Chef de projet", D.Categorie.Superviseur, true)]
    [InlineData("Chef de projet", D.Categorie.Referent, true)]
    [InlineData("Chef de projet", D.Categorie.ChefDeProjet, false)]
    [InlineData("Admin", D.Categorie.ChefDeProjet, true)]
    [InlineData("Admin", D.Categorie.Autre, false)]
    public void Rang_des_membres_ajoutes(string role, D.Categorie membre, bool attendu) =>
        Assert.Equal(attendu, D.PeutAjouter(L(role), membre));
}
