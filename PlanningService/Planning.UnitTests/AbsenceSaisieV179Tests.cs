using Planning.Application.Presence;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v179 — Un motif d'absence saisi à la main (souvent sur une période entière) ne compte pas un samedi ou un
/// dimanche où l'agent n'était pas planifié, ni un jour férié : même règle que les congés (v168 / v178).
/// </summary>
public class AbsenceSaisieV179Tests
{
    private static readonly DateOnly Jeudi = new(2026, 11, 26);
    private static readonly DateOnly Samedi = new(2026, 11, 28);
    private static readonly DateOnly Dimanche = new(2026, 11, 29);
    private static readonly DateOnly Ferie = new(2026, 11, 11);

    [Theory]
    [InlineData("AM")]
    [InlineData("CP")]
    [InlineData("ABS")]
    [InlineData("ABS N")]
    public void Ignore_le_week_end_non_planifie_et_les_feries(string code)
    {
        Assert.True(PresenceRegles.AbsenceHorsDecompte(code, Dimanche, jourPlanifie: false, pointe: false));
        Assert.True(PresenceRegles.AbsenceHorsDecompte(code, Ferie, jourPlanifie: true, pointe: false));
    }

    [Fact]
    public void Garde_la_semaine_et_le_samedi_planifie()
    {
        Assert.False(PresenceRegles.AbsenceHorsDecompte("AM", Jeudi, jourPlanifie: false, pointe: false));
        Assert.False(PresenceRegles.AbsenceHorsDecompte("AM", Samedi, jourPlanifie: true, pointe: false));
        Assert.False(PresenceRegles.AbsenceHorsDecompte("AM", Dimanche, jourPlanifie: true, pointe: false));
    }

    [Fact]
    public void Ne_touche_ni_aux_presences_ni_aux_jours_pointes()
    {
        Assert.False(PresenceRegles.AbsenceHorsDecompte("P", Samedi, jourPlanifie: false, pointe: false));
        Assert.False(PresenceRegles.AbsenceHorsDecompte("FOR", Samedi, jourPlanifie: false, pointe: false));
        Assert.False(PresenceRegles.AbsenceHorsDecompte(null, Samedi, jourPlanifie: false, pointe: false));
        Assert.False(PresenceRegles.AbsenceHorsDecompte("AM", Samedi, jourPlanifie: false, pointe: true));
    }

    /// <summary>v205 — Le motif d'absence non payée saisi un samedi par le responsable est gardé, planifié ou non.</summary>
    [Theory]
    [InlineData("AM", false)]
    [InlineData("ABS", false)]
    [InlineData("ABS N", false)]
    [InlineData("CSS", false)]
    [InlineData("MAT", false)]
    [InlineData("AR", false)]
    [InlineData("CP", true)]
    [InlineData("AT", true)]
    [InlineData("DF", true)]
    public void V205_samedi_non_planifie(string code, bool ignore)
    {
        Assert.Equal(ignore, PresenceRegles.AbsenceHorsDecompte(code, Samedi, jourPlanifie: false, pointe: false));
        // Samedi férié (15/08/2026) : toujours ignoré.
        Assert.True(PresenceRegles.AbsenceHorsDecompte(code, new DateOnly(2026, 8, 15), jourPlanifie: false, pointe: false));
    }
}
