using Planning.Domain.Entities;
using Planning.Infrastructure.Services;
using Planning.Infrastructure.Services.Encadrement;
using Xunit;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.UnitTests;

/// <summary>
/// v100 — Génération du planning managérial : mêmes règles que les agents (minimums,
/// rotation de l'ouverture et de la fin de service, pas deux jours de suite sur le même horaire,
/// un samedi sur deux, congés, fériés, cases corrigées conservées).
/// </summary>
public class GenerateurEncadrementV100Tests
{
    // Semaine du lundi 7 décembre 2026 : aucun férié ; samedi 12/12 = groupe G1 ? (calculé ci-dessous).
    private static readonly DateOnly Lundi = new(2026, 12, 7);
    private static readonly DateOnly Samedi = new(2026, 12, 12);

    private static readonly G.Horaire H08 = new(1, new TimeOnly(8, 0), new TimeOnly(16, 0), 1, 1, 1);
    private static readonly G.Horaire H09 = new(2, new TimeOnly(9, 0), new TimeOnly(17, 0), 0, 0, 2);
    private static readonly G.Horaire H11 = new(3, new TimeOnly(11, 0), new TimeOnly(19, 0), 1, 1, 3);
    private static readonly G.Horaire[] Trois = [H08, H09, H11];

    private static List<G.Membre> Membres(int n) =>
        Enumerable.Range(1, n).Select(i => new G.Membre(i, i % 2 == 0 ? 2 : 1)).ToList();

    private static G.Resultat Generer(IReadOnlyList<G.Membre> m, IReadOnlyList<G.Horaire>? h = null,
        HashSet<(int, DateOnly)>? conges = null, List<G.CaseFigee>? figees = null, List<G.Historique>? hist = null,
        DateOnly? lundi = null) =>
        G.Generer(lundi ?? Lundi, m, h ?? Trois, conges ?? [], figees ?? [], hist ?? []);

    [Fact]
    public void Ouverture_et_fin_de_service_reconnues()
    {
        var (ouv, fin) = G.Extremes(Trois);
        Assert.Equal(1, ouv);
        Assert.Equal(3, fin);
        Assert.Equal((null, null), G.Extremes([H08]));
    }

    [Fact]
    public void Une_case_par_membre_et_par_jour_du_lundi_au_samedi()
    {
        var r = Generer(Membres(5));
        Assert.Equal(5 * 6, r.Cases.Count);
        Assert.Equal(6, r.Cases.Select(c => c.Jour).Distinct().Count());
        Assert.DoesNotContain(r.Cases, c => c.Jour.DayOfWeek == DayOfWeek.Sunday);
    }

    [Fact]
    public void Chaque_jour_ouverture_et_fin_de_service_sont_couvertes()
    {
        var r = Generer(Membres(5));
        foreach (var jour in G.Jours(Lundi).Where(j => j.DayOfWeek != DayOfWeek.Saturday))
        {
            var du = r.Cases.Where(c => c.Jour == jour).ToList();
            Assert.Contains(du, c => c.HoraireId == 1);
            Assert.Contains(du, c => c.HoraireId == 3);
            Assert.All(du, c => Assert.Equal(EncadrementStatuts.Travail, c.Statut));
        }
        Assert.Empty(r.Alertes);
    }

    [Fact]
    public void Le_samedi_seul_le_groupe_de_la_semaine_travaille()
    {
        var groupe = AlternanceSamedi.GroupePourSemaine(Samedi);
        var m = Membres(6);
        var r = Generer(m);
        foreach (var membre in m)
        {
            var c = r.Cases.Single(x => x.UserId == membre.UserId && x.Jour == Samedi);
            Assert.Equal(membre.GroupeSamedi == groupe ? EncadrementStatuts.Travail : EncadrementStatuts.Repos, c.Statut);
        }
    }

