using Planning.Application.Presence;
using Xunit;

namespace Planning.UnitTests;

/// <summary>v213 — Jours passés restés vides alors que la personne devait travailler.</summary>
public class JoursSansMotifV213Tests
{
    private static readonly DateOnly Lundi = new(2026, 12, 7);
    private static readonly DateOnly Samedi = new(2026, 12, 12);
    private static readonly DateOnly Aujourdhui = new(2026, 12, 29);

    private static List<JoursSansMotif.Jour> Semaine(bool prevu, Func<DateOnly, string?> code) =>
        Enumerable.Range(0, 7).Select(i => Lundi.AddDays(i))
            .Select(d => new JoursSansMotif.Jour(d, code(d), code(d) == "P", prevu && d < Samedi, false)).ToList();

    private static string? Present(DateOnly d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? null : "P";
    private static readonly HashSet<DateOnly> Attendu = [Samedi];
    private static readonly HashSet<DateOnly> Aucun = [];

    [Fact]
    public void Samedi_a_travailler_reste_vide_signale_pour_un_pilote_seulement()
    {
        Assert.Contains(Samedi, JoursSansMotif.Trouver(Semaine(false, Present), true, Attendu, Aujourdhui));
        Assert.Empty(JoursSansMotif.Trouver(Semaine(false, Present), true, Aucun, Aujourdhui)); // samedi off
        Assert.Empty(JoursSansMotif.Trouver(Semaine(false, Present), false, Attendu, Aujourdhui)); // autre rôle
    }

    [Fact]
    public void Le_planning_publie_decide_du_samedi() =>
        Assert.Empty(JoursSansMotif.Trouver(Semaine(true, Present), true, Attendu, Aujourdhui));

    [Fact]
    public void Samedi_avec_un_motif_jamais_signale() =>
        Assert.Empty(JoursSansMotif.Trouver(Semaine(false, d => d == Samedi ? "ABS" : Present(d)), true, Attendu, Aujourdhui));

    [Fact]
    public void Jour_vide_en_semaine_signale_sauf_repos_rendu()
    {
        var mercredi = Lundi.AddDays(2);
        var r = JoursSansMotif.Trouver(Semaine(true, d => d == mercredi ? null : Present(d)), false, Aucun, Aujourdhui);
        Assert.Equal(1, r.Count);
        Assert.Contains(mercredi, r);
        // Samedi travaillé : le jour vide de la semaine est son repos.
        Assert.Empty(JoursSansMotif.Trouver(Semaine(true, d => d == mercredi ? null : d == Samedi ? "P" : Present(d)), false, Aucun, Aujourdhui));
    }

    [Fact]
    public void Ni_aujourd_hui_ni_a_venir_ni_hors_contrat_ni_dimanche()
    {
        Assert.Empty(JoursSansMotif.Trouver(Semaine(false, _ => null), true, Attendu, Lundi));
        Assert.Empty(JoursSansMotif.Trouver(Semaine(false, _ => null).Select(j => j with { Ignore = true }), true, Attendu, Aujourdhui));
        Assert.Equal(6, JoursSansMotif.Trouver(Semaine(false, _ => null), true, Attendu, Aujourdhui).Count);
    }

    [Fact]
    public void Message_de_la_cloche()
    {
        Assert.Null(JoursSansMotif.Message([]));
        var m = JoursSansMotif.Message([("DUPONT Ali", [Samedi, Lundi])]);
        Assert.Contains("2 jour(s) vide(s) sans motif pour 1 personne(s) : DUPONT Ali (07/12, 12/12).", m);
        var sept = Enumerable.Range(1, 7).Select(i => ($"P{i}", (IReadOnlyList<DateOnly>)[Samedi])).ToList();
        Assert.Contains("et 2 autre(s)", JoursSansMotif.Message(sept));
    }
}
