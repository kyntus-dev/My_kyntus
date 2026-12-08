using Conge.Infrastructure.Services;
using Xunit;

namespace Conge.CharacterizationTests;

/// <summary>
/// v124 — Congés HTEL rattachés au mauvais agent (cas réel : fiches 2408 « KHALDI Imane » et 5318 « HAJJI Imane »
/// reprises chacune chez l'autre). La liaison HTEL de l'annuaire désigne le bon agent ; rien ne bouge sur un nom.
/// </summary>
public class RattachementsHtelV124Tests
{
    private static readonly Guid Hajji = Guid.NewGuid();
    private static readonly Guid Khaldi = Guid.NewGuid();
    private static readonly DateTime Fenetre = new(2025, 1, 1);

    private static PlanRattachementHtel.LienAgent L(int htel, string du, string au, Guid agent, bool synchro = false) =>
        new(htel, DateTime.Parse(du), DateTime.Parse(au), Guid.NewGuid(), synchro, agent);

    [Fact]
    public void Liaisons_inversees_detectees_des_deux_cotes()
    {
        var proprietaires = PlanRattachementHtel.ProprietairesParLiaison([(Hajji, 5318), (Khaldi, 2408)]);
        var liens = new[]
        {
            L(2408, "2026-04-03", "2026-04-15", Hajji),           // fiche de KHALDI chez HAJJI
            L(5318, "2025-12-08", "2025-12-18", Khaldi, true),   // fiche de HAJJI chez KHALDI
            L(5318, "2027-01-25", "2027-01-30", Hajji, true),    // bien rattaché
            L(2408, "2026-06-01", "2026-06-02", Khaldi),          // bien rattaché
        };

        var mal = PlanRattachementHtel.MalRattaches(liens, proprietaires, Fenetre);

        Assert.Equal(2, mal.Count);
        Assert.Contains(mal, l => l.HtelId == 2408 && l.EmployeId == Hajji);
        Assert.Contains(mal, l => l.HtelId == 5318 && l.EmployeId == Khaldi);
    }

    [Fact]
    public void Rien_ne_bouge_sans_liaison_unique()
    {
        var autre = Guid.NewGuid();
        // Fiche 900 sans liaison (rattachée par le nom) ; fiche 901 portée par deux agents : jamais déplacées.
        var proprietaires = PlanRattachementHtel.ProprietairesParLiaison([(Hajji, 901), (autre, 901), (Khaldi, null)]);
        var liens = new[] { L(900, "2026-03-04", "2026-03-06", Hajji), L(901, "2026-03-04", "2026-03-06", Khaldi) };
        Assert.Empty(PlanRattachementHtel.MalRattaches(liens, proprietaires, Fenetre));
    }

    [Fact]
    public void Hors_fenetre_non_deplace()
    {
        var proprietaires = PlanRattachementHtel.ProprietairesParLiaison([(Khaldi, 2408)]);
        var liens = new[] { L(2408, "2024-11-04", "2024-11-08", Hajji) };
        Assert.Empty(PlanRattachementHtel.MalRattaches(liens, proprietaires, Fenetre));
        Assert.Single(PlanRattachementHtel.MalRattaches(liens, proprietaires, DateTime.MinValue));
    }
}
