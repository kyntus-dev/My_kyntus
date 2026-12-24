using Conge.Domain.Entities;
using Xunit;

namespace Conge.UnitTests;

/// <summary>
/// v105 — Compteur cumulé : 1,5 jour par mois complet depuis l'ancienneté (au plus tôt depuis le début
/// de l'historique HTEL), bonus d'ancienneté acquis mois par mois, pas de remise à zéro au 1er janvier.
/// </summary>
public class CompteurCumuleV105Tests
{
    private static readonly DateOnly Historique = new(2025, 1, 1);

    [Theory]
    [InlineData("2025-08-10", "2026-08-10", 18.0)]   // 1 an
    [InlineData("2025-08-10", "2026-09-10", 19.5)]   // 1 an et 1 mois
    [InlineData("2025-08-10", "2026-10-10", 21.0)]   // 1 an et 2 mois
    [InlineData("2025-08-10", "2026-12-01", 22.5)]   // 15 mois complets (cas d'Omar au 01/12/2026)
    [InlineData("2025-08-10", "2025-09-09", 0.0)]    // moins d'un mois
    [InlineData("2027-01-01", "2026-12-01", 0.0)]    // pas encore arrivé
    public void Un_jour_et_demi_par_mois_complet(string anciennete, string aujourdhui, double attendu) =>
        Assert.Equal(attendu, CompteurConges.Acquis(DateOnly.Parse(anciennete), Historique, DateOnly.Parse(aujourdhui), false));

    [Fact]
    public void V187_le_compteur_part_de_l_anciennete_meme_avant_l_historique()
    {
        // Arrivé le 11/02/2015 : le compteur part de sa date d'ancienneté (plus du début de l'historique HTEL).
        var anc = new DateOnly(2015, 2, 11);
        Assert.Equal(anc, CompteurConges.Depart(anc, Historique));
        // 141 mois × 1,5 j + bonus d'ancienneté (1 tranche dès 2020, 2 dès 2025), sans plafond.
        Assert.Equal(224.5, CompteurConges.Acquis(anc, Historique, new DateOnly(2026, 12, 1), false));
    }

    [Fact]
    public void Mineur_deux_jours_par_mois() =>
        Assert.Equal(24.0, CompteurConges.Acquis(new DateOnly(2025, 3, 1), Historique, new DateOnly(2026, 3, 1), true));

    [Theory]
    [InlineData("2025-01-31", "2025-02-28", 1)]
    [InlineData("2025-01-31", "2025-02-27", 0)]
    [InlineData("2025-08-10", "2026-12-01", 15)]
    [InlineData("2025-08-10", "2026-12-10", 16)]
    [InlineData("2026-01-01", "2026-01-01", 0)]
    public void Mois_complets(string debut, string fin, int attendu) =>
        Assert.Equal(attendu, CompteurConges.MoisComplets(DateOnly.Parse(debut), DateOnly.Parse(fin)));

    [Fact]
    public void La_ligne_de_l_annee_porte_le_restant_cumule()
    {
        // Omar : 22,5 acquis ; 3 j pris en 2025, 8 j en 2026 → la ligne 2026 vaut 22,5 − 3 = 19,5, restant 11,5.
        var ligne2026 = SoldeConge.Initialiser(Guid.NewGuid(), 18, 2026);
        ligne2026.DeduireJoursDejaPris(8);
        ligne2026.AppliquerCompteur(22.5 - 3);
        Assert.Equal(11.5, ligne2026.SoldeRestant);
        Assert.False(ligne2026.ASufficament(12));
        Assert.True(ligne2026.ASufficament(11.5));

        ligne2026.AppliquerCompteur(-2); // repris de l'historique au-delà de l'acquis : négatif possible
        Assert.Equal(-10, ligne2026.SoldeRestant);
    }
}
