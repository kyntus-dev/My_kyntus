using Glpi.API.Controllers;
using Glpi.API.Donnees;

namespace Glpi.Tests;

/// <summary>Alertes mail v93d : détection des mots-clés (aucun accès à GLPI ni envoi de mail).</summary>
public class DetectionAlertesTests
{
    private static IReadOnlyList<string> Trouves(string titre, string contenu = "") =>
        DetectionAlertes.MotsTrouves(
            DetectionAlertes.Normaliser(titre + " " + DetectionAlertes.TexteBrut(contenu)),
            DetectionAlertes.MotsClesParDefaut);

    [Theory]
    [InlineData("Entrée collaborateur - Agent Casa", "entrée collaborateur")]
    [InlineData("ENTREE COLLABORATEUR lundi", "entrée collaborateur")]
    [InlineData("Sortie de M. Alami", "sortie")]
    [InlineData("Sorties du mois", "sortie")]
    [InlineData("Départ de Mme X", "départ")]
    [InlineData("depart de Mme X", "départ")]
    [InlineData("Demande de formation Excel", "formation")]
    [InlineData("Arrivée nouvel agent", "arrivée")]
    [InlineData("Nouveau collaborateur à équiper", "nouveau collaborateur")]
    public void Trouve_les_mots_cles_sans_accents_ni_majuscules(string titre, string attendu) =>
        Assert.Contains(attendu, Trouves(titre));

    [Theory]
    [InlineData("Imprimante en panne")]
    [InlineData("Problème de sortieRH sur le portail")]
    [InlineData("Reformatage du PC")]
    [InlineData("Entrée du bâtiment : badge")]
    public void Ignore_les_tickets_sans_mot_cle_entier(string titre) =>
        Assert.Empty(Trouves(titre));

    [Fact]
    public void Lit_la_description_HTML_encodee_par_GLPI()
    {
        const string contenu = "&lt;p&gt;Bonjour,&lt;/p&gt;&lt;p&gt;merci de pr&amp;eacute;parer l&amp;#39;&lt;strong&gt;entr&amp;eacute;e collaborateur&lt;/strong&gt; de lundi.&lt;/p&gt;";
        var texte = DetectionAlertes.TexteBrut(contenu);
        Assert.DoesNotContain("<", texte);
        Assert.Contains("entrée collaborateur", texte);
        Assert.Contains("entrée collaborateur", Trouves("Demande", contenu));
    }

    [Fact]
    public void Plusieurs_mots_sont_rendus_une_fois_dans_l_ordre_du_reglage()
    {
        var t = Trouves("Formation puis sortie", "<p>Sortie prévue après la formation</p>");
        Assert.Equal(new[] { "sortie", "formation" }, t);
    }

    [Fact]
    public void Extrait_coupe_les_longues_descriptions()
    {
        Assert.Equal("abc", DetectionAlertes.Extrait("abc"));
        Assert.Equal(601, DetectionAlertes.Extrait(new string('x', 900)).Length);
    }

    [Fact]
    public void Adresses_valides_sans_doublon()
    {
        var l = GlpiAlertesController.Adresses(["omar.elmahi@kyntus.com", " OMAR.ELMAHI@kyntus.com ", "", "rh@kyntus.com"], out var inv);
        Assert.Null(inv);
        Assert.Equal(new[] { "omar.elmahi@kyntus.com", "rh@kyntus.com" }, l);
    }

    [Theory]
    [InlineData("omar.elmahi")]
    [InlineData("omar@kyntus")]
    [InlineData("Omar <omar@kyntus.com>")]
    public void Adresse_invalide_refusee(string adresse)
    {
        Assert.Null(GlpiAlertesController.Adresses([adresse], out var inv));
        Assert.Equal(adresse, inv);
    }
}
