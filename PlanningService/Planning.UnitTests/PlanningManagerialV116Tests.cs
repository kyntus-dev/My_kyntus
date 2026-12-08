using Planning.Domain.Entities;
using Planning.Infrastructure.Services.Encadrement;
using Xunit;
using D = Planning.Infrastructure.Services.Encadrement.DroitsManagerial;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.UnitTests;

/// <summary>
/// v116 — Planning managérial par rôle et périmètre : trois plannings (Encadrement, Formation, Qualité),
/// lignes filtrées par périmètre, lignes des CP et superviseurs réservées à l'Admin, référents corrigés par
/// leur CP ou superviseur, responsables Formation / Qualité, RH en consultation, horaire fixe.
/// </summary>
public class PlanningManagerialV116Tests
{
    private static readonly IReadOnlySet<int> Rien = new HashSet<int>();

    private static D.Lecteur L(string role, int id = 1, bool global = false, int[]? perimetre = null, int[]? responsable = null, int[]? membre = null) =>
        new(id, role, global, new HashSet<int>(perimetre ?? Array.Empty<int>()), new HashSet<int>(responsable ?? Array.Empty<int>()), new HashSet<int>(membre ?? Array.Empty<int>()));

    private static HashSet<int> P(params int[] ss) => [.. ss];

    [Fact]
    public void Categories_et_plannings_par_role()
    {
        Assert.Equal(D.Categorie.ChefDeProjet, D.CategorieDe("Chef de projet"));
        Assert.Equal(D.Categorie.Referent, D.CategorieDe("Référent technique"));
        Assert.Equal(D.Formation, D.PlanningDe("Equipe_Formation"));
        Assert.Equal(D.Qualite, D.PlanningDe("Qualiticien"));
        Assert.Equal(D.Encadrement, D.PlanningDe("Superviseur"));
        Assert.Null(D.PlanningDe("Pilote"));
    }

    [Fact]
    public void Plannings_visibles()
    {
        Assert.All(D.Plannings, p => Assert.True(D.VoitPlanning(L("RH", global: true), p)));
        var referent = L("Référent technique");
        Assert.True(D.VoitPlanning(referent, D.Encadrement));
        Assert.False(D.VoitPlanning(referent, D.Formation));
        Assert.True(D.VoitPlanning(L("Formateur"), D.Formation));
        Assert.False(D.VoitPlanning(L("Formateur"), D.Encadrement));
        Assert.True(D.VoitPlanning(L("Superviseur", responsable: [D.Qualite]), D.Qualite));
        Assert.False(D.VoitPlanning(L("Superviseur"), D.Qualite));
    }

    [Fact]
    public void Encadrement_lignes_du_perimetre_seulement()
    {
        var referent = L("Référent technique", id: 7, perimetre: [10]);
        Assert.True(D.VoitLigne(referent, D.Encadrement, 7, Rien));          // sa ligne
        Assert.True(D.VoitLigne(referent, D.Encadrement, 8, P(10, 11)));     // même cellule
        Assert.False(D.VoitLigne(referent, D.Encadrement, 9, P(20)));        // autre service
        Assert.True(D.VoitLigne(L("Audit", global: true), D.Encadrement, 9, P(20)));
        Assert.True(D.VoitLigne(L("Formateur"), D.Formation, 9, P(20)));     // planning de son service : toutes les lignes
    }

    [Fact]
    public void CP_et_superviseurs_seulement_par_l_Admin()
    {
        var admin = L("Admin");
        var cp = L("RP", perimetre: [10, 11]);
        var sup = L("Superviseur", perimetre: [10]);
        Assert.True(D.ModifieLigne(admin, D.Encadrement, D.Categorie.ChefDeProjet, P(10)));
        Assert.True(D.ModifieLigne(admin, D.Encadrement, D.Categorie.Superviseur, P(10)));
        Assert.False(D.ModifieLigne(cp, D.Encadrement, D.Categorie.Superviseur, P(10)));
        Assert.False(D.ModifieLigne(cp, D.Encadrement, D.Categorie.ChefDeProjet, P(10)));
        Assert.False(D.ModifieLigne(sup, D.Encadrement, D.Categorie.Superviseur, P(10)));
    }

