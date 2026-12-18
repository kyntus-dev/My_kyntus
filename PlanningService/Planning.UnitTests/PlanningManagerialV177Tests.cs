using Xunit;
using D = Planning.Infrastructure.Services.Encadrement.DroitsManagerial;

namespace Planning.UnitTests;

/// <summary>
/// v177 — Plannings managériaux (équipes) : l'Admin voit et modifie tout ; un chef de projet (RP) consulte les équipes
/// de tous les contrats, en entier, mais ne modifie que ses équipes et, ailleurs, les personnes de rang inférieur de
/// son périmètre ; les superviseurs et référents membres gardent la vue v147.
/// </summary>
public class PlanningManagerialV177Tests
{
    private const int EquipeBytel = -10;
    private const int EquipeTisseo = -11;
    private const int EquipeCp = -12;
    private static readonly HashSet<int> Vide = [];

    private static D.Lecteur L(string role, int id, int[]? responsable = null, int[]? membre = null, bool global = false) =>
        new(id, role, global, new HashSet<int>(), (responsable ?? []).ToHashSet(), (membre ?? []).ToHashSet());

    [Fact]
    public void Admin_voit_et_modifie_toutes_les_equipes()
    {
        var admin = L("Admin", 1);
        foreach (var e in new[] { EquipeBytel, EquipeTisseo, EquipeCp })
        {
            Assert.True(D.VoitPlanning(admin, e));
            Assert.True(D.VoitLigne(admin, e, 50, Vide, D.Categorie.ChefDeProjet));
            Assert.True(D.ModifieLigne(admin, e, D.Categorie.ChefDeProjet, Vide));
            Assert.True(D.Genere(admin, e));
            Assert.True(D.Configure(admin, e));
        }
    }

    [Fact]
    public void Rp_consulte_les_equipes_de_tous_les_contrats_en_entier()
    {
        var rpBytel = L("RP", 2, responsable: [EquipeBytel], membre: [EquipeCp]);
        Assert.True(D.VoitPlanning(rpBytel, EquipeTisseo));
        // Planning des RP : il voit les autres chefs de projet, pas seulement sa ligne.
        Assert.True(D.VoitLigne(rpBytel, EquipeCp, 3, Vide, D.Categorie.ChefDeProjet));
        Assert.True(D.VoitLigne(rpBytel, EquipeTisseo, 4, Vide, D.Categorie.Superviseur));
    }

    [Fact]
    public void V182_un_rp_par_contrat_seule_son_equipe_est_modifiable()
    {
        // Salima, responsable de KYNTUS TISSEO : elle gère Tisseo, consulte Bytel sans pouvoir y toucher.
        var rpTisseo = L("RP", 2, responsable: [EquipeTisseo], membre: [EquipeCp]);
        Assert.True(D.Genere(rpTisseo, EquipeTisseo));
        Assert.True(D.ModifieLigne(rpTisseo, EquipeTisseo, D.Categorie.Superviseur, Vide));
        Assert.True(D.VoitPlanning(rpTisseo, EquipeBytel));
        Assert.False(D.Genere(rpTisseo, EquipeBytel));
        Assert.False(D.Configure(rpTisseo, EquipeBytel));
        Assert.False(D.ModifieLigne(rpTisseo, EquipeBytel, D.Categorie.Superviseur, Vide));
        Assert.False(D.ModifieLigne(rpTisseo, EquipeBytel, D.Categorie.Referent, Vide));
        // Le planning des RP (sans responsable désigné) : Admin seulement.
        Assert.False(D.ModifieLigne(rpTisseo, EquipeCp, D.Categorie.ChefDeProjet, Vide));
        Assert.False(D.Genere(rpTisseo, EquipeCp));
    }

    [Fact]
    public void Superviseur_et_referent_membres_gardent_la_vue_par_rang()
    {
        var sup = L("Superviseur", 6, membre: [EquipeBytel]);
        var referent = L("Référent technique", 5, membre: [EquipeBytel]);
        Assert.False(D.VoitPlanning(sup, EquipeTisseo));
        Assert.True(D.VoitLigne(sup, EquipeBytel, 5, Vide, D.Categorie.Referent));
        Assert.False(D.VoitLigne(sup, EquipeBytel, 2, Vide, D.Categorie.ChefDeProjet));
        Assert.True(D.VoitLigne(referent, EquipeBytel, 5, Vide, D.Categorie.Referent));
        Assert.False(D.VoitLigne(referent, EquipeBytel, 7, Vide, D.Categorie.Referent));
        Assert.False(D.ModifieLigne(referent, EquipeBytel, D.Categorie.Referent, Vide));
    }
}
