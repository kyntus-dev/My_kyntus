using EmployeeDirectory.Application.Dtos;
using EmployeeDirectory.Application.Org;
using Xunit;

namespace EmployeeDirectory.UnitTests;

/// <summary>v117 — L'organisation n'affiche que le périmètre du lecteur (contrats, pôles, cellules, services, agents).</summary>
public class PerimetreOrganisationV117Tests
{
    private static EmployeeDto Agent(string id, string pole, string? cellule, string? service) =>
        new(id, "P", "N", "Pilote", null, service, pole, cellule, $"{id}@k.com", null);

    // Contrat C1 : pôle P1 (cellules A [services a1, a2], B [b1]) ; contrat C2 : pôle P2 (cellule Z [z1]).
    private static OrgOverviewDto Vue() => new(
        Etages: [new("P1", "Pôle 1"), new("P2", "Pôle 2")],
        Services: [new("A", "Cellule A", "P1"), new("B", "Cellule B", "P1"), new("Z", "Cellule Z", "P2")],
        SousServices: [new("a1", "a1", "A"), new("a2", "a2", "A"), new("b1", "b1", "B"), new("z1", "z1", "Z")],
        Employees: [Agent("e1", "P1", "A", "a1"), Agent("e2", "P1", "A", "a2"), Agent("e3", "P1", "B", "b1"), Agent("e4", "P2", "Z", "z1"), Agent("moi", "P2", "Z", "z1")],
        Departments: [],
        BusinessDepartments: [new("C1", "C1", "Contrat 1", "Operational", null, true, ["P1"]), new("C2", "C2", "Contrat 2", "Operational", null, true, ["P2"])],
        OperationalDepartments:
        [
            new("C1", "C1", "Contrat 1", null, [new("P1", "Pôle 1", [new("A", "Cellule A", [new("a1", "a1"), new("a2", "a2")]), new("B", "Cellule B", [new("b1", "b1")])])]),
            new("C2", "C2", "Contrat 2", null, [new("P2", "Pôle 2", [new("Z", "Cellule Z", [new("z1", "z1")])])]),
        ],
        UnassignedPoles: [],
        ManagerEtage: [new("m1", "cp1", "P1"), new("m2", "cp2", "P2")],
        SupervisorService: [new("s1", "sup1", "A", "A"), new("s2", "sup2", "Z", "Z")],
        CoachSousService: [new("r1", "ref1", "a2", "a2"), new("r2", "ref2", "z1", "z1")],
        CoachPilot: [new("l1", "ref1", "e2"), new("l2", "ref2", "e4")]);

    private static PerimetreOrganisation P(string[]? poles = null, string[]? cellules = null, string[]? services = null, string? moi = null) =>
        new(false, new HashSet<string>(poles ?? Array.Empty<string>()), new HashSet<string>(cellules ?? Array.Empty<string>()), new HashSet<string>(services ?? Array.Empty<string>()), moi);

    [Fact]
    public void Vue_globale_inchangee()
    {
        var v = Vue();
        Assert.Same(v, FiltreOrganisation.Filtrer(v, PerimetreOrganisation.Tout));
    }

    [Fact]
    public void Superviseur_de_la_cellule_A_ne_voit_que_son_contrat_son_pole_et_sa_cellule()
    {
        var f = FiltreOrganisation.Filtrer(Vue(), P(cellules: ["A"]));
        var contrat = Assert.Single(f.OperationalDepartments);
        Assert.Equal("C1", contrat.Id);
        var pole = Assert.Single(contrat.Poles);
        var cellule = Assert.Single(pole.Cellules);
        Assert.Equal("A", cellule.Id);
        Assert.Equal(new[] { "a1", "a2" }, cellule.Services.Select(s => s.Id));
        Assert.Equal(new[] { "e1", "e2" }, f.Employees.Select(e => e.Id));
        Assert.Equal(new[] { "C1" }, f.BusinessDepartments.Select(b => b.Id));
        Assert.Equal(new[] { "A" }, f.Services.Select(s => s.Id));
        Assert.DoesNotContain(f.SupervisorService, s => s.CelluleId == "Z");
        Assert.Equal(new[] { "l1" }, f.CoachPilot.Select(l => l.Id));
    }

    [Fact]
    public void Referent_d_un_service_voit_ses_parents_comme_conteneurs()
    {
        var f = FiltreOrganisation.Filtrer(Vue(), P(services: ["a2"], moi: "moi"));
        var cellule = Assert.Single(Assert.Single(Assert.Single(f.OperationalDepartments).Poles).Cellules);
        Assert.Equal(new[] { "a2" }, cellule.Services.Select(s => s.Id));
        // Agents : ceux de son service, et lui-même (affecté ailleurs).
        Assert.Equal(new[] { "e2", "moi" }, f.Employees.Select(e => e.Id));
    }

    [Fact]
    public void Chef_de_projet_du_pole_voit_tout_le_pole_mais_pas_l_autre_contrat()
    {
        var f = FiltreOrganisation.Filtrer(Vue(), P(poles: ["P1"]));
        Assert.Equal(new[] { "C1" }, f.OperationalDepartments.Select(d => d.Id));
        Assert.Equal(2, f.OperationalDepartments[0].Poles[0].Cellules.Count);
        Assert.Equal(new[] { "e1", "e2", "e3" }, f.Employees.Select(e => e.Id));
        Assert.Equal(new[] { "P1" }, f.Etages.Select(e => e.Id));
    }

    [Fact]
    public void Sans_perimetre_rien_ne_s_affiche()
    {
        var f = FiltreOrganisation.Filtrer(Vue(), P());
        Assert.Empty(f.OperationalDepartments);
        Assert.Empty(f.Employees);
        Assert.Empty(f.BusinessDepartments);
    }
}
