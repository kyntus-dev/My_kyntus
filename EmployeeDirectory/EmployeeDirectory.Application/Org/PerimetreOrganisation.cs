using EmployeeDirectory.Application.Dtos;

namespace EmployeeDirectory.Application.Org;

/// <summary>
/// v117 — Périmètre d'un responsable dans l'organisation. Les nœuds « complets » sont ceux dont il a la
/// charge (contrat dont il est responsable, pôle, cellule, service inscrits dans Organisation RH) avec tout
/// ce qu'ils contiennent ; les parents d'un nœud complet restent affichés comme simples conteneurs (nom
/// seulement, sans leurs autres enfants ni leurs agents).
/// </summary>
public sealed record PerimetreOrganisation(
    bool Global,
    IReadOnlySet<string> Poles,
    IReadOnlySet<string> Cellules,
    IReadOnlySet<string> Services,
    string? EmployeId)
{
    public static readonly PerimetreOrganisation Tout = new(true, new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), null);
}

/// <summary>v117 — Vue de l'organisation limitée au périmètre (fonctions pures, testables).</summary>
public static class FiltreOrganisation
{
    /// <summary>
    /// Étend les nœuds de responsabilité à tout ce qu'ils contiennent : un pôle donne ses cellules et leurs
    /// services, une cellule ses services.
    /// </summary>
    public static PerimetreOrganisation Etendre(
        PerimetreOrganisation p,
        IReadOnlyDictionary<string, string> poleDeCellule,
        IReadOnlyDictionary<string, string> celluleDeService)
    {
        if (p.Global) return p;
        var poles = new HashSet<string>(p.Poles, StringComparer.Ordinal);
        var cellules = new HashSet<string>(p.Cellules, StringComparer.Ordinal);
        cellules.UnionWith(poleDeCellule.Where(kv => poles.Contains(kv.Value)).Select(kv => kv.Key));
        var services = new HashSet<string>(p.Services, StringComparer.Ordinal);
        services.UnionWith(celluleDeService.Where(kv => cellules.Contains(kv.Value)).Select(kv => kv.Key));
        return p with { Poles = poles, Cellules = cellules, Services = services };
    }

    public static OrgOverviewDto Filtrer(OrgOverviewDto o, PerimetreOrganisation p)
    {
        if (p.Global) return o;

        // Index de la structure (arbre opérationnel + listes à plat).
        var poleDeCellule = new Dictionary<string, string>(StringComparer.Ordinal);
        var celluleDeService = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in o.OperationalDepartments)
            foreach (var pole in d.Poles)
                foreach (var c in pole.Cellules)
                {
                    poleDeCellule[c.Id] = pole.Id;
                    foreach (var s in c.Services) celluleDeService[s.Id] = c.Id;
                }
        foreach (var pole in o.UnassignedPoles)
            foreach (var c in pole.Cellules)
            {
                poleDeCellule[c.Id] = pole.Id;
                foreach (var s in c.Services) celluleDeService[s.Id] = c.Id;
            }
        foreach (var c in o.Services) poleDeCellule.TryAdd(c.Id, c.EtageId);
        foreach (var s in o.SousServices) celluleDeService.TryAdd(s.Id, s.ServiceId);

        var e = Etendre(p, poleDeCellule, celluleDeService);
        // Conteneurs : parents d'un nœud du périmètre (affichés pour situer, sans le reste de leur contenu).
        var cellulesVues = new HashSet<string>(e.Cellules, StringComparer.Ordinal);
        cellulesVues.UnionWith(e.Services.Where(celluleDeService.ContainsKey).Select(s => celluleDeService[s]));
        var polesVus = new HashSet<string>(e.Poles, StringComparer.Ordinal);
        polesVus.UnionWith(cellulesVues.Where(poleDeCellule.ContainsKey).Select(c => poleDeCellule[c]));

        bool AgentVisible(EmployeeDto a) =>
            a.Id == p.EmployeId
            || (a.ServiceId is { Length: > 0 } s ? e.Services.Contains(s)
                : a.CelluleId is { Length: > 0 } c ? e.Cellules.Contains(c)
                : e.Poles.Contains(a.PoleId));

        OrgPoleOverviewDto PoleFiltre(OrgPoleOverviewDto pole) => pole with
        {
            Cellules = pole.Cellules
                .Where(c => cellulesVues.Contains(c.Id))
                .Select(c => c with { Services = c.Services.Where(s => e.Services.Contains(s.Id)).ToList() })
                .ToList(),
        };

        var departements = o.OperationalDepartments
            .Select(d => d with { Poles = d.Poles.Where(x => polesVus.Contains(x.Id)).Select(PoleFiltre).ToList() })
            .Where(d => d.Poles.Count > 0)
            .ToList();
        var contrats = departements.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);

        var agents = o.Employees.Where(AgentVisible).ToList();
        var agentsVus = agents.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);

        return o with
        {
            Etages = o.Etages.Where(x => polesVus.Contains(x.Id)).ToList(),
            Services = o.Services.Where(x => cellulesVues.Contains(x.Id)).ToList(),
            SousServices = o.SousServices.Where(x => e.Services.Contains(x.Id)).ToList(),
            Employees = agents,
            Departments = o.Departments
                .Select(d => d with
                {
                    Poles = d.Poles.Where(x => polesVus.Contains(x.PoleId) || polesVus.Contains(x.Id))
                        .Select(x => x with
                        {
                            Cells = x.Cells.Where(c => cellulesVues.Contains(c.CelluleId) || cellulesVues.Contains(c.Id))
                                .Select(c => c with { Services = c.Services.Where(t => e.Services.Contains(t.ServiceId) || e.Services.Contains(t.Id)).ToList() })
                                .ToList(),
                        })
                        .ToList(),
                })
                .Where(d => d.Poles.Count > 0)
                .ToList(),
            BusinessDepartments = o.BusinessDepartments
                .Where(b => contrats.Contains(b.Id) || b.PoleIds.Any(polesVus.Contains))
                .Select(b => b with { PoleIds = b.PoleIds.Where(polesVus.Contains).ToList() })
                .ToList(),
            OperationalDepartments = departements,
            UnassignedPoles = o.UnassignedPoles.Where(x => polesVus.Contains(x.Id)).Select(PoleFiltre).ToList(),
            ManagerEtage = o.ManagerEtage.Where(x => polesVus.Contains(x.EtageId)).ToList(),
            SupervisorService = o.SupervisorService.Where(x => cellulesVues.Contains(x.CelluleId) || cellulesVues.Contains(x.ServiceId)).ToList(),
            CoachSousService = o.CoachSousService.Where(x => e.Services.Contains(x.SousServiceId) || e.Services.Contains(x.ServiceId)).ToList(),
            CoachPilot = o.CoachPilot.Where(x => agentsVus.Contains(x.PilotUserId)).ToList(),
        };
    }
}
