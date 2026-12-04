using Conge.Infrastructure.Services;
using Xunit;
using P = Conge.Infrastructure.Services.PlanSynchroHtel;

namespace Conge.CharacterizationTests;

/// <summary>
/// v119 — Congés HTEL à venir : ajout des périodes absentes de MyKyntus, MyKyntus fait foi, aucun doublon,
/// retrait seulement des congés posés par la synchronisation que HTEL ne porte plus.
/// </summary>
public class SynchroHtelAVenirV119Tests
{
    private static readonly DateTime Aujourdhui = new(2026, 12, 4);
    private static readonly Guid Omar = Guid.NewGuid();
    private static readonly Guid Lea = Guid.NewGuid();

    private static P.Periode Per(int htel, Guid emp, string du, string au, double j = 2) =>
        new(htel, emp, "Agent " + htel, "HTEL " + htel, DateTime.Parse(du), DateTime.Parse(au), j, "planifie");

    private static P.Resultat Calculer(
        IReadOnlyList<P.Periode> aVenir, IReadOnlyList<P.Lien>? liens = null, IReadOnlyList<P.Demande>? demandes = null,
        IEnumerable<(int, DateTime, DateTime)>? autresCles = null, int derniereAnnee = 2027, IEnumerable<int>? fiches = null)
    {
        var cles = aVenir.Select(p => (p.HtelId, p.Du.Date, p.Au.Date)).Concat(autresCles ?? []).ToHashSet();
        var lues = (fiches ?? aVenir.Select(p => p.HtelId)).ToHashSet();
        return P.Calculer(aVenir, cles, lues, derniereAnnee, liens ?? [], demandes ?? [], Aujourdhui);
    }

    [Fact]
    public void Conge_HTEL_semaine_prochaine_absent_de_MyKyntus_ajoute()
    {
        var r = Calculer([Per(1, Omar, "2026-12-08", "2026-12-12", 5)]);
        Assert.Single(r.Ajouts);
        Assert.Equal(5, r.Ajouts[0].Jours);
        Assert.Empty(r.Retraits);
    }

    [Fact]
    public void Deja_synchronise_ou_deja_repris_jamais_en_double()
    {
        var p = Per(1, Omar, "2026-12-08", "2026-12-12");
        var r = Calculer([p], liens: [new(1, p.Du, p.Au, Guid.NewGuid(), Synchro: false)]);
        Assert.Empty(r.Ajouts);
        Assert.Equal(1, r.DejaPresents);
    }

    [Fact]
    public void Demande_MyKyntus_sur_ces_dates_fait_foi()
    {
        var r = Calculer([Per(1, Omar, "2026-12-08", "2026-12-12")],
            demandes: [new(Guid.NewGuid(), Omar, new DateTime(2026, 12, 11), new DateTime(2026, 12, 15))]);
        Assert.Empty(r.Ajouts);
        Assert.Single(r.DejaDansMyKyntus);
    }

    [Fact]
    public void Demande_d_un_autre_agent_ne_bloque_pas()
    {
        var r = Calculer([Per(1, Omar, "2026-12-08", "2026-12-12")],
            demandes: [new(Guid.NewGuid(), Lea, new DateTime(2026, 12, 8), new DateTime(2026, 12, 12))]);
        Assert.Single(r.Ajouts);
    }

    [Fact]
    public void Conge_retire_de_HTEL_retire_s_il_vient_de_la_synchronisation()
    {
        var demande = Guid.NewGuid();
        var r = Calculer([], liens: [new(1, new DateTime(2026, 12, 15), new DateTime(2026, 12, 16), demande, Synchro: true)], fiches: [1]);
        Assert.Single(r.Retraits);
        Assert.Equal(demande, r.Retraits[0].DemandeId);
    }

    [Fact]
    public void Historique_repris_a_la_main_jamais_retire()
    {
        var r = Calculer([], liens: [new(1, new DateTime(2026, 12, 15), new DateTime(2026, 12, 16), Guid.NewGuid(), Synchro: false)], fiches: [1]);
        Assert.Empty(r.Retraits);
    }

    [Fact]
    public void Conge_passe_ou_fiche_absente_de_la_reponse_jamais_retire()
    {
        var passe = new P.Lien(1, new DateTime(2026, 11, 20), new DateTime(2026, 11, 21), Guid.NewGuid(), true);
        var autreFiche = new P.Lien(2, new DateTime(2026, 12, 15), new DateTime(2026, 12, 16), Guid.NewGuid(), true);
        var r = Calculer([], liens: [passe, autreFiche], fiches: [1]);
        Assert.Empty(r.Retraits);
    }

    [Fact]
    public void Annee_suivante_non_lue_ses_conges_ne_sont_pas_retires()
    {
        var janvier = new P.Lien(1, new DateTime(2027, 1, 4), new DateTime(2027, 1, 8), Guid.NewGuid(), true);
        Assert.Empty(Calculer([], liens: [janvier], fiches: [1], derniereAnnee: 2026).Retraits);
        Assert.Single(Calculer([], liens: [janvier], fiches: [1], derniereAnnee: 2027).Retraits);
    }

    [Fact]
    public void Dates_changees_dans_HTEL_ancienne_retiree_nouvelle_ajoutee()
    {
        var ancienne = new P.Lien(1, new DateTime(2026, 12, 8), new DateTime(2026, 12, 12), Guid.NewGuid(), true);
        var r = Calculer([Per(1, Omar, "2026-12-09", "2026-12-12", 4)], liens: [ancienne],
            demandes: [new(ancienne.DemandeId, Omar, ancienne.Du, ancienne.Au)]);
        Assert.Single(r.Retraits);
        Assert.Single(r.Ajouts);
    }

    [Fact]
    public void Periodes_HTEL_qui_se_chevauchent_une_seule_reprise()
    {
        var r = Calculer([Per(1, Omar, "2026-12-08", "2026-12-12"), Per(1, Omar, "2026-12-10", "2026-12-11")]);
        Assert.Single(r.Ajouts);
        Assert.Single(r.Erreurs);
    }
}
