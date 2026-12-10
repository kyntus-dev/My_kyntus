using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Planning.Application.Presence;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services.Presence;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v125 — Reprise de l'historique du calendrier de présence HTEL (exemples tirés de la réponse réelle de
/// v2_api_commentaires.php : BALDE Abdoulaye, fiche 6825).
/// </summary>
public class PresencesHtelV125Tests
{
    private static JourneeHtel J(string date, string? code = null, string? libelle = null, string? commentaire = null,
        string? production = null, string[]? autorisations = null, string[]? signalements = null, string[]? autres = null,
        string? saisiPar = null, bool partielle = false, ElementPaieHtel? evp = null) =>
        new(DateOnly.Parse(date), code, libelle, partielle, commentaire, production, null, evp,
            autorisations ?? [], signalements ?? [], autres ?? [], saisiPar, null);

    [Fact]
    public void Formation_sans_absence_devient_FOR_avec_son_commentaire()
    {
        var c = HistoriqueHtel.VersPresence(J("2026-01-02", commentaire: "(ideal) Formation Appel Post Orange", autres: ["formation"]))!;
        Assert.Equal("FOR", c.Code);
        Assert.Equal("(ideal) Formation Appel Post Orange", c.Commentaire);
        Assert.Equal("HTEL", c.Auteur);
    }

    [Fact]
    public void Retard_autorise_coche_la_case_et_garde_le_motif()
    {
        var c = HistoriqueHtel.VersPresence(J("2026-01-15", commentaire: "(yassmina) (lamaissi.amjad) (ideal) Retard autorisé : Légalisation Contrat",
            autorisations: ["retard_autorise"]))!;
        Assert.Null(c.Code); // la journée garde son calcul (pointage)
        Assert.True(c.RetardAutorise);
        Assert.False(c.RetardPauseAutorise);
        Assert.Equal("Légalisation Contrat", c.MotifAutorisation);

        var p = HistoriqueHtel.VersPresence(J("2026-01-16", commentaire: "(ideal) Retard Pause matinée autorisé : récupérer casier judiciaire",
            autorisations: ["retard_pause_autorise"]))!;
        Assert.True(p.RetardPauseAutorise);
        Assert.Equal("récupérer casier judiciaire", p.MotifAutorisation);
    }

    [Fact]
    public void Codes_connus_repris_code_inconnu_jamais_devine()
    {
        Assert.Equal("REC", HistoriqueHtel.VersPresence(J("2026-06-06", "REC", "Recup"))!.Code);
        Assert.Equal("CP", HistoriqueHtel.VersPresence(J("2026-08-24", "CP", "Conges payes"))!.Code);
        var ar = HistoriqueHtel.VersPresence(J("2026-10-01", "AR", "ne travaille plus", saisiPar: "ideal"))!;
        Assert.Equal("AR", ar.Code);
        Assert.Equal("HTEL · ideal", ar.Auteur);

        var x = HistoriqueHtel.VersPresence(J("2026-03-02", "TT", "Télétravail"))!;
        Assert.Null(x.Code);
        Assert.Equal("TT", x.CodeInconnu);
        Assert.Contains("motif « TT — Télétravail » non repris", x.Commentaire);
    }

    [Fact]
    public void Signalement_devient_manquement_et_commentaire_production_garde()
    {
        var j = J("2026-06-22", production: "Bavardage en pleine production", signalements: ["avertissement"]);
        var m = Assert.Single(HistoriqueHtel.VersManquements(j));
        Assert.Equal("Avertissement (HTEL)", m.Type);
        Assert.Equal("Bavardage en pleine production", m.Commentaire);
        Assert.Equal("Production : Bavardage en pleine production", HistoriqueHtel.VersPresence(j)!.Commentaire);
    }

    [Fact]
    public void Hors_contrat_ni_motif_ni_autorisation_seulement_le_commentaire()
    {
        Assert.Null(HistoriqueHtel.VersPresence(J("2026-10-02", "AR", "ne travaille plus"), sousContrat: false));
        var c = HistoriqueHtel.VersPresence(J("2026-01-15", commentaire: "Retard autorisé : X", autorisations: ["retard_autorise"]), sousContrat: false)!;
        Assert.False(c.RetardAutorise);
        Assert.Equal("Retard autorisé : X", c.Commentaire);
    }

    [Fact]
    public void Auteur_reconnu_saisie_MyKyntus_jamais_confondue()
    {
        Assert.True(HistoriqueHtel.EstReprise("HTEL"));
        Assert.True(HistoriqueHtel.EstReprise(HistoriqueHtel.NomAuteur("ideal", new DateTime(2026, 10, 1, 15, 33, 48))));
        Assert.Equal("HTEL · ideal · 01/10/2026 15:33", HistoriqueHtel.NomAuteur("ideal", new DateTime(2026, 10, 1, 15, 33, 48)));
        Assert.False(HistoriqueHtel.EstReprise("BENALI Sara"));
        Assert.False(HistoriqueHtel.EstReprise("htel.admin@kyntus.com"));
    }

    // ── De bout en bout : base en mémoire, réponse HTEL simulée ──────────────────────────────────────

