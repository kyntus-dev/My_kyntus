using Glpi.API.Donnees;

namespace Glpi.Tests;

/// <summary>Règles de calcul validées le 30/11/2026 (aucun accès à GLPI : données en mémoire).</summary>
public class CalculsTests
{
    private static readonly Dictionary<int, string> Lieux = new()
    {
        [1] = "Etage 1",
        [2] = "KYNTUS MOROCCO > Premier étage",
        [3] = "KYNTUS MOROCCO > Deuxième étage",
        [4] = "Etage 4",
        [5] = "KYNTUS MOROCCO > Sixième étage",
        [6] = "KYNTUS MOROCCO",
        [7] = "Etage 3",
        [8] = "KYNTUS MOROCCO > Troisième étage",
    };

    [Theory]
    [InlineData(1, "1")]
    [InlineData(2, "1")]
    [InlineData(3, "2")]
    [InlineData(4, "4")]
    [InlineData(5, "6")]
    [InlineData(7, "3")]
    [InlineData(8, "3")]
    [InlineData(6, "non-precise")]
    [InlineData(0, "sans-lieu")]
    [InlineData(999, "sans-lieu")]
    public void Etages_selon_la_correspondance_validee(int lieu, string attendu) =>
        Assert.Equal(attendu, Calculs.EtageDuLieu(lieu, Lieux));

    [Fact]
    public void Statuts_regroupes()
    {
        Assert.Equal("nouveau", Calculs.GroupeStatut(1));
        Assert.Equal("en-cours", Calculs.GroupeStatut(2));
        Assert.Equal("en-cours", Calculs.GroupeStatut(3));
        Assert.Equal("en-attente", Calculs.GroupeStatut(4));
        Assert.Equal("en-attente", Calculs.GroupeStatut(10));
        Assert.Equal("resolu", Calculs.GroupeStatut(5));
        Assert.Equal("clos", Calculs.GroupeStatut(6));
        Assert.True(Calculs.EstNonResolu(10));
        Assert.False(Calculs.EstNonResolu(5));
    }

    [Fact]
    public void Mediane_paire_impaire_vide()
    {
        Assert.Null(Calculs.Mediane([]));
        Assert.Equal(2.0, Calculs.Mediane([3, 1, 2]));
        Assert.Equal(2.5, Calculs.Mediane([4, 1, 2, 3]));
    }

    [Fact]
    public void Technicien_traitant_passage_en_resolu_puis_clos_puis_attribution()
    {
        var d = new DateTime(2026, 11, 2, 10, 0, 0);
        var i = new Instantane
        {
            Tickets = [],
            Categories = new Dictionary<int, string>(),
            Lieux = Lieux,
            MembresSupport = new Dictionary<int, string> { [7] = "A", [8] = "B" },
            Passages =
            [
                new PassageStatut(100, 6, 8, d.AddHours(2)), // clos par B
                new PassageStatut(100, 5, 7, d),             // résolu par A → A l'emporte
                new PassageStatut(101, 6, 8, d),             // seulement clos par B → B
                new PassageStatut(102, 5, null, d),          // auteur illisible → repli attribution
            ],
            Attribues = new Dictionary<int, int[]> { [102] = [7], [103] = [8] },
            LuLe = d,
        };
        var t = Calculs.TechniciensTraitants(i);
        Assert.Equal(7, t[100]);
        Assert.Equal(8, t[101]);
        Assert.Equal(7, t[102]);
        Assert.Equal(8, t[103]);
    }

    [Fact]
    public void Periode_bornes_incluses_par_jour()
    {
        var f = new FiltresGlpi(new DateTime(2026, 11, 1), new DateTime(2026, 12, 1));
        Assert.True(Calculs.DansPeriode(new DateTime(2026, 11, 30, 23, 59, 0), f));
        Assert.False(Calculs.DansPeriode(new DateTime(2026, 12, 1), f));
        Assert.False(Calculs.DansPeriode(null, f));
        Assert.Equal("jour", Calculs.Pas(f));
        var unJour = new FiltresGlpi(new DateTime(2026, 12, 2), new DateTime(2026, 12, 3));
        Assert.Equal("heure", Calculs.Pas(unJour));
        Assert.Equal(new DateTime(2026, 12, 2, 9, 0, 0), Calculs.DebutDuPas(new DateTime(2026, 12, 2, 9, 41, 7), "heure"));
        Assert.Equal("2026-12-02T09:00", Calculs.CleDuPas(new DateTime(2026, 12, 2, 9, 0, 0), "heure"));
        Assert.Equal("mois", Calculs.Pas(f with { Debut = new DateTime(2026, 1, 1) }));
    }
}