    [Fact]
    public void Un_samedi_sur_deux_d_une_semaine_a_l_autre()
    {
        var m = Membres(4);
        var s1 = Generer(m).Cases.Where(c => c.Jour == Samedi && c.Statut == EncadrementStatuts.Travail).Select(c => c.UserId).ToHashSet();
        var s2 = Generer(m, lundi: Lundi.AddDays(7)).Cases.Where(c => c.Jour == Samedi.AddDays(7) && c.Statut == EncadrementStatuts.Travail).Select(c => c.UserId).ToHashSet();
        Assert.NotEmpty(s1);
        Assert.NotEmpty(s2);
        Assert.Empty(s1.Intersect(s2));
        Assert.Equal(4, s1.Count + s2.Count);
    }

    [Fact]
    public void V179_samedi_non_travaille_reste_repos_meme_en_conge()
    {
        var samedi = Lundi.AddDays(5);
        var membres = Membres(4);
        var sans = Generer(membres);
        var travaillent = sans.Cases.Where(c => c.Jour == samedi && c.Statut != EncadrementStatuts.Repos).Select(c => c.UserId).ToHashSet();
        var r = Generer(membres, conges: membres.Select(m => (m.UserId, samedi)).ToHashSet());
        foreach (var c in r.Cases.Where(c => c.Jour == samedi))
            Assert.Equal(travaillent.Contains(c.UserId) ? EncadrementStatuts.Conge : EncadrementStatuts.Repos, c.Statut);
        Assert.NotEmpty(travaillent);
    }

    [Fact]
    public void Conge_valide_respecte()
    {
        var mardi = Lundi.AddDays(1);
        var r = Generer(Membres(4), conges: [(2, mardi)]);
        Assert.Equal(EncadrementStatuts.Conge, r.Cases.Single(c => c.UserId == 2 && c.Jour == mardi).Statut);
        Assert.Equal(EncadrementStatuts.Travail, r.Cases.Single(c => c.UserId == 2 && c.Jour == Lundi).Statut);
    }

    [Fact]
    public void Jour_ferie_personne_ne_travaille()
    {
        // Semaine du lundi 21 décembre 2026 : Noël le vendredi 25.
        var lundi = new DateOnly(2026, 12, 21);
        var noel = new DateOnly(2026, 12, 25);
        var r = Generer(Membres(4), lundi: lundi);
        Assert.All(r.Cases.Where(c => c.Jour == noel), c => Assert.Equal(EncadrementStatuts.Ferie, c.Statut));
        Assert.DoesNotContain(r.Alertes, a => a.Jour == noel);
    }

    [Fact]
    public void Jamais_deux_jours_de_suite_sur_le_meme_horaire_quand_c_est_evitable()
    {
        var r = Generer(Membres(6));
        foreach (var u in Enumerable.Range(1, 6))
        {
            var semaine = r.Cases.Where(c => c.UserId == u && c.Jour.DayOfWeek != DayOfWeek.Saturday)
                .OrderBy(c => c.Jour).Select(c => c.HoraireId).ToList();
            for (var i = 1; i < semaine.Count; i++)
                Assert.NotEqual(semaine[i - 1], semaine[i]);
        }
    }

    [Fact]
    public void Fins_de_service_reparties_dans_la_semaine()
    {
        var r = Generer(Membres(5));
        var fins = r.Cases.Where(c => c.HoraireId == 3 && c.Jour.DayOfWeek != DayOfWeek.Saturday)
            .GroupBy(c => c.UserId).ToDictionary(g => g.Key, g => g.Count());
        // 5 jours, 5 personnes, 1 fin de service minimum par jour : personne n'en a deux de plus qu'un autre.
        var parPersonne = Enumerable.Range(1, 5).Select(u => fins.GetValueOrDefault(u)).ToList();
        Assert.True(parPersonne.Max() - parPersonne.Min() <= 1, string.Join(",", parPersonne));
    }

    [Fact]
    public void L_historique_oriente_la_fin_de_service_vers_qui_l_a_eue_le_moins()
    {
        // Deux personnes, une seule fin de service par jour : celle qui en a eu 10 les semaines passées
        // ne l'a pas le lundi.
        var m = new List<G.Membre> { new(1, 1), new(2, 1) };
        var r = Generer(m, hist: [new G.Historique(1, 0, 10), new G.Historique(2, 0, 0)]);
        Assert.Equal(3, r.Cases.Single(c => c.UserId == 2 && c.Jour == Lundi).HoraireId);
    }

