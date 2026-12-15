using Planning.Infrastructure.Services.Presence;
using Xunit;
using D = Planning.Infrastructure.Services.Encadrement.DroitsManagerial;

namespace Planning.UnitTests;

/// <summary>
/// v146 — Vue commune du tableau des présences et planning managérial : tous les pilotes ; l'encadrement selon
/// le périmètre et le rang (superviseur : ses référents ; RP : ses superviseurs et référents ; Admin : tout).
/// </summary>
public class VisibiliteRangV146Tests
{
    [Theory]
    [InlineData("Superviseur", "Pilote", false, true)]          // tous les pilotes de l'entreprise
    [InlineData("Superviseur", "Employee", false, true)]
    [InlineData("Superviseur", "Référent technique", true, true)] // ses référents
    [InlineData("Superviseur", "Référent technique", false, false)]
    [InlineData("Superviseur", "Superviseur", true, false)]      // jamais un égal
    [InlineData("Superviseur", "Chef de projet", true, false)]     // ni un supérieur
    [InlineData("Superviseur", "Qualiticien", true, true)]       // v150 : ses qualiticiens et formateurs
    [InlineData("Superviseur", "Qualiticien", false, false)]
    [InlineData("Chef de projet", "Superviseur", true, true)]      // RP : ses superviseurs
    [InlineData("Chef de projet", "Référent technique", true, true)]
    [InlineData("Chef de projet", "Superviseur", false, false)]
    [InlineData("Chef de projet", "Chef de projet", true, false)]
    [InlineData("Chef de projet", "Pilote", false, true)]
    public void Vue_commune_des_presences(string lecteur, string ligne, bool dansPerimetre, bool attendu)
        => Assert.Equal(attendu, VueCommunePresences.Garder(lecteur, ligne, dansPerimetre));

    private static D.Lecteur L(string role, int id = 1, bool global = false, int[]? perimetre = null) =>
        new(id, role, global, new HashSet<int>(perimetre ?? [10]), new HashSet<int>(), new HashSet<int>());

    private static readonly IReadOnlySet<int> Meme = new HashSet<int> { 10 };
    private static readonly IReadOnlySet<int> Autre = new HashSet<int> { 99 };

    [Fact]
    public void Planning_managerial_superviseur_voit_sa_ligne_et_ses_referents()
    {
        var sup = L("Superviseur");
        Assert.True(D.VoitLigne(sup, D.Encadrement, 1, Autre, D.Categorie.Superviseur));     // sa ligne
        Assert.True(D.VoitLigne(sup, D.Encadrement, 2, Meme, D.Categorie.Referent));
        Assert.False(D.VoitLigne(sup, D.Encadrement, 3, Meme, D.Categorie.Superviseur));     // un autre superviseur
        Assert.False(D.VoitLigne(sup, D.Encadrement, 4, Meme, D.Categorie.ChefDeProjet));
        Assert.False(D.VoitLigne(sup, D.Encadrement, 5, Autre, D.Categorie.Referent));       // hors périmètre
    }

    [Fact]
    public void Planning_managerial_rp_voit_superviseurs_et_referents_de_son_perimetre()
    {
        var rp = L("Chef de projet");
        Assert.True(D.VoitLigne(rp, D.Encadrement, 2, Meme, D.Categorie.Superviseur));
        Assert.True(D.VoitLigne(rp, D.Encadrement, 3, Meme, D.Categorie.Referent));
        Assert.False(D.VoitLigne(rp, D.Encadrement, 4, Meme, D.Categorie.ChefDeProjet));
        Assert.False(D.VoitLigne(rp, D.Encadrement, 5, Autre, D.Categorie.Superviseur));
    }

    [Fact]
    public void Planning_managerial_admin_et_vue_globale_voient_tout()
    {
        Assert.True(D.VoitLigne(L("Admin"), D.Encadrement, 9, Autre, D.Categorie.ChefDeProjet));
        Assert.True(D.VoitLigne(L("RH", global: true), D.Encadrement, 9, Autre, D.Categorie.ChefDeProjet));
    }
}
