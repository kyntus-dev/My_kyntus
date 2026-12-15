using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Infrastructure.Services.Encadrement;
using Planning.Infrastructure.Services.Pointage;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v151 — Planning managérial : e-mail à la publication (arrivée, pause, congé), lu par le pointage et le
/// tableau de présence comme planning de référence (après le planning IT).
/// </summary>
public class PlanningManagerialV151Tests
{
    private static readonly Dictionary<int, HoraireEncadrementDto> Horaires = new()
    {
        [1] = new HoraireEncadrementDto(1, "Matin", "09:00", "19:00", 1, 0, 0, "13:00"),
    };

    [Fact]
    public void Ligne_email_travail_avec_arrivee_et_pause()
    {
        var r = PlanningEncadrementService.LigneEmail(new CaseEncadrementDto("2026-12-14", 1, EncadrementStatuts.Travail, false), Horaires);
        Assert.Equal(new DateOnly(2026, 12, 14), r.Date);
        Assert.Equal("09:00", r.StartTime);
        Assert.Equal("13:00", r.BreakTime);
        Assert.False(r.IsOnLeave);
    }

    [Fact]
    public void Ligne_email_heures_saisies_a_la_main()
    {
        var r = PlanningEncadrementService.LigneEmail(new CaseEncadrementDto("2026-12-14", 1, EncadrementStatuts.Travail, true, "10:30", "18:00"), Horaires);
        Assert.Equal("10:30", r.StartTime);
    }

    [Fact]
    public void Ligne_email_conge_et_repos()
    {
        Assert.True(PlanningEncadrementService.LigneEmail(new CaseEncadrementDto("2026-12-15", null, EncadrementStatuts.Conge, false), Horaires).IsOnLeave);
        var repos = PlanningEncadrementService.LigneEmail(new CaseEncadrementDto("2026-12-19", null, EncadrementStatuts.Repos, false), Horaires);
        Assert.Equal(string.Empty, repos.StartTime);
        Assert.Null(repos.BreakTime);
    }

    [Theory]
    [InlineData(EncadrementStatuts.Travail, PlanningItStatuts.Travail)]
    [InlineData(EncadrementStatuts.Repos, PlanningItStatuts.Repos)]
    [InlineData(EncadrementStatuts.Conge, PlanningItStatuts.Conge)]
    [InlineData(EncadrementStatuts.Ferie, null)]
    [InlineData("", null)]
    public void Statut_pour_le_pointage(string statut, string? attendu) =>
        Assert.Equal(attendu, PointageQueryService.StatutManagerial(statut));

    [Fact]
    public void Planning_du_jour_managerial()
    {
        var p = RegimeResolver.PlanningDuJourManagerial(PlanningItStatuts.Travail, new TimeOnly(9, 0), null, new DateOnly(2026, 12, 14), 80)!;
        Assert.Equal(new TimeOnly(9, 0), p.Debut);
        Assert.Equal(PlanningSources.PlanningManagerial, p.Source);
        Assert.True(RegimeResolver.PlanningDuJourManagerial(PlanningItStatuts.Conge, null, null, new DateOnly(2026, 12, 15), 80)!.Conge);
        Assert.Null(RegimeResolver.PlanningDuJourManagerial(PlanningItStatuts.Repos, null, null, new DateOnly(2026, 12, 19), 80));
    }
}