    [Fact]
    public void Case_corrigee_a_la_main_conservee_et_comptee()
    {
        var figee = new G.CaseFigee(1, Lundi, 3, EncadrementStatuts.Travail);
        var r = Generer(Membres(3), figees: [figee]);
        var c = r.Cases.Single(x => x.UserId == 1 && x.Jour == Lundi);
        Assert.Equal(3, c.HoraireId);
        Assert.True(c.Manuel);
        // La fin de service est déjà tenue par la case manuelle : les deux autres couvrent l'ouverture.
        Assert.Contains(r.Cases, x => x.Jour == Lundi && x.HoraireId == 1 && !x.Manuel);
    }

    [Fact]
    public void Repos_corrige_a_la_main_conserve()
    {
        var r = Generer(Membres(3), figees: [new G.CaseFigee(2, Lundi, null, EncadrementStatuts.Repos)]);
        var c = r.Cases.Single(x => x.UserId == 2 && x.Jour == Lundi);
        Assert.Equal(EncadrementStatuts.Repos, c.Statut);
        Assert.True(c.Manuel);
    }

    [Fact]
    public void Minimum_impossible_signale_en_alerte()
    {
        // Une seule personne, deux minimums d'une personne : la fin de service passe d'abord, l'ouverture
        // manque et c'est signalé.
        var r = Generer([new G.Membre(1, 1)]);
        Assert.Equal(3, r.Cases.Single(c => c.Jour == Lundi).HoraireId);
        Assert.Contains(r.Alertes, a => a.Jour == Lundi && a.HoraireId == 1 && a.Effectif == 0 && a.Minimum == 1);
    }

    [Fact]
    public void Sans_horaire_configure_tout_le_monde_est_marque_travail_sans_horaire()
    {
        var r = Generer(Membres(2), h: []);
        Assert.All(r.Cases.Where(c => c.Jour != Samedi), c => { Assert.Equal(EncadrementStatuts.Travail, c.Statut); Assert.Null(c.HoraireId); });
    }

    [Fact]
    public void Deterministe()
    {
        var a = Generer(Membres(7));
        var b = Generer(Membres(7));
        Assert.Equal(a.Cases.Select(c => $"{c.UserId}{c.Jour}{c.HoraireId}{c.Statut}"), b.Cases.Select(c => $"{c.UserId}{c.Jour}{c.HoraireId}{c.Statut}"));
    }

    [Fact]
    public void Groupe_du_samedi_pour_un_nouveau_membre_equilibre_les_deux_groupes()
    {
        Assert.Equal(1, G.GroupePourNouveau([]));
        Assert.Equal(2, G.GroupePourNouveau([1]));
        Assert.Equal(1, G.GroupePourNouveau([1, 2]));
        Assert.Equal(1, G.GroupePourNouveau([2, 2, 1]));
    }
}

/// <summary>v100 — Règles pures : rôles concernés, profils globaux, contrôle d'une semaine corrigée.</summary>
public class EncadrementReglesV100Tests
{
    [Theory]
    [InlineData("RP")]
    [InlineData("Chef de projet")]
    [InlineData("Superviseur")]
    [InlineData("Manager")]
    [InlineData("Référent technique")]
    [InlineData("referent_technique")]
    [InlineData("Coach")]
    [InlineData("Formateur")]
    [InlineData("Equipe_Formation")]
    [InlineData("Qualiticien")]
    public void Roles_de_l_encadrement(string role) => Assert.True(EncadrementRegles.EstEncadrement(role));

    [Theory]
    [InlineData("Pilote")]
    [InlineData("Employee")]
    [InlineData("RH")]
    [InlineData("Admin")]
    [InlineData("Support IT")]
    [InlineData("")]
    public void Autres_roles_hors_encadrement(string role) => Assert.False(EncadrementRegles.EstEncadrement(role));

