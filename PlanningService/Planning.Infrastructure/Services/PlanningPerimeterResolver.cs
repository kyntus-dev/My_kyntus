using Kyntus.Caching;
using Kyntus.Iam;
using Kyntus.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>
/// Résout le périmètre Planning (sub-services) d'un manager depuis UserManagedServices / UserSubServices.
/// Pas de repli sur SubServiceId (appartenance ≠ responsabilité).
/// Réorganisation 2026 : un Chef de projet couvre en plus tous les sous-services des pôles
/// (Floor.PrimePoleId) qu'il détient dans Employee Directory — la projection ne créait
/// aucun lien Planning pour ce rôle, d'où un périmètre vide.
/// Interrupteur : Planning__ChefDeProjetPerimeterFromPoles=false.
/// v57 : le périmètre n'est gardé en cache qu'une minute (au lieu de cinq) et il est effacé dès
/// qu'une responsabilité change (message Organisation RH) : un contrat retiré disparaît aussitôt.
/// v25 : de même, un Superviseur couvre les cellules et un Référent technique les services dont il
/// est responsable dans Organisation RH. Les liens Planning (UserManagedServices / UserSubServices)
/// sont effacés à chaque enregistrement de la fiche employé, d'où un périmètre vide après un
/// changement de rôle. Interrupteur : Planning__PerimetreDepuisAnnuaire=false.
/// </summary>
public interface IPlanningPerimeterResolver
{
    Task<HashSet<int>> GetManagedSubServiceIdsAsync(User manager, CancellationToken ct = default);
    Task<HashSet<int>> GetManagedSubServiceIdsAsync(int userId, CancellationToken ct = default);
}

