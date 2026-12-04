using EmployeeDirectory.Application.Abstractions;
using EmployeeDirectory.Application.Dtos;
using EmployeeDirectory.Application.Iam;
using EmployeeDirectory.Domain.Entities;
using EmployeeDirectory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EmployeeDirectory.Infrastructure.Services;

public sealed class DirectoryIamAdminService(DirectoryDbContext db) : IIamAdminService
{
    public Task<IamCatalogDto> GetCatalogAsync(CancellationToken ct = default)
    {
        var screens = PlatformAccessCatalog.Screens
            .Select(s => new IamScreenDto(s.Id, s.Label, s.Module, PlatformAccessCatalog.Verbs))
            .ToList();
        return Task.FromResult(new IamCatalogDto(
            PlatformAccessCatalog.Roles,
            PlatformAccessCatalog.Verbs,
            PlatformAccessCatalog.Scopes,
            screens));
    }

    public async Task<IReadOnlyList<IamPermissionRowDto>> ListAsync(string? role, CancellationToken ct = default)
    {
        var q = db.IamPermissions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(role))
        {
            var normalized = PlatformAccessCatalog.NormalizeRole(role);
            q = q.Where(p => p.Role == normalized);
        }

        var rows = await q.OrderBy(p => p.Role).ThenBy(p => p.Action).ToListAsync(ct);
        return rows.Select(Map).ToList();
    }

    public async Task<IamMatrixDto> GetMatrixAsync(string role, string? scope = null, CancellationToken ct = default)
    {
        var r = PlatformAccessCatalog.NormalizeRole(role);
        var selectedScope = string.IsNullOrWhiteSpace(scope)
            ? PlatformAccessCatalog.DefaultScope(r)
            : PlatformAccessCatalog.NormalizeScope(scope);
        var rows = await db.IamPermissions.AsNoTracking()
            .Where(p => p.Role == r && p.IsAllowed)
            .ToListAsync(ct);
        var keys = rows.Select(p => p.Action + ":" + p.Scope).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wildcard = keys.Contains("*:Global");

        var matrix = PlatformAccessCatalog.Screens.Select(s =>
        {
            var verbs = PlatformAccessCatalog.Verbs.ToDictionary(
                v => v,
                v => wildcard
                     || keys.Contains($"{s.Id}.{v}:{selectedScope}")
                     || keys.Contains($"{s.Id}.{v}:Global"),
                StringComparer.OrdinalIgnoreCase);
            return new IamMatrixRowDto(s.Id, s.Label, s.Module, selectedScope, verbs);
        }).ToList();

        return new IamMatrixDto(r, selectedScope, matrix);
    }

    public async Task<IamPermissionRowDto> UpsertAsync(UpsertIamPermissionRequest request, CancellationToken ct = default)
    {
        if (!PlatformAccessCatalog.TryNormalizeGrant(
                request.Role, request.Action, request.Scope,
                out var role, out var action, out var scope, out var error))
            throw new ArgumentException(error ?? "grant invalide", nameof(request));

        var row = await db.IamPermissions
            .FirstOrDefaultAsync(p => p.Role == role && p.Action == action && p.Scope == scope, ct);
        if (row is null)
        {
            row = new IamPermission
            {
                Id = Guid.NewGuid(),
                Role = role,
                Action = action,
                Scope = scope,
                IsAllowed = request.IsAllowed,
            };
            db.IamPermissions.Add(row);
        }
        else
        {
            row.Role = role;
            row.Action = action;
            row.Scope = scope;
            row.IsAllowed = request.IsAllowed;
        }

        if (!request.IsAllowed)
        {
            var siblings = await db.IamPermissions
                .Where(p => p.Role == role && p.Action == action && p.Id != row.Id)
                .ToListAsync(ct);
            foreach (var sibling in siblings)
                sibling.IsAllowed = false;
        }

        await db.SaveChangesAsync(ct);
        return Map(row);
    }

    public async Task<int> UpsertBulkAsync(IReadOnlyList<UpsertIamPermissionRequest> items, CancellationToken ct = default)
    {
        var count = 0;
        foreach (var item in items)
        {
            await UpsertAsync(item, ct);
            count++;
        }

        return count;
    }

    /// <summary>
    /// Droits par défaut — <b>uniquement à la toute première installation</b> (table vide).
    /// <para>
    /// v54 : sur une base déjà en service, plus rien n'est ajouté ni réécrit au démarrage. Avant,
    /// chaque redémarrage recréait les lignes manquantes et réimposait le périmètre du Superviseur :
    /// la configuration faite dans « Accès par rôle » revenait en arrière après chaque mise à jour.
    /// Seule la fusion des anciens noms (Manager, Coach, Chef de projet) continue de s'exécuter :
    /// elle reprend les droits sur le rôle cible et ne s'applique qu'une fois.
    /// </para>
    /// </summary>
    public async Task SeedDefaultsIfEmptyAsync(CancellationToken ct = default)
    {
        var existing = await db.IamPermissions
            .Select(p => p.Role + "\n" + p.Action + "\n" + p.Scope)
            .ToListAsync(ct);
        var keys = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var premiereInstallation = existing.Count == 0;

        var rows = new List<IamPermission>();
        if (!premiereInstallation)
        {
            await FusionnerAliasAsync(ct);
            await AjouterRubriquesAjouteesAsync(ct);
            // v115 — Rubriques fusionnées (« Mes renforts samedi » → « Renforts samedi »), avant leur effacement.
            await FusionnerRubriquesAsync(ct);
            // v116 — Planning managérial : droits alignés sur les nouvelles règles (une seule fois).
            await AjusterPlanningManagerialAsync(ct);
            // v117 — Verbes ajoutés (« Contrats › Modifier »), une seule fois.
            await AjouterVerbesAjoutesAsync(ct);
            // v67 — Rubriques retirées (« Heure de sortie ») : plus aucune ligne par rôle ni par compte.
            await SupprimerRubriquesRetireesAsync(ct);
            return;
        }

        foreach (var role in PlatformAccessCatalog.Roles)
        {
            foreach (var (action, scope) in PlatformAccessCatalog.SeedRowsForRole(role))
            {
                var key = role + "\n" + action + "\n" + scope;
                if (!keys.Add(key)) continue;
                rows.Add(new IamPermission
                {
                    Id = Guid.NewGuid(),
                    Role = role,
                    Action = action,
                    Scope = scope,
                    IsAllowed = true,
                });
            }
        }

        if (rows.Count > 0)
        {
            db.IamPermissions.AddRange(rows);
            await db.SaveChangesAsync(ct);
        }

        await FusionnerAliasAsync(ct);
        await EnsureSuperviseurPlanningPerimeterAsync(ct);
    }

    /// <summary>
    /// Fusion des anciens noms : les droits « Coach » s'ajoutent à « Référent technique » (rien n'est
    /// perdu pour les référents, dont le compte de connexion porte encore ce code), puis les lignes
    /// « Coach » et « Manager » sont supprimées. Les comptes « Manager » prennent les droits du
    /// Superviseur. Idempotent : sans effet une fois la fusion faite.
    /// </summary>
    public async Task FusionnerAliasAsync(CancellationToken ct = default)
    {
        var anciens = PlatformAccessCatalog.Alias.Keys.ToList();
        var lignes = await db.IamPermissions.Where(p => anciens.Contains(p.Role)).ToListAsync(ct);
        if (lignes.Count == 0) return;

        // v54 — Les droits cochés sur un ancien nom sont repris sur le rôle cible : rien n'est perdu
        // (« Chef de projet » → « RP » notamment). Seul « Manager » reste sans reprise : ses droits
        // n'ont jamais été ceux du Superviseur.
        foreach (var ancienne in lignes.Where(p => p.IsAllowed && p.Role != "Manager"))
        {
            var cible = PlatformAccessCatalog.Alias[ancienne.Role];
            var existante = await db.IamPermissions.FirstOrDefaultAsync(
                p => p.Role == cible && p.Action == ancienne.Action && p.Scope == ancienne.Scope, ct);
            if (existante is null)
                db.IamPermissions.Add(new IamPermission
                {
                    Id = Guid.NewGuid(),
                    Role = cible,
                    Action = ancienne.Action,
                    Scope = ancienne.Scope,
                    IsAllowed = true,
                });
            else
                existante.IsAllowed = true;
        }

        db.IamPermissions.RemoveRange(lignes);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// v61 — Droits par défaut d'une rubrique ajoutée après l'installation (ex. « Présences des
    /// superviseurs et référents » : RP), posés une seule fois : seulement si la rubrique n'a encore
    /// aucune ligne. Les droits existants des autres rubriques ne sont jamais touchés.
    /// </summary>
    public async Task AjouterRubriquesAjouteesAsync(CancellationToken ct = default)
    {
        foreach (var rubrique in PlatformAccessCatalog.RubriquesAjoutees)
        {
            var prefixe = rubrique + ".";
            if (await db.IamPermissions.AnyAsync(p => p.Action.StartsWith(prefixe), ct))
                continue;
            foreach (var role in PlatformAccessCatalog.Roles.Where(r => !string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var (action, scope) in PlatformAccessCatalog.SeedRowsForRole(role).Where(r => r.Action.StartsWith(prefixe, StringComparison.Ordinal)))
                {
                    db.IamPermissions.Add(new IamPermission
                    {
                        Id = Guid.NewGuid(),
                        Role = role,
                        Action = action,
                        Scope = scope,
                        IsAllowed = true,
                    });
                }
            }
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// v115 — Reporte « Consulter » d'une rubrique fusionnée sur sa rubrique cible, puis donne
    /// « Consulter » par défaut aux rôles qui n'ont encore aucune ligne pour la cible (ceux qui n'avaient
    /// jamais reçu « Mes renforts samedi » : leurs pilotes ne voyaient pas la page). Un réglage existant
    /// de la cible n'est jamais retiré : seul un « Consulter » accordé sur l'ancienne rubrique l'ouvre.
    /// Idempotent : l'ancienne rubrique est ensuite effacée, et un rôle réglé n'est plus jamais touché.
    /// </summary>
    /// <summary>v115 — Rôles des postes de production, seuls appelés en renfort du samedi.</summary>
    private static readonly string[] RolesAppelesEnRenfort = ["Pilote", "Employee"];

    public async Task FusionnerRubriquesAsync(CancellationToken ct = default)
    {
        foreach (var (ancienne, cible) in PlatformAccessCatalog.RubriquesFusionnees)
        {
            var source = ancienne + ".View";
            var vue = cible + ".View";

            // Par rôle : « Consulter » accordé sur l'ancienne → accordé sur la cible, même périmètre.
            var roles = await db.IamPermissions.Where(p => p.Action == source && p.IsAllowed).ToListAsync(ct);
            foreach (var r in roles)
            {
                var existante = await db.IamPermissions.FirstOrDefaultAsync(
                    p => p.Role == r.Role && p.Action == vue && p.Scope == r.Scope, ct);
                if (existante is null)
                    db.IamPermissions.Add(new IamPermission { Id = Guid.NewGuid(), Role = r.Role, Action = vue, Scope = r.Scope, IsAllowed = true });
                else
                    existante.IsAllowed = true;
            }

            // Par compte : l'exception (accordée ou retirée) est reprise si le compte n'en a pas sur la cible ;
            // un « Consulter » accordé ouvre la cible dans tous les cas.
            var comptes = await db.IamUserPermissions.Where(p => p.Action == source).ToListAsync(ct);
            foreach (var c in comptes)
            {
                var existante = await db.IamUserPermissions.FirstOrDefaultAsync(p => p.SubjectId == c.SubjectId && p.Action == vue, ct);
                if (existante is null)
                    db.IamUserPermissions.Add(new IamUserPermission
                    {
                        Id = Guid.NewGuid(), SubjectId = c.SubjectId, Action = vue, IsAllowed = c.IsAllowed,
                        UpdatedAt = DateTime.UtcNow, UpdatedBy = "v115 (fusion des rubriques)",
                    });
                else if (c.IsAllowed)
                    existante.IsAllowed = true;
            }
            await db.SaveChangesAsync(ct);

            // Rôles appelés en renfort (postes de production) sans aucune ligne « Consulter » sur la cible :
            // droit par défaut du catalogue. Les autres rôles gardent exactement leur réglage.
            var regles = (await db.IamPermissions.Where(p => p.Action == vue).Select(p => p.Role).ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var role in RolesAppelesEnRenfort.Where(r => !regles.Contains(r)))
            {
                foreach (var (action, scope) in PlatformAccessCatalog.SeedRowsForRole(role).Where(x => x.Action == vue))
                    db.IamPermissions.Add(new IamPermission { Id = Guid.NewGuid(), Role = role, Action = action, Scope = scope, IsAllowed = true });
            }
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>v117 — Droits par défaut d'un verbe ajouté à une rubrique, posés tant qu'aucune ligne ne l'utilise.</summary>
    public async Task AjouterVerbesAjoutesAsync(CancellationToken ct = default)
    {
        foreach (var action in PlatformAccessCatalog.VerbesAjoutes)
        {
            if (await db.IamPermissions.AnyAsync(p => p.Action == action, ct)) continue;
            foreach (var role in PlatformAccessCatalog.Roles.Where(r => !string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)))
                foreach (var (a, scope) in PlatformAccessCatalog.SeedRowsForRole(role).Where(x => x.Action == action))
                    db.IamPermissions.Add(new IamPermission { Id = Guid.NewGuid(), Role = role, Action = a, Scope = scope, IsAllowed = true });
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// v116 — Planning managérial, une seule fois (tant que le Superviseur n'a aucune ligne « Modifier ») :
    /// la RH passe en consultation (Modifier et Configurer retirés), le chef de projet (RP) garde Modifier
    /// mais plus Configurer, le Superviseur reçoit Modifier (corriger les référents de son périmètre).
    /// Ces règles sont appliquées par le serveur ; la matrice « Accès par rôle » les montre ainsi telles quelles.
    /// </summary>
    public async Task AjusterPlanningManagerialAsync(CancellationToken ct = default)
    {
        const string ecran = "planning-encadrement";
        if (await db.IamPermissions.AnyAsync(p => p.Role == "Superviseur" && p.Action == ecran + ".Act", ct))
            return;
        foreach (var p in await db.IamPermissions
                     .Where(p => (p.Role == "RH" && (p.Action == ecran + ".Act" || p.Action == ecran + ".Configure"))
                                 || (p.Role == "RP" && p.Action == ecran + ".Configure"))
                     .ToListAsync(ct))
            p.IsAllowed = false;
        db.IamPermissions.Add(new IamPermission
        {
            Id = Guid.NewGuid(), Role = "Superviseur", Action = ecran + ".Act",
            Scope = PlatformAccessCatalog.DefaultScope("Superviseur"), IsAllowed = true,
        });
        if (!await db.IamPermissions.AnyAsync(p => p.Role == "Superviseur" && p.Action == ecran + ".View", ct))
            db.IamPermissions.Add(new IamPermission
            {
                Id = Guid.NewGuid(), Role = "Superviseur", Action = ecran + ".View",
                Scope = PlatformAccessCatalog.DefaultScope("Superviseur"), IsAllowed = true,
            });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// v67 — Efface les lignes des rubriques retirées du catalogue (« Accès par rôle », « Accès par
    /// compte », retraits du Super Admin). Idempotent : sans effet une fois le ménage fait. Les
    /// autorisations « Heure de sortie » données compte par compte (Planning) ne sont pas touchées.
    /// </summary>
    public async Task SupprimerRubriquesRetireesAsync(CancellationToken ct = default)
    {
        foreach (var rubrique in PlatformAccessCatalog.RubriquesRetirees)
        {
            var prefixe = rubrique + ".";
            var roles = await db.IamPermissions.Where(p => p.Action.StartsWith(prefixe)).ToListAsync(ct);
            var comptes = await db.IamUserPermissions.Where(p => p.Action.StartsWith(prefixe)).ToListAsync(ct);
            var retraits = await db.IamAdminRestrictions.Where(p => p.Action.StartsWith(prefixe)).ToListAsync(ct);
            if (roles.Count + comptes.Count + retraits.Count == 0)
                continue;
            db.IamPermissions.RemoveRange(roles);
            db.IamUserPermissions.RemoveRange(comptes);
            db.IamAdminRestrictions.RemoveRange(retraits);
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Superviseur : validation + horaires au périmètre Cellule (y compris bases déjà seedées).
    /// </summary>
    public async Task EnsureSuperviseurPlanningPerimeterAsync(CancellationToken ct = default)
    {
        const string role = "Superviseur";
        var globals = await db.IamPermissions
            .Where(p => p.Role == role
                        && p.Scope == "Global"
                        && (p.Action.StartsWith("planning.shift-config")
                            || p.Action.StartsWith("planning.validation")))
            .ToListAsync(ct);
        foreach (var row in globals)
            row.IsAllowed = false;

        await UpsertAsync(new UpsertIamPermissionRequest(role, "planning.shift-config.View", "Cellule", true), ct);
        await UpsertAsync(new UpsertIamPermissionRequest(role, "planning.shift-config.Configure", "Cellule", true), ct);
        await UpsertAsync(new UpsertIamPermissionRequest(role, "planning.validation.View", "Cellule", true), ct);
    }

    private static IamPermissionRowDto Map(IamPermission p) =>
        new(p.Id, p.Role, p.Action, p.Scope, p.IsAllowed);
}