    [Fact]
    public void Sans_role_hors_encadrement() => Assert.False(EncadrementRegles.EstEncadrement(null));

    [Fact]
    public void Admin_RH_et_Audit_voient_tous_les_poles()
    {
        Assert.True(EncadrementRegles.VoitTousLesPoles("Admin"));
        Assert.True(EncadrementRegles.VoitTousLesPoles("RH"));
        Assert.True(EncadrementRegles.VoitTousLesPoles("Audit"));
        Assert.False(EncadrementRegles.VoitTousLesPoles("RP"));
        Assert.False(EncadrementRegles.VoitTousLesPoles("Superviseur"));
    }

    [Fact]
    public void Controle_d_une_semaine_corrigee_a_la_main()
    {
        var lundi = new DateOnly(2026, 12, 7);
        var h = new List<GenerateurEncadrement.Horaire>
        {
            new(1, new TimeOnly(8, 0), new TimeOnly(16, 0), 1, 0, 1),
            new(3, new TimeOnly(11, 0), new TimeOnly(19, 0), 1, 0, 2),
        };
        var r = GenerateurEncadrement.Generer(lundi,
            [new GenerateurEncadrement.Membre(1, 1), new GenerateurEncadrement.Membre(2, 2)], h, new HashSet<(int, DateOnly)>(), [], []);
        Assert.Empty(EncadrementRegles.Controler(lundi, h, r.Cases).Alertes);

        // On retire à la main la personne de fin de service du lundi : alerte.
        var corrige = r.Cases.Select(c => c.Jour == lundi && c.HoraireId == 3
            ? c with { HoraireId = null, Statut = EncadrementStatuts.Repos, Manuel = true } : c).ToList();
        var bilan = EncadrementRegles.Controler(lundi, h, corrige);
        Assert.Contains(bilan.Alertes, a => a.Jour == lundi && a.HoraireId == 3 && a.Effectif == 0);
        Assert.Equal(5, bilan.FinsDeService.Values.Sum() + 1);
    }

    [Fact]
    public void Lundi_de_la_semaine()
    {
        Assert.Equal(new DateOnly(2026, 12, 7), EncadrementRegles.LundiDe(new DateOnly(2026, 12, 12)));
        Assert.Equal(new DateOnly(2026, 12, 7), EncadrementRegles.LundiDe(new DateOnly(2026, 12, 13)));
        Assert.Equal(new DateOnly(2026, 12, 7), EncadrementRegles.LundiDe(new DateOnly(2026, 12, 7)));
    }

    [Theory]
    [InlineData("Formateur", "Formation")]
    [InlineData("Equipe_Formation", "Formation")]
    [InlineData("Qualiticien", "Qualité")]
    [InlineData("RP", "Pilotage du pôle")]
    [InlineData("Chef de projet", "Pilotage du pôle")]
    [InlineData("Superviseur", "Encadrement")]
    public void v101_Activite_par_role_sans_cellule(string role, string activite) =>
        Assert.Equal(activite, EncadrementRegles.ActiviteParRole(role));

    [Fact]
    public void v101_Horaire_de_la_semaine_le_plus_tenu_du_lundi_au_vendredi()
    {
        var l = new DateOnly(2026, 12, 7);
        var t = EncadrementStatuts.Travail;
        Assert.Equal(2, EncadrementRegles.HoraireDeLaSemaine(
        [
            (l, 1, t), (l.AddDays(1), 2, t), (l.AddDays(2), 2, t), (l.AddDays(3), null, EncadrementStatuts.Conge),
            (l.AddDays(5), 1, t), (l.AddDays(5).AddDays(0), 1, t),
        ]));
        Assert.Equal(1, EncadrementRegles.HoraireDeLaSemaine([(l, 1, t), (l.AddDays(1), 2, t)]));
        Assert.Null(EncadrementRegles.HoraireDeLaSemaine([(l, null, EncadrementStatuts.Repos)]));
    }
}
