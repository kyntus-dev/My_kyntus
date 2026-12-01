using Conge.Domain.Entities;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v107 — Le compteur cumulé part au plus tard du 1er janvier de l'année précédente, même si seul
/// l'historique HTEL de l'année en cours est repris : un agent arrivé l'an dernier cumule depuis son
/// ancienneté.
/// </summary>
public class CompteurDebutEffectifV107Tests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 1);

    [Fact]
    public void Historique_de_cette_annee_seulement_recule_a_l_an_dernier() =>
        Assert.Equal(new DateOnly(2025, 1, 1), CompteurConges.DebutEffectif(new DateOnly(2026, 1, 1), Aujourdhui));

    [Fact]
    public void Historique_plus_ancien_conserve() =>
        Assert.Equal(new DateOnly(2023, 1, 1), CompteurConges.DebutEffectif(new DateOnly(2023, 1, 1), Aujourdhui));

    [Fact]
    public void Cas_Omar_vingt_deux_jours_et_demi()
    {
        // Ancienneté 10/08/2025, historique HTEL repris pour 2026 seulement.
        var debut = CompteurConges.DebutEffectif(new DateOnly(2026, 1, 1), Aujourdhui);
        var anc = new DateOnly(2025, 8, 10);
        Assert.Equal(anc, CompteurConges.Depart(anc, debut));
        Assert.Equal(15, CompteurConges.MoisComplets(CompteurConges.Depart(anc, debut), Aujourdhui));
        Assert.Equal(22.5, CompteurConges.Acquis(anc, debut, Aujourdhui, false));
        // Restant affiché : 22,5 − 8 jours pris = 14,5.
        Assert.Equal(14.5, CompteurConges.Acquis(anc, debut, Aujourdhui, false) - 8);
    }

    [Fact]
    public void Arrive_cette_annee_inchange()
    {
        var debut = CompteurConges.DebutEffectif(new DateOnly(2026, 1, 1), Aujourdhui);
        var anc = new DateOnly(2026, 3, 1);
        Assert.Equal(13.5, CompteurConges.Acquis(anc, debut, Aujourdhui, false)); // 9 mois
    }
}
