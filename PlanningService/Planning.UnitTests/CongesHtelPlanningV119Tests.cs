using Kyntus.Messaging.Contracts;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// v119 — Congés HTEL à venir : un congé ordinaire garde son flux (régénération, notification) ; un congé
/// HTEL à venir marque seulement les journées concernées.
/// </summary>
public class CongesHtelPlanningV119Tests
{
    [Fact]
    public void Un_conge_ordinaire_n_est_pas_un_conge_HTEL_a_venir()
    {
        Assert.False(new CongeValideMessage().SynchroHtel);
        Assert.False(new CongeRefuseMessage().SynchroHtel);
    }

    [Fact]
    public void Journees_de_la_periode_incluses()
    {
        var jours = CongesHtelPlanning.JoursEntre(new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 12));
        Assert.Equal(5, jours.Count);
        Assert.Equal(new DateOnly(2026, 12, 8), jours[0]);
        Assert.Equal(new DateOnly(2026, 12, 12), jours[^1]);
    }

    [Fact]
    public void Periode_d_un_jour_et_dates_inversees()
    {
        Assert.Single(CongesHtelPlanning.JoursEntre(new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 8)));
        Assert.Equal(3, CongesHtelPlanning.JoursEntre(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 29)).Count);
    }

    [Fact]
    public void Periode_a_cheval_sur_deux_annees()
    {
        var jours = CongesHtelPlanning.JoursEntre(new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 2));
        Assert.Equal(6, jours.Count);
        Assert.Contains(new DateOnly(2027, 1, 1), jours);
    }
}