public sealed class PlanningPerimeterResolver(
    AppDbContext db,
    ICacheService? cache = null,
    IRebacClient? rebac = null,
    IConfiguration? configuration = null,
    ILogger<PlanningPerimeterResolver>? logger = null) : IPlanningPerimeterResolver
{
    private bool ChefDeProjetPerimeterEnabled =>
        !bool.TryParse(configuration?["Planning:ChefDeProjetPerimeterFromPoles"], out var enabled) || enabled;

    private bool PerimetreAnnuaireActif =>
        !bool.TryParse(configuration?["Planning:PerimetreDepuisAnnuaire"], out var actif) || actif;

    public async Task<HashSet<int>> GetManagedSubServiceIdsAsync(User manager, CancellationToken ct = default)
    {
        if (cache is null)
            return await AvecFichesAsync(manager.Id, manager.Guid,
                await WithChefDeProjetPolesAsync(manager, (await LoadManagedIdsAsync(manager, ct)).ToHashSet(), ct), ct);

        var cached = await cache.GetOrCreateAsync(
            KyntusCacheKeys.PlanningPerimeter(manager.Id),
            token => LoadManagedIdsAsync(manager, token),
            KyntusCacheTtl.Short,
            ct);
        return await AvecFichesAsync(manager.Id, manager.Guid, await WithChefDeProjetPolesAsync(manager, cached.ToHashSet(), ct), ct);
    }

    public async Task<HashSet<int>> GetManagedSubServiceIdsAsync(int userId, CancellationToken ct = default)
    {
        if (cache is null)
        {
            var user = await db.Users.AsNoTracking()
                .Include(u => u.ManagedSubServices)
                .Include(u => u.ManagedServices)
                .FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null) return [];
            return await AvecFichesAsync(user.Id, user.Guid,
                await WithChefDeProjetPolesAsync(user, (await LoadManagedIdsAsync(user, ct)).ToHashSet(), ct), ct);
        }

        var cached = await cache.GetOrCreateAsync(
            KyntusCacheKeys.PlanningPerimeter(userId),
            async token =>
            {
                var user = await db.Users.AsNoTracking()
                    .Include(u => u.ManagedSubServices)
                    .Include(u => u.ManagedServices)
                    .FirstOrDefaultAsync(u => u.Id == userId, token);
                if (user is null) return [];
                return await LoadManagedIdsAsync(user, token);
            },
            KyntusCacheTtl.Short,
            ct);
        var set = cached.ToHashSet();
        var owner = await db.Users.AsNoTracking()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (owner is null)
            return set;
        if (rebac is not null && (ChefDeProjetPerimeterEnabled || PerimetreAnnuaireActif))
            set = await WithChefDeProjetPolesAsync(owner, set, ct);
        return await AvecFichesAsync(owner.Id, owner.Guid, set, ct);
    }

    /// <summary>
    /// v138 — Périmètre complété par les fiches des agents (liste des collaborateurs) : les unités des agents
    /// actifs dont la fiche désigne ce responsable comme chef de projet, superviseur ou référent technique,
    /// principal ou ajouté. Un responsable voit ainsi tous les agents que le fichier lui confie, même quand
    /// l'affectation structurelle (pôle, cellule, unité) ne les couvre pas. Unités archivées exclues.
    /// Lu à chaque appel (non mis en cache) : une fiche modifiée s'applique tout de suite.
    /// </summary>
    private async Task<HashSet<int>> AvecFichesAsync(int userId, Guid guid, HashSet<int> ids, CancellationToken ct)
    {
        if (guid == Guid.Empty) return ids;
        try
        {
            var cle = guid.ToString();
            // v139 : jamais vers le haut ni entre égaux — une fiche qui désigne un subordonné comme responsable
            // (ex. chef de projet dont la fiche nomme son superviseur) n'ouvre rien à ce subordonné.
            var rangActeur = KyntusRoleNames.RangHierarchique(await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Role != null ? u.Role.Name : null)
                .FirstOrDefaultAsync(ct));
            if (rangActeur == 0) return ids;
            var fiches = await db.UserHrProfiles.AsNoTracking()
                .Where(p => p.UserId != userId && p.User.IsActive && p.User.SubServiceId != null
                            && !p.User.SubService!.IsArchived
                            && (p.ChefDeProjetId == guid || p.SuperviseurId == guid || p.ReferentTechniqueId == guid
                                || (p.ResponsablesSupplementaires != null && p.ResponsablesSupplementaires.Contains(cle))))
                .Select(p => new
                {
                    SubServiceId = p.User.SubServiceId!.Value,
                    Principal = p.ChefDeProjetId == guid || p.SuperviseurId == guid || p.ReferentTechniqueId == guid,
                    p.ResponsablesSupplementaires,
                    Role = p.User.Role != null ? p.User.Role.Name : null,
                })
                .ToListAsync(ct);
            ids.UnionWith(fiches
                .Where(f => KyntusRoleNames.RangHierarchique(f.Role) < rangActeur)
                .Where(f => f.Principal || ResponsablesSupplementaires.Lire(f.ResponsablesSupplementaires).Contient(guid))
                .Select(f => f.SubServiceId));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Périmètre par les fiches indisponible pour l'utilisateur {UserId}", userId);
        }
        return ids;
    }

    /// <summary>
    /// Ajoute au périmètre les responsabilités tenues dans Organisation RH (Employee Directory) :
    /// pôles d'un Chef de projet, cellules d'un Superviseur (ou Manager), services d'un Référent
    /// technique. En cas d'échec de l'appel Directory (ex. tâche de fond sans JWT), renvoie le
    /// périmètre local inchangé : jamais d'élargissement non vérifié, jamais d'exception.
    /// </summary>
    private async Task<HashSet<int>> WithChefDeProjetPolesAsync(User user, HashSet<int> ids, CancellationToken ct)
    {
        if (rebac is null || user.Guid == Guid.Empty)
            return ids;

        var roleName = user.Role?.Name
            ?? await db.Roles.AsNoTracking()
                .Where(r => r.Id == user.RoleId)
                .Select(r => r.Name)
                .FirstOrDefaultAsync(ct);

        string? kind = null;
        if (KyntusRoleNames.IsChefDeProjet(roleName) && ChefDeProjetPerimeterEnabled) kind = "ChefDeProjet";
        else if ((KyntusRoleNames.IsSuperviseur(roleName) || KyntusRoleNames.IsSupportManager(roleName)) && PerimetreAnnuaireActif) kind = "Superviseur";
        else if (KyntusRoleNames.IsReferentTechnique(roleName) && PerimetreAnnuaireActif) kind = "ReferentTechnique";
        if (kind is null)
            return ids;

        var cacheKey = kind == "ChefDeProjet"
            ? $"{KyntusCacheKeys.PlanningPerimeter(user.Id)}:cp-poles"
            : $"{KyntusCacheKeys.PlanningPerimeter(user.Id)}:annuaire-{kind}";
        List<int>? depuisAnnuaire = null;
        if (cache is not null)
            depuisAnnuaire = await cache.GetAsync<List<int>>(cacheKey, ct);

        if (depuisAnnuaire is null)
        {
            try
            {
                var noeuds = (await rebac.GetManagedNodeIdsAsync(user.Guid, kind, ct))
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(p => p.Trim())
                    .ToList();
                depuisAnnuaire = noeuds.Count == 0 ? [] : kind switch
                {
                    "ChefDeProjet" => await db.SubServices.AsNoTracking()
                        .Where(ss => ss.Service != null
                                     && ss.Service.Floor != null
                                     && ss.Service.Floor.PrimePoleId != null
                                     && noeuds.Contains(ss.Service.Floor.PrimePoleId))
                        .Select(ss => ss.Id)
                        .ToListAsync(ct),
                    "Superviseur" => await db.SubServices.AsNoTracking()
                        .Where(ss => ss.Service != null
                                     && ss.Service.PrimeCelluleId != null
                                     && noeuds.Contains(ss.Service.PrimeCelluleId))
                        .Select(ss => ss.Id)
                        .ToListAsync(ct),
                    _ => await db.SubServices.AsNoTracking()
                        .Where(ss => ss.PrimeServiceId != null && noeuds.Contains(ss.PrimeServiceId))
                        .Select(ss => ss.Id)
                        .ToListAsync(ct),
                };
                if (cache is not null)
                    await cache.SetAsync(cacheKey, depuisAnnuaire, KyntusCacheTtl.Short, ct);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Périmètre Organisation RH ({Kind}) indisponible pour l'utilisateur {UserId}", kind, user.Id);
                return ids;
            }
        }

        ids.UnionWith(depuisAnnuaire);
        return ids;
    }

    private async Task<List<int>> LoadManagedIdsAsync(User manager, CancellationToken ct)
    {
        var subServiceIds = manager.ManagedSubServices?
            .Select(s => s.SubServiceId)
            .ToList() ?? [];

        var serviceIds = manager.ManagedServices?
            .Select(s => s.ServiceId)
            .ToList() ?? [];

        if (subServiceIds.Count == 0 && serviceIds.Count == 0)
        {
            subServiceIds = await db.UserSubServices.AsNoTracking()
                .Where(x => x.UserId == manager.Id)
                .Select(x => x.SubServiceId)
                .ToListAsync(ct);
            serviceIds = await db.UserManagedServices.AsNoTracking()
                .Where(x => x.UserId == manager.Id)
                .Select(x => x.ServiceId)
                .ToListAsync(ct);
        }

        if (serviceIds.Count > 0)
        {
            var fromServices = await db.SubServices.AsNoTracking()
                .Where(ss => serviceIds.Contains(ss.ServiceId))
                .Select(ss => ss.Id)
                .ToListAsync(ct);
            subServiceIds = subServiceIds.Union(fromServices).ToList();
        }

        return subServiceIds;
    }
}
