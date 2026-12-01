using System.Net;
using Conge.Domain.Entities;
using Conge.Domain.Enums;
using Conge.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Conge.CharacterizationTests;

/// <summary>v95 — Reprise de l'historique HTEL : règles du congé repris et accès réservé.</summary>
public class ImportHtelV95Tests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ImportHtelV95Tests(WebApplicationFactory<Program> factory)
    {
        _client = factory.WithWebHostBuilder(b => b.UseEnvironment("Testing")).CreateClient();
    }

    [Fact]
    public void Conge_repris_est_valide_avec_les_jours_HTEL_meme_dans_le_passe()
    {
        var employe = Guid.NewGuid();
        var rh = Guid.NewGuid();
        // Un seul jour (du = au), dans le passé : refusé à la saisie, accepté pour un congé déjà pris.
        var d = DemandeConge.ImporterHistoriqueHtel(employe, Guid.Empty, new DateTime(2026, 3, 23), new DateTime(2026, 3, 23), 1, ImportCongesHtelService.Motif, rh, "RH Test");

        Assert.Equal(StatutDemande.Validee, d.Statut);
        Assert.Equal(TypeConge.Annuel, d.TypeConge);
        Assert.Equal(1, d.NombreJours);
        Assert.Equal(rh, d.RhDecideurId);
        var decision = Assert.Single(d.Decisions);
        Assert.Equal(DemandeCongeDecisionActions.ImportHtel, decision.Action);
        Assert.Empty(d.DomainEvents); // ni planning, ni notification
    }

    [Fact]
    public void Solde_peut_devenir_negatif_pour_des_jours_deja_pris_mais_pas_pour_une_demande()
    {
        var solde = SoldeConge.Initialiser(Guid.NewGuid(), 18, 2026);
        solde.DeduireJoursDejaPris(20);
        Assert.Equal(-2, solde.SoldeRestant);
        Assert.Throws<Conge.Domain.Exceptions.SoldeInsuffisantException>(() => solde.DeduireSolde(1));
    }

    [Theory]
    [InlineData("EL MAHI Omar", "el mahi omar")]
    [InlineData("ER-RACHEDY  Fatima Zahra", "er rachedy fatima zahra")]
    [InlineData("BENHEDDOU Chaïmae", "benheddou chaimae")]
    public void Noms_compares_sans_accents_ni_ponctuation(string brut, string attendu) =>
        Assert.Equal(attendu, ImportCongesHtelService.Normaliser(brut));

    [Theory]
    [InlineData("/api/conges/import-htel/apercu")]
    public async Task Apercu_sans_jeton_est_refuse(string url)
    {
        var r = await _client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