    private const string Reponse = """
        {"ok":true,"annee":2026,"agents":[
          {"id":6825,"nom":"BALDE Abdoulaye","journees":[
            {"date":"2026-01-02","absence":null,"absence_partielle":false,"commentaire":"(ideal) Formation Appel Post Orange","autorisations":[],"signalements":[],"autres":["formation"],"saisi_par":null,"saisi_le":null},
            {"date":"2026-01-15","absence":null,"commentaire":"(ideal) Retard autorisé : Légalisation Contrat","autorisations":["retard_autorise"],"signalements":[],"autres":[]},
            {"date":"2026-06-06","absence":{"code":"REC","libelle":"Recup"},"autorisations":[],"signalements":[],"autres":[]},
            {"date":"2026-06-22","absence":null,"commentaire_production":"Bavardage en pleine production","autorisations":[],"signalements":["avertissement"],"autres":[]},
            {"date":"2026-08-24","absence":{"code":"CP","libelle":"Conges payes"},"autorisations":[],"signalements":[],"autres":[]},
            {"date":"2026-10-01","absence":{"code":"AR","libelle":"ne travaille plus"},"saisi_par":"ideal","saisi_le":"2026-10-01 15:33:48","autorisations":[],"signalements":[],"autres":[]}
          ]},
          {"id":9999,"nom":"INCONNU Agent","journees":[{"date":"2026-02-02","absence":{"code":"CP","libelle":"Conges payes"}}]}
        ]}
        """;

    private sealed class Http(string json) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(json));

        private sealed class Handler(string json) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static async Task<AppDbContext> BaseAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        db.Users.Add(new User { Id = 1, FirstName = "Abdoulaye", LastName = "BALDE", Email = "a@x.ma", IdTechnicien = 6825 });
        db.UserHrProfiles.Add(new UserHrProfile { UserId = 1, DateEntree = new DateOnly(2025, 11, 3), DateSortie = new DateOnly(2026, 9, 30) });
        // Saisie MyKyntus existante : elle fait foi.
        db.PresenceJours.Add(new PresenceJour { UserId = 1, Jour = new DateOnly(2026, 8, 24), Code = "ABS", UpdatedBy = 7, UpdatedByNom = "BENALI Sara" });
        await db.SaveChangesAsync();
        return db;
    }

    private static ImportPresencesHtelService Service(AppDbContext db) =>
        new(db, new Http(Reponse), new ConfigurationBuilder().Build(), NullLogger<ImportPresencesHtelService>.Instance);

    [Fact]
    public async Task Apercu_ne_modifie_rien()
    {
        await using var db = await BaseAsync();
        var r = await Service(db).ExecuterAsync(2026, appliquer: false);
        Assert.False(r.Appliquee);
        Assert.Equal(2, r.AgentsHtel);
        Assert.Equal(1, r.AgentsRattaches);
        Assert.Equal(9999, Assert.Single(r.NonRattaches).HtelId);
        Assert.Equal(1, await db.PresenceJours.CountAsync());
        Assert.Empty(db.Avertissements);
    }

    [Fact]
    public async Task Reprise_puis_relance_identique_puis_annulation()
    {
        await using var db = await BaseAsync();
        var r = await Service(db).ExecuterAsync(2026, appliquer: true);

        // 02/01 FOR, 15/01 retard autorisé, 06/06 REC, 22/06 commentaire production : créés.
        // 24/08 : saisie MyKyntus gardée. 01/10 : après la sortie (30/09) → hors contrat, rien.
        Assert.Equal(4, r.JoursCrees);
        Assert.Equal(1, r.JoursDejaSaisisMyKyntus);
        Assert.Equal(1, r.JoursHorsContrat);
        Assert.Equal(1, r.ManquementsAjoutes);
        Assert.Equal("ABS", (await db.PresenceJours.SingleAsync(p => p.Jour == new DateOnly(2026, 8, 24))).Code);
        var formation = await db.PresenceJours.SingleAsync(p => p.Jour == new DateOnly(2026, 1, 2));
        Assert.Equal("FOR", formation.Code);
        Assert.Equal("HTEL", formation.UpdatedByNom);
        var retard = await db.PresenceJours.SingleAsync(p => p.Jour == new DateOnly(2026, 1, 15));
        Assert.True(retard.RetardAutorise);
        Assert.Equal("Légalisation Contrat", retard.MotifAutorisation);
        Assert.Equal("Avertissement (HTEL)", (await db.Avertissements.SingleAsync()).Type);
        Assert.NotEmpty(r.Exemples);

        var encore = await Service(db).ExecuterAsync(2026, appliquer: true);
        Assert.Equal(0, encore.JoursCrees + encore.JoursMisAJour + encore.JoursRetires + encore.ManquementsAjoutes);

        var annule = await Service(db).AnnulerAsync(2026);
        Assert.Equal(4, annule.Jours);
        Assert.Equal(1, annule.Manquements);
        Assert.Equal("BENALI Sara", (await db.PresenceJours.SingleAsync()).UpdatedByNom); // la saisie MyKyntus reste
    }

    [Fact]
    public async Task Periode_de_paie_validee_jamais_touchee()
    {
        await using var db = await BaseAsync();
        db.PaiePeriodeValidations.Add(new PaiePeriodeValidation
        {
            PeriodeDu = new DateOnly(2025, 12, 24), PeriodeAu = new DateOnly(2026, 1, 23), ValideParUserId = 7, ValideParNom = "RH",
        });
        await db.SaveChangesAsync();
        var r = await Service(db).ExecuterAsync(2026, appliquer: true);
        Assert.Equal(2, r.JoursPaieValidee); // 02/01 et 15/01
        Assert.False(await db.PresenceJours.AnyAsync(p => p.Jour == new DateOnly(2026, 1, 2)));
    }
}