    [Fact]
    public void Referents_par_l_Admin_et_par_leur_CP_ou_superviseur()
    {
        Assert.True(D.ModifieLigne(L("RP", perimetre: [10, 11]), D.Encadrement, D.Categorie.Referent, P(11)));
        Assert.True(D.ModifieLigne(L("Superviseur", perimetre: [10]), D.Encadrement, D.Categorie.Referent, P(10)));
        Assert.False(D.ModifieLigne(L("Superviseur", perimetre: [10]), D.Encadrement, D.Categorie.Referent, P(20)));
        Assert.False(D.ModifieLigne(L("Référent technique", perimetre: [10]), D.Encadrement, D.Categorie.Referent, P(10)));
    }

    [Fact]
    public void RH_consulte_seulement()
    {
        var rh = L("RH", global: true);
        Assert.False(D.ModifieLigne(rh, D.Encadrement, D.Categorie.Referent, P(10)));
        Assert.False(D.Genere(rh, D.Encadrement));
        Assert.False(D.Configure(rh, D.Formation));
        Assert.True(D.VoitBrouillon(rh, D.Encadrement));
    }

    [Fact]
    public void Generer_et_configurer()
    {
        Assert.True(D.Genere(L("Admin"), D.Encadrement));
        Assert.False(D.Genere(L("RP", perimetre: [10]), D.Encadrement));
        var respFormation = L("Superviseur", responsable: [D.Formation]);
        Assert.True(D.Genere(respFormation, D.Formation));
        Assert.True(D.ModifieLigne(respFormation, D.Formation, D.Categorie.Formation, Rien));
        Assert.False(D.Genere(respFormation, D.Qualite));
        Assert.False(D.ModifieLigne(L("Formateur"), D.Formation, D.Categorie.Formation, Rien));
        Assert.True(D.DesigneResponsables(L("Admin"), D.Qualite));
        Assert.False(D.DesigneResponsables(L("Admin"), D.Encadrement));
        Assert.False(D.DesigneResponsables(respFormation, D.Formation));
    }

    [Fact]
    public void Horaire_fixe_tenu_chaque_jour_travaille_sans_rotation()
    {
        var lundi = new DateOnly(2026, 12, 7);
        var h08 = new G.Horaire(1, new TimeOnly(8, 0), new TimeOnly(16, 0), 1, 0, 1);
        var h11 = new G.Horaire(2, new TimeOnly(11, 0), new TimeOnly(19, 0), 1, 0, 2);
        var membres = new List<G.Membre> { new(1, 1, HoraireFixe: 2), new(2, 1), new(3, 2) };
        var r = G.Generer(lundi, membres, [h08, h11], new HashSet<(int, DateOnly)> { (1, lundi.AddDays(2)) }, [], []);

        var fixe = r.Cases.Where(c => c.UserId == 1).ToList();
        Assert.All(fixe.Where(c => c.Jour.DayOfWeek != DayOfWeek.Saturday && c.Jour != lundi.AddDays(2)),
            c => { Assert.Equal(EncadrementStatuts.Travail, c.Statut); Assert.Equal(2, c.HoraireId); });
        Assert.Equal(EncadrementStatuts.Conge, fixe.Single(c => c.Jour == lundi.AddDays(2)).Statut);
        // Il compte dans les minimums : l'ouverture revient aux autres.
        Assert.All(r.Cases.Where(c => c.UserId != 1 && c.Statut == EncadrementStatuts.Travail && c.Jour.DayOfWeek != DayOfWeek.Saturday && c.Jour != lundi.AddDays(2)),
            c => Assert.Equal(1, c.HoraireId));
    }
}
