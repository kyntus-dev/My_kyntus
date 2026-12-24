using System.Net.Http.Json;
using Kyntus.Iam;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Planning.Application.Abstractions;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v191 — Comptes Super Admin : comptes Admin que l'authentification désigne comme Super Admin, relus toutes les
/// 5 minutes (même règle que le journal d'actions, v67). AuthService indisponible : dernière liste connue.
/// </summary>
public sealed class SuperAdminsConnus(
    AppDbContext db,
    ILogger<SuperAdminsConnus> logger,
    IHttpClientFactory? httpClients = null) : ISuperAdminsConnus
{
    private static (HashSet<int> Ids, HashSet<Guid> Guids, DateTime Expire) _cache = (new HashSet<int>(), new HashSet<Guid>(), DateTime.MinValue);
    private static readonly SemaphoreSlim Verrou = new(1, 1);

    public async Task<(IReadOnlySet<int> Ids, IReadOnlySet<Guid> Guids)> GetAsync(CancellationToken ct = default)
    {
        var cache = _cache;
        if (cache.Expire > DateTime.UtcNow || httpClients is null)
            return (cache.Ids, cache.Guids);
        await Verrou.WaitAsync(ct);
        try
        {
            cache = _cache;
            if (cache.Expire > DateTime.UtcNow)
                return (cache.Ids, cache.Guids);
            var admins = await db.Users.AsNoTracking()
                .Where(u => u.Role != null && u.Role.Name == KyntusAdminClaims.AdminRole && u.AuthUserId != null)
                .Select(u => new { u.Id, u.Guid, u.AuthUserId })
                .ToListAsync(ct);
            var ids = new HashSet<int>();
            var guids = new HashSet<Guid>();
            var complet = true;
            var client = httpClients.CreateClient(RoleService.AuthClient);
            foreach (var a in admins)
            {
                try
                {
                    var r = await client.GetFromJsonAsync<Reponse>($"api/auth/users/from-planning/{a.AuthUserId}/super-admin", ct);
                    if (r?.SuperAdmin != true) continue;
                    ids.Add(a.Id);
                    if (a.Guid != Guid.Empty) guids.Add(a.Guid);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    complet = false;
                    logger.LogDebug(ex, "Statut Super Admin du compte {Id} non lu.", a.AuthUserId);
                }
            }
            // Lecture incomplète : la liste précédente est gardée en plus, et relue plus tôt.
            if (!complet)
            {
                ids.UnionWith(cache.Ids);
                guids.UnionWith(cache.Guids);
            }
            _cache = (ids, guids, DateTime.UtcNow.AddMinutes(complet ? 5 : 1));
            return (ids, guids);
        }
        finally
        {
            Verrou.Release();
        }
    }

    private sealed record Reponse(bool SuperAdmin);
}
