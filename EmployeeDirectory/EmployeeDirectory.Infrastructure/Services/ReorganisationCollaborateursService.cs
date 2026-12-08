using EmployeeDirectory.Application.Abstractions;
using EmployeeDirectory.Application.Dtos;
using EmployeeDirectory.Application.Org;
using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using DomainNodeLevel = EmployeeDirectory.Domain.Enums.OrgNodeLevel;
using static EmployeeDirectory.Application.Org.ImportCollaborateurs;

namespace EmployeeDirectory.Infrastructure.Services;

public sealed record ResultatReorganisation(Plan Plan, bool Applique, IReadOnlyList<string> Journal, IReadOnlyList<string> Erreurs);

public interface IReorganisationCollaborateursService
{
    Task<ResultatReorganisation> ExecuterAsync(IReadOnlyList<Ligne> lignes, IReadOnlyDictionary<string, Guid>? confirmees,
        bool appliquer, Guid? changedBy, CancellationToken ct = default);
}

/// <summary>
/// v130 — Aperçu puis application de la liste des collaborateurs. Toutes les écritures passent par
/// <see cref="IDirectoryWriteService"/> (mêmes règles et mêmes événements que l'écran Organisation et la fiche),
/// dans l'ordre : contrats, pôles, cellules, unités, fiches agents, affectations structurelles.
/// Une étape en erreur est journalisée et n'arrête pas les autres ; rien n'est supprimé ni archivé.
/// </summary>
public sealed class ReorganisationCollaborateursService(
    DirectoryDbContext db,
    IDirectoryWriteService write,
    ILogger<ReorganisationCollaborateursService> logger) : IReorganisationCollaborateursService
{
    private const string Motif = "Réorganisation v130 (liste des collaborateurs)";
    private static readonly SemaphoreSlim UneSeuleFois = new(1, 1);

    public async Task<ResultatReorganisation> ExecuterAsync(IReadOnlyList<Ligne> lignes, IReadOnlyDictionary<string, Guid>? confirmees,
        bool appliquer, Guid? changedBy, CancellationToken ct = default)
    {
        if (!appliquer)
            return new ResultatReorganisation(Calculer(lignes, await ChargerEtatAsync(ct), confirmees), false, Array.Empty<string>(), Array.Empty<string>());

        if (!await UneSeuleFois.WaitAsync(0, ct))
            throw new InvalidOperationException("Une réorganisation est déjà en cours d'application.");
        try
        {
            var plan = Calculer(lignes, await ChargerEtatAsync(ct), confirmees);
            var (journal, erreurs) = await AppliquerAsync(plan, lignes, changedBy, ct);
            return new ResultatReorganisation(plan, true, journal, erreurs);
        }
        finally
        {
            UneSeuleFois.Release();
        }
    }

    private async Task<Etat> ChargerEtatAsync(CancellationToken ct)
    {
        var agents = await db.Employees.AsNoTracking()
            .Select(e => new Agent(e.Id, e.LastName, e.FirstName, e.Role, e.IsActive, e.BusinessDepartmentId,
                e.PoleId, e.CelluleId, e.ServiceId, e.ChefDeProjetId, e.SuperviseurId, e.ReferentTechniqueId))
            .ToListAsync(ct);
        var contrats = await db.BusinessDepartments.AsNoTracking().Where(d => d.IsActive)
            .Select(d => new Contrat(d.Id, d.Name)).ToListAsync(ct);
        var liens = await db.DepartmentPoleAssignments.AsNoTracking().Select(a => new { a.PoleId, a.BusinessDepartmentId }).ToListAsync(ct);
        var poles = (await db.OrgPoles.AsNoTracking().Select(p => new { p.Id, p.Name, p.BusinessDepartmentId, p.IsArchived }).ToListAsync(ct))
            .Select(p => new Pole(p.Id, p.Name,
                liens.Where(l => l.PoleId == p.Id).Select(l => l.BusinessDepartmentId)
                    .Concat(p.BusinessDepartmentId is { } b ? new[] { b } : Array.Empty<Guid>()).Distinct().ToList(),
                p.IsArchived))
            .ToList();
        var cellules = await db.OrgCellules.AsNoTracking().Select(c => new Cellule(c.Id, c.Name, c.PoleId, c.IsArchived)).ToListAsync(ct);
        var services = await db.OrgServices.AsNoTracking().Select(s => new Service(s.Id, s.Name, s.CelluleId, s.IsArchived)).ToListAsync(ct);
        var affectations = (await db.OrgAssignments.AsNoTracking().Where(a => a.EffectiveTo == null)
                .Select(a => new { a.Kind, a.NodeId, a.EmployeeId }).ToListAsync(ct))
            .Select(a => new Affectation(a.Kind.ToString(), a.NodeId, a.EmployeeId)).ToList();
        return new Etat(agents, contrats, poles, cellules, services, affectations);
    }

    private async Task<(List<string> Journal, List<string> Erreurs)> AppliquerAsync(
        Plan plan, IReadOnlyList<Ligne> lignes, Guid? changedBy, CancellationToken ct)
    {
        var journal = new List<string>();
        var erreurs = new List<string>();

        async Task<T?> Etape<T>(string libelle, Func<Task<T>> action)
        {
            try
            {
                var r = await action();
                journal.Add(libelle);
                return r;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Réorganisation v130 : échec « {Etape} »", libelle);
                erreurs.Add($"{libelle} : {ex.Message}");
                return default;
            }
        }

        // 1. Contrats
        var contrats = (await db.BusinessDepartments.AsNoTracking().Where(d => d.IsActive).Select(d => new { d.Id, d.Name }).ToListAsync(ct))
            .GroupBy(d => Norm(d.Name)).ToDictionary(g => g.Key, g => (Guid?)g.First().Id);
        foreach (var nom in plan.ContratsACreer)
        {
            var dto = await Etape($"Contrat « {nom} » créé",
                () => write.CreateBusinessDepartmentAsync(new CreateBusinessDepartmentRequest(null, nom, "Operational"), ct));
            if (dto is not null && Guid.TryParse(dto.Id, out var id)) contrats[Norm(nom)] = id;
        }
        Guid? ContratId(string texte)
        {
            if (Vide(texte)) return null;
            if (contrats.TryGetValue(Norm(texte), out var id)) return id;
            return contrats.Where(c => Ressemblance(c.Key, texte) >= 0.85).OrderByDescending(c => Ressemblance(c.Key, texte))
                .Select(c => c.Value).FirstOrDefault();
        }

        // 2. Pôles
        var poleIds = new Dictionary<string, string>();
        foreach (var p in plan.Poles.Where(x => x.Applicable))
        {
            var contrat = ContratId(p.Contrat);
            if (p.IdExistant is null)
            {
                if (contrat is null) { erreurs.Add($"Pôle « {p.Nom} » : contrat « {p.Contrat} » introuvable."); continue; }
                var id = await Etape($"Pôle « {p.Contrat} › {p.Nom} » créé", () => write.CreatePoleAsync(p.Nom, contrat.Value, ct));
                if (id is not null) poleIds[p.Cle] = id;
                continue;
            }
            poleIds[p.Cle] = p.IdExistant;
            if (p.Action.StartsWith("renommer", StringComparison.Ordinal))
                await Etape($"Pôle « {p.NomActuel} » renommé « {p.Nom} »", () => write.RenameOrgNodeAsync(DomainNodeLevel.Pole, p.IdExistant, p.Nom, ct));
            if (contrat is not null && !await RattacheAsync(p.IdExistant, contrat.Value, ct))
                await Etape($"Pôle « {p.Nom} » rattaché au contrat « {p.Contrat} »",
                    () => write.AttachPoleToBusinessDepartmentAsync(p.IdExistant, contrat.Value, ct));
        }

        // 3. Cellules et unités
        var celluleIds = new Dictionary<string, string>();
        var uniteIds = new Dictionary<string, string>();
        foreach (var c in plan.Cellules.Where(x => x.Applicable))
        {
            var poleCle = c.Cle[..c.Cle.LastIndexOf('|')];
            string? id = c.IdExistant;
            if (id is null)
            {
                if (!poleIds.TryGetValue(poleCle, out var poleId)) { erreurs.Add($"Cellule « {c.Nom} » : pôle non disponible."); continue; }
                id = await Etape($"Cellule « {c.Contrat} › {c.Pole} › {c.Nom} » créée", () => write.CreateCelluleAsync(poleId, c.Nom, ct));
                if (id is null) continue;
            }
            else if (c.Action.StartsWith("renommer", StringComparison.Ordinal))
                await Etape($"Cellule « {c.NomActuel} » renommée « {c.Nom} »", () => write.RenameOrgNodeAsync(DomainNodeLevel.Cellule, id, c.Nom, ct));
            celluleIds[c.Cle] = id;

            var unite = c.UniteId;
            if (unite is null)
            {
                var celluleId = id;
                unite = await Etape($"Unité « {c.Nom} » créée", () => write.CreateServiceAsync(celluleId, c.Nom, ct));
            }
            if (unite is not null) uniteIds[c.Cle] = unite;
        }

        // 4. Fiches agents
        var employes = await db.Employees.AsNoTracking()
            .Select(e => new { e.Id, e.CelluleId, e.Role, e.ChefDeProjetId, e.SuperviseurId, e.ReferentTechniqueId, e.ResponsablesSupplementaires })
            .ToDictionaryAsync(e => e.Id, ct);
        foreach (var a in plan.Agents.Where(x => x.Id is not null))
        {
            if (!employes.TryGetValue(a.Id!.Value, out var e)) continue;
            var ligne = lignes[a.Ligne - 2];

            string? serviceId = null;
            if (a.CibleCle is not null && celluleIds.TryGetValue(a.CibleCle, out var cel) && cel != e.CelluleId)
                serviceId = uniteIds.GetValueOrDefault(a.CibleCle);
            var contrat = serviceId is null ? null : ContratId(ligne.Contrat);
            var role = a.ChangeRole ? a.RoleApres : null;

            var actuels = ResponsablesSupplementaires.Lire(e.ResponsablesSupplementaires);
            var (cp, cpAj) = Responsables(a.ChefsDeProjet);
            var (sup, supAj) = Responsables(a.Superviseurs);
            var (rt, rtAj) = Responsables(a.Referents);

            var change = serviceId is not null || role is not null
                         || (cp is not null && cp != e.ChefDeProjetId) || (sup is not null && sup != e.SuperviseurId)
                         || (rt is not null && rt != e.ReferentTechniqueId)
                         || Differe(cpAj, actuels.ChefsDeProjet, cp ?? e.ChefDeProjetId)
                         || Differe(supAj, actuels.Superviseurs, sup ?? e.SuperviseurId)
                         || Differe(rtAj, actuels.ReferentsTechniques, rt ?? e.ReferentTechniqueId);
            if (!change) continue;

            var fiche = new FicheReorganisation(serviceId, contrat, role, cp, sup, rt, cpAj, supAj, rtAj);
            await Etape($"Fiche « {a.Compte} » mise à jour", () => write.AppliquerFicheReorganisationAsync(a.Id.Value, fiche, changedBy, ct));
        }

        // 5. Affectations structurelles (sans retirer les titulaires en place)
        foreach (var f in plan.Affectations.Where(x => x.AFaire))
        {
            var noeud = f.Kind switch
            {
                "ChefDeProjet" => poleIds.GetValueOrDefault(f.CibleCle),
                "Superviseur" => celluleIds.GetValueOrDefault(f.CibleCle),
                _ => uniteIds.GetValueOrDefault(f.CibleCle),
            };
            if (noeud is null) { erreurs.Add($"{f.Responsable} sur « {f.Noeud} » : nœud non disponible."); continue; }
            await Etape($"{f.Responsable} affecté(e) {Libelle(f.Kind)} de « {f.Noeud} »",
                () => write.AssignStructureRoleAsync(f.Kind, noeud, f.ResponsableId, changedBy, Motif, ct: ct));
        }

        logger.LogInformation("Réorganisation v130 appliquée : {Ok} étape(s), {Ko} erreur(s)", journal.Count, erreurs.Count);
        return (journal, erreurs);
    }

    private async Task<bool> RattacheAsync(string poleId, Guid contrat, CancellationToken ct) =>
        await db.DepartmentPoleAssignments.AsNoTracking().AnyAsync(a => a.PoleId == poleId && a.BusinessDepartmentId == contrat, ct)
        || await db.OrgPoles.AsNoTracking().AnyAsync(p => p.Id == poleId && p.BusinessDepartmentId == contrat, ct);

    /// <summary>
    /// Case vide : rien ne change (null, null). Sinon le 1er nom est le principal s'il est reconnu (sinon le
    /// principal actuel reste) ; les autres noms reconnus remplacent les ajoutés de ce rôle.
    /// </summary>
    public static (Guid? Principal, IReadOnlyList<Guid>? Ajoutes) Responsables(IReadOnlyList<ResponsablePlan> liste)
    {
        if (liste.Count == 0) return (null, null);
        var principal = liste[0].Id;
        var ajoutes = liste.Skip(1).Where(r => r.Id is not null).Select(r => r.Id!.Value).Where(id => id != principal).Distinct().ToList();
        return (principal, ajoutes);
    }

    private static bool Differe(IReadOnlyList<Guid>? voulus, IReadOnlyList<Guid> actuels, Guid? principal) =>
        voulus is not null && !voulus.Where(id => id != principal).ToHashSet().SetEquals(actuels);

    private static string Libelle(string kind) => kind switch
    {
        "ChefDeProjet" => "chef de projet",
        "Superviseur" => "superviseur",
        _ => "référent technique",
    };
}
