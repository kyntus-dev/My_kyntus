using Planning.Domain.Enums;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v99 — Samedis travaillés d'un agent, lus par le module Congés pour ne décompter un samedi que s'il est
/// travaillé. Mêmes règles que la génération : mode du samedi, groupe G1 / G2, postes hors production.
/// </summary>
public class CalendrierSamediAgentV99Tests
{
    // Décembre 2026 : samedis 5, 12, 19, 26 ; 19/12 = G2, 26/12 = G1 (alternance v92).
    private static readonly DateOnly Du = new(2026, 12, 1);
    private static readonly DateOnly Au = new(2026, 12, 31);
    private static IEnumerable<DateOnly> Dates(CalendrierSamediAgent.Resultat r) => r.Samedis.Select(s => s.Samedi);

    [Fact]
    public void Un_samedi_sur_deux_suit_le_groupe_de_l_agent()
    {
        var g1 = CalendrierSamediAgent.Calculer("Pilote", 7, (int)SaturdayWorkMode.AlternatingFullDay, 2, 1, Du, Au);
        var g2 = CalendrierSamediAgent.Calculer("Pilote", 7, (int)SaturdayWorkMode.AlternatingFullDay, 2, 2, Du, Au);

        foreach (var s in Dates(g1)) Assert.Equal(1, AlternanceSamedi.GroupePourSemaine(s));
        foreach (var s in Dates(g2)) Assert.Equal(2, AlternanceSamedi.GroupePourSemaine(s));
        Assert.Equal(4, g1.Samedis.Count + g2.Samedis.Count);          // les 4 samedis, partagés sans recouvrement
        Assert.Empty(Dates(g1).Intersect(Dates(g2)));
        Assert.Contains(new DateOnly(2026, 12, 26), Dates(g1));
        Assert.Contains(new DateOnly(2026, 12, 19), Dates(g2));
        Assert.All(g1.Samedis, s => Assert.Equal(1.0, s.Fraction));
        Assert.Equal("un samedi sur deux, groupe G1", g1.Regle);
    }

    [Fact]
    public void Tous_les_samedis_en_demi_journee()
    {
        var r = CalendrierSamediAgent.Calculer("Pilote", 7, (int)SaturdayWorkMode.EveryHalfDay, 2, 1, Du, Au);
        Assert.Equal(4, r.Samedis.Count);
        Assert.All(r.Samedis, s => Assert.Equal(0.5, s.Fraction));
    }

    [Fact]
    public void Niveau_un_sans_choix_du_superviseur_travaille_tous_les_samedis_en_demi_journee()
    {
        Assert.Equal((int)SaturdayWorkMode.EveryHalfDay, CalendrierSamediAgent.ModeEffectif(null, 1));
        Assert.Equal((int)SaturdayWorkMode.AlternatingFullDay, CalendrierSamediAgent.ModeEffectif(null, 3));
        Assert.Equal((int)SaturdayWorkMode.AlternatingFullDay, CalendrierSamediAgent.ModeEffectif((int)SaturdayWorkMode.AlternatingFullDay, 1));
        Assert.Equal(4, CalendrierSamediAgent.Calculer("Pilote", 7, null, 1, null, Du, Au).Samedis.Count);
    }

    [Theory]
    [InlineData("Superviseur")]
    [InlineData("Référent technique")]
    [InlineData("RP")]
    [InlineData("RH")]
    [InlineData("Support IT")]
    public void Poste_hors_production_ne_travaille_aucun_samedi(string role)
        => Assert.Empty(CalendrierSamediAgent.Calculer(role, 7, (int)SaturdayWorkMode.AlternatingFullDay, 3, 1, Du, Au).Samedis);

    [Fact]
    public void Sans_service_ou_sans_groupe_aucun_samedi_comme_avant()
    {
        Assert.Empty(CalendrierSamediAgent.Calculer("Pilote", null, null, 2, 1, Du, Au).Samedis);
        Assert.Empty(CalendrierSamediAgent.Calculer("Pilote", 7, (int)SaturdayWorkMode.AlternatingFullDay, 2, null, Du, Au).Samedis);
    }

    [Fact]
    public void Periode_sans_samedi_ou_inversee()
    {
        Assert.Empty(CalendrierSamediAgent.Calculer("Pilote", 7, null, 1, 1, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 11)).Samedis);
        var inv = CalendrierSamediAgent.Calculer("Pilote", 7, null, 1, 1, Au, Du);
        Assert.Equal(4, inv.Samedis.Count);
    }

    [Fact]
    public void Passage_d_annee_un_samedi_sur_deux_sans_double_samedi()
    {
        // 26/12/2026 (G1), 02/01/2027 (G2), 09/01/2027 (G1) : alternance continue de la v92.
        var r = CalendrierSamediAgent.Calculer("Pilote", 7, (int)SaturdayWorkMode.AlternatingFullDay, 2, 1,
            new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 10));
        Assert.Equal(new[] { new DateOnly(2026, 12, 26), new DateOnly(2027, 1, 9) }, Dates(r).ToArray());
    }
}
