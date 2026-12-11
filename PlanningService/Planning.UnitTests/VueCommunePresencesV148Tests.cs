using Planning.Infrastructure.Services.Presence;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v148 — Tableau des présences, vue commune : tous les pilotes ; hors pilotes, strictement par rôle :
/// superviseur → les référents techniques de son périmètre ; RP → les superviseurs et référents de son périmètre.
/// </summary>
public class VueCommunePresencesV148Tests
{
    [Theory]
    [InlineData("Superviseur", "Pilote", false, true)]
    [InlineData("Superviseur", "Référent technique", true, true)]
    [InlineData("Superviseur", "Coach", true, true)]
    [InlineData("Superviseur", "Référent technique", false, false)]
    [InlineData("Superviseur", "Qualiticien", true, true)]        // v150 : ses qualiticiens (cas de Faycal)
    [InlineData("Superviseur", "Formateur", true, true)]
    [InlineData("Superviseur", "EquipeFormation", true, true)]
    [InlineData("Superviseur", "Qualiticien", false, false)]
    [InlineData("Superviseur", "Superviseur", true, false)]
    [InlineData("Superviseur", "RH", true, false)]
    [InlineData("Chef de projet", "Superviseur", true, true)]
    [InlineData("RP", "Référent technique", true, true)]
    [InlineData("RP", "Superviseur", false, false)]
    [InlineData("RP", "Qualiticien", true, false)]
    [InlineData("RP", "Formateur", true, false)]
    [InlineData("RP", "Chef de projet", true, false)]
    [InlineData("RP", "Employee", false, true)]
    public void Regle_stricte_par_role(string lecteur, string ligne, bool dansPerimetre, bool attendu)
        => Assert.Equal(attendu, VueCommunePresences.Garder(lecteur, ligne, dansPerimetre));

    [Theory]
    [InlineData("Chef de projet", true)]
    [InlineData("RP", true)]
    [InlineData("Superviseur", true)]
    [InlineData("Admin", false)]
    [InlineData("RH", false)]
    [InlineData("Référent technique", false)]
    [InlineData("Pilote", false)]
    public void Lecteurs_concernes_meme_avec_portee_globale(string role, bool attendu)
        => Assert.Equal(attendu, VueCommunePresences.ConcerneVueCommune(role));
}
