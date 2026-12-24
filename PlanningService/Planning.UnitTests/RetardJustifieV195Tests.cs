using Planning.Application.Presence;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v195 — Retard autorisé ou absence partielle : le retard d'arrivée ne compte pas.</summary>
public class RetardJustifieV195Tests
{
    [Fact]
    public void Retard_autorise_ou_absence_partielle_justifie_l_arrivee()
    {
        Assert.True(PresenceRegles.ArriveeJustifiee(retardAutorise: true, absencePartielle: false));
        Assert.True(PresenceRegles.ArriveeJustifiee(retardAutorise: false, absencePartielle: true));
        Assert.False(PresenceRegles.ArriveeJustifiee(false, false));
    }

    [Fact]
    public void Retard_retenu_et_autorise()
    {
        var justifiee = PresenceRegles.ArriveeJustifiee(false, absencePartielle: true);
        Assert.Equal(0, PresenceRegles.RetardRetenu("P", 75, 0, justifiee, false));
        Assert.Equal(75, PresenceRegles.RetardAutorise("P", 75, 0, justifiee, false));
        // Le dépassement de pause reste compté s'il n'est pas autorisé.
        Assert.Equal(10, PresenceRegles.RetardRetenu("P", 75, 10, justifiee, false));
        // Sans justification : compté.
        Assert.Equal(85, PresenceRegles.RetardRetenu("P", 75, 10, false, false));
    }

    [Fact]
    public void Absence_partielle_pointee_est_une_presence()
    {
        Assert.True(PresenceRegles.PresentPartiellement(true, 2));
        Assert.False(PresenceRegles.PresentPartiellement(true, 0));
        Assert.False(PresenceRegles.PresentPartiellement(false, 4));
    }
}
