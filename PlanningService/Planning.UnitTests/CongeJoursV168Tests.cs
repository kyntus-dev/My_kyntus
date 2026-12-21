using Planning.Application.Presence;
using Planning.Domain.Enums;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v168 — Un congé payé ne couvre ni le dimanche, ni un samedi où l'agent n'était pas planifié, ni un jour férié :
/// ces jours-là, ni « CP » au tableau de présence, ni jour de congé compté en paie.
/// </summary>
public class CongeJoursV168Tests
{
    private static readonly DateOnly Jeudi = new(2026, 11, 26);
    private static readonly DateOnly Samedi = new(2026, 11, 28);
    private static readonly DateOnly Dimanche = new(2026, 11, 29);

    [Fact]
    public void Cp_du_lundi_au_vendredi_compte()
        => Assert.True(CongeJours.Compte(AbsenceType.CongesPayes, Jeudi, samediTravaille: false, ferie: false));

    [Fact]
    public void Cp_le_dimanche_ne_compte_jamais()
        => Assert.False(CongeJours.Compte(AbsenceType.CongesPayes, Dimanche, samediTravaille: true, ferie: false));

    [Fact]
    public void Cp_le_samedi_seulement_si_l_agent_etait_planifie()
    {
        Assert.False(CongeJours.Compte(AbsenceType.CongesPayes, Samedi, samediTravaille: false, ferie: false));
        Assert.True(CongeJours.Compte(AbsenceType.CongesPayes, Samedi, samediTravaille: true, ferie: false));
    }

    [Fact]
    public void Cp_un_jour_ferie_ne_compte_pas()
        => Assert.False(CongeJours.Compte(AbsenceType.CongesPayes, new DateOnly(2026, 11, 11), samediTravaille: false, ferie: true));

    [Theory]
    [InlineData(AbsenceType.ArretMaladie)]
    [InlineData(AbsenceType.Maternite)]
    [InlineData(AbsenceType.DeuilFamilial)]
    [InlineData(AbsenceType.CongesSansSolde)]
    [InlineData(AbsenceType.AbsenceAutorisee)]
    public void V178_les_autres_absences_ne_comptent_pas_un_week_end_off_ni_un_ferie(AbsenceType type)
    {
        Assert.True(CongeJours.Compte(type, Jeudi, samediTravaille: false, ferie: false));
        Assert.False(CongeJours.Compte(type, Samedi, samediTravaille: false, ferie: false));
        Assert.True(CongeJours.Compte(type, Samedi, samediTravaille: true, ferie: false));
        Assert.False(CongeJours.Compte(type, Dimanche, samediTravaille: false, ferie: false));
        Assert.True(CongeJours.Compte(type, Dimanche, samediTravaille: true, ferie: false));   // planifié ce dimanche
        Assert.False(CongeJours.Compte(type, new DateOnly(2026, 11, 11), samediTravaille: false, ferie: true));
    }
}
