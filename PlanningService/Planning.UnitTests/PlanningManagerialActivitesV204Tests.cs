using Planning.Domain.Entities;
using Planning.Infrastructure.Services.Encadrement;
using Xunit;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.UnitTests;

/// <summary>v204 — Planning managérial par activité (équipe Kyntus Bytel) : chacun tourne dans son activité.</summary>
public class PlanningManagerialActivitesV204Tests
{
    private static readonly DateOnly Lundi = new(2027, 1, 18); // semaine sans férié

    private static G.Horaire H(int id, string activite, int heure, int min) =>
        new(id, new TimeOnly(heure, 0), new TimeOnly(heure + 9, 0), min, 0, id, activite);

    private static readonly List<G.Horaire> Bytel =
    [
        H(1, "Support technicien", 8, 2), H(2, "Support technicien", 9, 1), H(3, "Support technicien", 10, 1), H(4, "Support technicien", 11, 1),
        H(5, "Malfaçons", 8, 1), H(6, "Malfaçons", 11, 1),
        H(7, "Tickets qualité", 8, 1), H(8, "Tickets qualité", 11, 1),
        H(9, "Superviseurs", 9, 1),
    ];

    private static List<G.Membre> Equipe() =>
    [
        .. Enumerable.Range(1, 5).Select(u => new G.Membre(u, u % 2 + 1, null, EncadrementSamedi.Groupe, "support technicien ")),
        new(6, 1, null, EncadrementSamedi.Groupe, "Malfaçons"), new(7, 2, null, EncadrementSamedi.Groupe, "Malfaçons"),
        new(8, 1, null, EncadrementSamedi.Groupe, "Tickets qualité"), new(9, 2, null, EncadrementSamedi.Groupe, "Tickets qualité"),
        new(10, 1, null, EncadrementSamedi.Jamais, "Superviseurs"), new(11, 1, null, EncadrementSamedi.Jamais, "Superviseurs"),
    ];

    private static G.Resultat Generer(List<G.Membre> membres, List<G.Horaire> horaires, params G.CaseFigee[] figees) =>
        G.GenererParActivite(Lundi, membres, horaires, new HashSet<(int UserId, DateOnly Jour)>(), figees, []);

    [Fact]
    public void Chaque_activite_a_ses_horaires_et_son_nombre()
    {
        var r = Generer(Equipe(), Bytel);
        Assert.Empty(r.Alertes);
        foreach (var jour in G.Jours(Lundi).Take(5))
        {
            int N(int h) => r.Cases.Count(c => c.Jour == jour && c.HoraireId == h);
            Assert.Equal("2,1,1,1,1,1,1,1,2", string.Join(",", Enumerable.Range(1, 9).Select(N)));
        }
        Assert.True(r.Cases.Where(c => c.UserId <= 5 && c.HoraireId != null).All(c => c.HoraireId <= 4));
        Assert.True(r.Cases.Where(c => c.UserId is 6 or 7 && c.HoraireId != null).All(c => c.HoraireId is 5 or 6));
        Assert.True(r.Cases.Where(c => c.UserId >= 10 && c.Jour < Lundi.AddDays(5)).All(c => c.HoraireId == 9));
    }

    [Fact]
    public void La_rotation_reste_dans_l_activite()
    {
        var r = Generer(Equipe(), Bytel);
        var malfacons = r.Cases.Where(c => c.UserId == 6 && c.Jour < Lundi.AddDays(5)).OrderBy(c => c.Jour).Select(c => c.HoraireId).ToList();
        for (var i = 1; i < malfacons.Count; i++) Assert.NotEqual(malfacons[i - 1], malfacons[i]);
    }

    [Fact]
    public void Case_corrigee_vers_une_autre_activite_gardee_et_comptee()
    {
        // Mardi, la personne 1 (Support) est mise à la main sur Malfaçons 8h, et la 6 est en congé saisi à la main.
        var mardi = Lundi.AddDays(1);
        var r = Generer(Equipe(), Bytel, new G.CaseFigee(1, mardi, 5, EncadrementStatuts.Travail), new G.CaseFigee(6, mardi, null, EncadrementStatuts.Conge));
        Assert.Equal(5, r.Cases.Single(c => c.UserId == 1 && c.Jour == mardi).HoraireId);
        Assert.Equal(6, r.Cases.Single(c => c.UserId == 7 && c.Jour == mardi).HoraireId);
        Assert.True(r.Alertes.All(a => a.HoraireId <= 4)); // il manque une personne au Support, pas aux Malfaçons
        Assert.Single(r.Alertes);
    }

    [Fact]
    public void Horaire_fixe_prime_et_sans_activite_un_horaire_quand_meme()
    {
        var gens = Equipe();
        gens.Add(new G.Membre(12, 1, 9, EncadrementSamedi.Jamais, "Malfaçons"));
        gens.Add(new G.Membre(13, 1, null, EncadrementSamedi.Jamais));
        var r = Generer(gens, Bytel);
        Assert.Equal(9, r.Cases.Single(c => c.UserId == 12 && c.Jour == Lundi).HoraireId);
        var sans = r.Cases.Single(c => c.UserId == 13 && c.Jour == Lundi);
        Assert.NotNull(sans.HoraireId); // v211 : jamais « présent » sans horaire.
        Assert.Equal(EncadrementStatuts.Travail, sans.Statut);
    }

    [Fact]
    public void Sans_activite_resultat_identique_a_avant()
    {
        var horaires = Bytel.Take(4).Select(h => h with { Activite = null }).ToList();
        var gens = Equipe().Select(m => m with { Activite = null }).ToList();
        var avant = G.Generer(Lundi, gens, horaires, new HashSet<(int UserId, DateOnly Jour)>(), [], []);
        var apres = Generer(gens, horaires);
        Assert.Equal(string.Join("|", avant.Cases), string.Join("|", apres.Cases));
        Assert.Equal(avant.OuvertureId, apres.OuvertureId);
    }

    [Fact]
    public void Une_ouverture_et_une_fin_par_activite()
    {
        var (ouvertures, fins) = G.ExtremesParActivite(Bytel);
        Assert.Equal("1,5,7", string.Join(",", ouvertures.OrderBy(x => x)));
        Assert.Equal("4,6,8", string.Join(",", fins.OrderBy(x => x)));
    }
}
