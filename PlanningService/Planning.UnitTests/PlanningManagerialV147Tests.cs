using Planning.Domain.Entities;
using Xunit;
using D = Planning.Infrastructure.Services.Encadrement.DroitsManagerial;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.UnitTests;

/// <summary>
/// v147 — Planning managérial par responsable : équipes (RP + superviseur), samedi (groupe, tous, à tour de rôle,
/// jamais), horaires fixes alternés une semaine sur deux.
/// </summary>
public class PlanningManagerialV147Tests
{
    private static readonly DateOnly Lundi = new(2026, 12, 7);
    private static readonly DateOnly Samedi = Lundi.AddDays(5);
    private static readonly G.Horaire H8 = new(1, new TimeOnly(8, 0), new TimeOnly(17, 0), 1, 0, 0);
    private static readonly G.Horaire H10 = new(2, new TimeOnly(10, 0), new TimeOnly(19, 0), 1, 0, 1);

    private static string StatutSamedi(G.Resultat r, int userId) => r.Cases.Single(c => c.UserId == userId && c.Jour == Samedi).Statut;

    private static G.Resultat Generer(IReadOnlyList<G.Membre> membres, int? tour = null) =>
        G.Generer(Lundi, membres, [H8, H10], new HashSet<(int, DateOnly)>(), [], [], tour);

    [Fact]
    public void Samedi_tous_jamais_et_tour_de_role()
    {
        var r = Generer(
        [
            new(1, 1, null, EncadrementSamedi.Tous),        // Nouhayla : tous les samedis
            new(2, 1, null, EncadrementSamedi.Jamais),      // formateur / qualiticien
            new(3, 1, null, EncadrementSamedi.TourDeRole),  // son tour
            new(4, 1, null, EncadrementSamedi.TourDeRole),  // pas son tour
        ], tour: 3);
        Assert.Equal(EncadrementStatuts.Travail, StatutSamedi(r, 1));
        Assert.Equal(EncadrementStatuts.Repos, StatutSamedi(r, 2));
        Assert.Equal(EncadrementStatuts.Travail, StatutSamedi(r, 3));
        Assert.Equal(EncadrementStatuts.Repos, StatutSamedi(r, 4));
    }

    [Fact]
    public void Tour_du_samedi_un_par_semaine_chacun_son_tour()
    {
        int[] neuf = [11, 12, 13, 14, 15, 16, 17, 18, 19];
        var gardes = Enumerable.Range(0, 9).Select(k => G.TourDuSamedi(neuf, Lundi.AddDays(7 * k))!.Value).ToList();
        Assert.Equal(9, gardes.Distinct().Count());                 // en 9 semaines, chacun une fois
        Assert.Equal(gardes[0], G.TourDuSamedi(neuf, Lundi.AddDays(63)));  // puis on recommence
        Assert.Null(G.TourDuSamedi([], Lundi));
    }

    [Fact]
    public void Alternance_des_horaires_fixes_une_semaine_sur_deux()
    {
        var membres = new List<(int, int?, int?)> { (1, 1, 2), (2, 2, 1), (3, 2, null) };
        var a = G.HorairesFixesDeLaSemaine(membres, Lundi);
        var b = G.HorairesFixesDeLaSemaine(membres, Lundi.AddDays(7));
        Assert.NotEqual(a[1], b[1]);
        Assert.Equal(a[1], b[2]);
        Assert.Equal(a[2], b[1]);
        Assert.Equal(2, a[3]);   // sans alternance : inchangé
        Assert.Equal(2, b[3]);
    }

    [Fact]
    public void Alternance_ignoree_sans_horaire_fixe_des_deux_cotes()
    {
        var membres = new List<(int, int?, int?)> { (1, 1, 2), (2, null, 1) };
        foreach (var k in new[] { 0, 7 })
        {
            var f = G.HorairesFixesDeLaSemaine(membres, Lundi.AddDays(k));
            Assert.Equal(1, f[1]);
            Assert.Null(f[2]);
        }
    }

    private static D.Lecteur L(string role, int id = 1, int[]? responsable = null, int[]? membre = null) =>
        new(id, role, false, new HashSet<int>(), new HashSet<int>(responsable ?? []), new HashSet<int>(membre ?? []));

    [Fact]
    public void Equipe_geree_par_ses_responsables_rp_et_superviseur()
    {
        const int equipe = -10;
        Assert.True(D.EstEquipe(equipe));
        Assert.True(D.EstPlanning(equipe));
        Assert.False(D.EstEquipe(D.Qualite));

        var rp = L("Chef de projet", 1, responsable: [equipe]);
        var sup = L("Superviseur", 2, responsable: [equipe], membre: [equipe]);
        var autreSup = L("Superviseur", 3);
        Assert.True(D.Genere(rp, equipe));
        Assert.True(D.Configure(sup, equipe));
        Assert.False(D.Genere(autreSup, equipe));
        Assert.False(D.VoitPlanning(autreSup, equipe));
        Assert.True(D.VoitPlanning(sup, equipe));
        Assert.True(D.ModifieLigne(sup, equipe, D.Categorie.Referent, new HashSet<int>()));
        Assert.True(D.DesigneResponsables(L("Admin"), equipe));

        Assert.True(D.PeutEtreResponsable(equipe, "Chef de projet"));
        Assert.True(D.PeutEtreResponsable(equipe, "Superviseur"));
        Assert.False(D.PeutEtreResponsable(equipe, "Référent technique"));
        Assert.False(D.PeutEtreResponsable(D.Qualite, "Chef de projet"));   // Formation / Qualité : superviseurs

        Assert.True(D.AccepteMembre(equipe, "Référent technique"));
        Assert.True(D.AccepteMembre(equipe, "Superviseur"));
        Assert.True(D.AccepteMembre(equipe, "Qualiticien"));            // v149 : équipe de son superviseur
        Assert.False(D.AccepteMembre(equipe, "Pilote"));
    }

    [Fact]
    public void Equipe_un_membre_voit_sa_ligne_et_les_rangs_inferieurs()
    {
        const int equipe = -11;
        var refMembre = L("Référent technique", 5, membre: [equipe]);
        var supMembre = L("Superviseur", 6, membre: [equipe]);
        var vide = new HashSet<int>();
        Assert.True(D.VoitLigne(refMembre, equipe, 5, vide, D.Categorie.Referent));      // sa ligne
        Assert.False(D.VoitLigne(refMembre, equipe, 7, vide, D.Categorie.Referent));     // un égal
        Assert.False(D.VoitLigne(refMembre, equipe, 6, vide, D.Categorie.Superviseur));  // un supérieur
        Assert.True(D.VoitLigne(supMembre, equipe, 5, vide, D.Categorie.Referent));      // ses référents
        Assert.True(D.VoitLigne(L("Chef de projet", 9, responsable: [equipe]), equipe, 6, vide, D.Categorie.Superviseur));
    }

    [Theory]
    [InlineData("tourderole", EncadrementSamedi.TourDeRole)]
    [InlineData(" Tous ", EncadrementSamedi.Tous)]
    [InlineData(null, EncadrementSamedi.Groupe)]
    [InlineData("n'importe quoi", EncadrementSamedi.Groupe)]
    public void Mode_samedi_normalise(string? saisi, string attendu) => Assert.Equal(attendu, EncadrementSamedi.Normaliser(saisi));
}
