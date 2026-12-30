using EmployeeDirectory.Infrastructure.Services;
using Xunit;
using P = EmployeeDirectory.Infrastructure.Services.PerimetreValidationConges;

namespace EmployeeDirectory.UnitTests;

/// <summary>v215 — Validation des congés : son contrat (chef de projet) ou ses pôles et cellules, et rien d'autre.</summary>
public class PerimetreValidationCongesV215Tests
{
    private static readonly Guid Bytel = Guid.NewGuid();
    private static readonly Guid Tisseo = Guid.NewGuid();
    private static readonly Guid Acteur = Guid.NewGuid();
    private static readonly HashSet<string> AucunNoeud = [];

    private static readonly P.Organisation Org = new(
        new Dictionary<string, string> { ["u-rdv"] = "c-rdv", ["u-btb"] = "c-btb" },
        new Dictionary<string, string> { ["c-rdv"] = "p-client", ["c-satcli"] = "p-client", ["c-secu"] = "p-secu", ["c-btb"] = "p-tisseo", ["c-commun"] = "p-commun" },
        new Dictionary<string, HashSet<Guid>> { ["p-client"] = [Bytel], ["p-secu"] = [Bytel], ["p-tisseo"] = [Tisseo], ["p-commun"] = [Bytel, Tisseo] });

    private static P.Agent A(string? cellule = null, string? pole = null, string? unite = null, Guid? contrat = null, string role = "Pilote", Guid? superviseur = null) =>
        new(Guid.NewGuid(), role, pole, cellule, unite, contrat, superviseur);

    private static List<Guid> Voit(P.Agent[] geres, HashSet<Guid>? contrats, HashSet<string> noeuds) => P.Restreindre(geres, Acteur, contrats, noeuds, Org);

    [Fact]
    public void Chef_de_projet_ne_voit_que_son_contrat()
    {
        var btb = A("c-btb");
        var btbParUnite = A(unite: "u-btb");
        var rdv = A("c-rdv", superviseur: Acteur); // fiche d'un autre contrat
        Assert.Equal(new[] { btb.Id, btbParUnite.Id }, Voit([btb, rdv, btbParUnite], [Tisseo], AucunNoeud));
        Assert.Equal(new[] { rdv.Id }, Voit([btb, rdv, btbParUnite], [Bytel], AucunNoeud));
        Assert.Equal(3, Voit([btb, rdv, btbParUnite], [Bytel, Tisseo], AucunNoeud).Count); // inscrit sur les deux
    }

    [Fact]
    public void Le_pole_decide_la_fiche_departage_un_pole_commun()
    {
        var ficheAncienne = A("c-rdv", contrat: Tisseo);
        Assert.Empty(Voit([ficheAncienne], [Tisseo], AucunNoeud));
        Assert.Single(Voit([A("c-commun", contrat: Tisseo)], [Tisseo], AucunNoeud));
        Assert.Empty(Voit([A("c-commun", contrat: Bytel)], [Tisseo], AucunNoeud));
        Assert.Single(Voit([A(contrat: Tisseo)], [Tisseo], AucunNoeud)); // sans pôle : la fiche
        Assert.Empty(Voit([A()], [Tisseo], AucunNoeud));
    }

    [Fact]
    public void Superviseur_ses_poles_et_cellules_referent_la_cellule_de_son_unite()
    {
        var rdv = A("c-rdv");
        var satcli = A("c-satcli");
        var secu = A("c-secu", superviseur: Acteur);
        Assert.Equal(new[] { rdv.Id }, Voit([rdv, satcli, secu], null, ["c-rdv"]));
        Assert.Equal(new[] { rdv.Id, satcli.Id }, Voit([rdv, satcli, secu], null, ["p-client"]));
        Assert.Equal(new[] { rdv.Id }, Voit([rdv, satcli, secu], null, ["u-rdv"]));
    }

    [Fact]
    public void Qualiticien_reste_chez_le_superviseur_de_sa_fiche()
    {
        var q = A("c-secu", role: "Qualiticien", superviseur: Acteur);
        var f = A(role: "Formateur", superviseur: Acteur);
        var autre = A("c-secu", role: "Qualiticien", superviseur: Guid.NewGuid());
        Assert.Equal(new[] { q.Id, f.Id }, Voit([q, f, autre], null, ["c-rdv"]));
    }

    [Fact]
    public void Rien_d_inscrit_le_perimetre_habituel_reste()
    {
        Assert.Single(Voit([A("c-rdv")], null, AucunNoeud));
        Assert.Single(Voit([A("c-rdv")], [], AucunNoeud));
    }
}
