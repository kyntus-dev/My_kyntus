using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Kyntus.Caching;

/// <summary>
/// Cache L1 (mémoire du service) + L2 (Redis partagé).
/// <para>v123 :</para>
/// <list type="bullet">
/// <item>Redis indisponible : le L2 est mis en pause 30 s après une erreur, au lieu d'attendre un délai de
/// connexion à chaque requête (le service reste rapide, il lit la base comme sans cache).</item>
/// <item>Une seule construction à la fois par clé : quand 50 requêtes demandent la même donnée absente du
/// cache, une seule va la chercher en base, les autres attendent son résultat.</item>
/// <item>La liste des clés mémoire se vide quand une entrée expire (elle grossissait sans fin).</item>
/// </list>
/// </summary>
public sealed class HybridCacheService(
    IMemoryCache memory,
    IDistributedCache? distributed,
    ILogger<HybridCacheService> logger,
    TimeProvider? horloge = null) : ICacheService
{
    /// <summary>Durée de pause du L2 après une erreur Redis.</summary>
    public static readonly TimeSpan PauseRedis = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly TimeProvider _horloge = horloge ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, byte> _l1Keys = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _enCours = new(StringComparer.Ordinal);
    private long _redisEnPauseJusquA; // ticks UTC ; 0 = actif

    /// <summary>Nombre de clés mémoire suivies (pour les tests et le diagnostic).</summary>
    public int ClesMemoireSuivies => _l1Keys.Count;

    /// <summary>Vrai tant que le L2 est en pause après une erreur Redis.</summary>
    public bool RedisEnPause => distributed is not null && Interlocked.Read(ref _redisEnPauseJusquA) > _horloge.GetUtcNow().UtcTicks;

    private IDistributedCache? L2 => distributed is null || RedisEnPause ? null : distributed;

    public async Task<T> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan ttl,
        CancellationToken ct = default)
    {
        if (memory.TryGetValue(key, out T? memHit) && memHit is not null)
            return memHit;

        var (trouve, fromL2) = await LireL2Async<T>(key, ct);
        if (trouve)
            return fromL2!;

        var lazy = _enCours.GetOrAdd(key, k => new Lazy<Task<object?>>(
            () => ConstruireAsync(k, factory, ttl, ct),
            LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return (T)(await lazy.Value)!;
        }
        catch (InvalidCastException)
        {
            // Même clé demandée avec un autre type : pas de partage, construction directe.
            return await factory(ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // La requête qui construisait a été annulée, pas la nôtre : on construit nous-mêmes.
            var value = await factory(ct);
            await SetAsync(key, value, ttl, ct);
            return value;
        }
    }

    private async Task<object?> ConstruireAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan ttl, CancellationToken ct)
    {
        try
        {
            var value = await factory(ct);
            await SetAsync(key, value, ttl, ct);
            return value;
        }
        finally
        {
            _enCours.TryRemove(key, out _);
        }
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        if (memory.TryGetValue(key, out T? mem) && mem is not null)
            return mem;
        var (_, value) = await LireL2Async<T>(key, ct);
        return value;
    }

    private async Task<(bool Trouve, T? Valeur)> LireL2Async<T>(string key, CancellationToken ct)
    {
        var l2 = L2;
        if (l2 is null)
            return (false, default);

        try
        {
            var bytes = await l2.GetAsync(key, ct);
            if (bytes is null || bytes.Length == 0)
                return (false, default);

            var value = JsonSerializer.Deserialize<T>(bytes, JsonOpts);
            if (value is null)
                return (false, default);
            EcrireL1(key, value, TimeSpan.FromMinutes(1)); // L1 plus court que L2
            return (true, value);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            MettreRedisEnPause(ex, "GET", key);
            return (false, default);
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        var l1Ttl = ttl < TimeSpan.FromMinutes(1) ? ttl : TimeSpan.FromMinutes(Math.Min(ttl.TotalMinutes, 2));
        EcrireL1(key, value!, l1Ttl);

        var l2 = L2;
        if (l2 is null)
            return;

        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonOpts);
            await l2.SetAsync(key, bytes, new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = ttl,
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            MettreRedisEnPause(ex, "SET", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        memory.Remove(key);
        _l1Keys.TryRemove(key, out _);

        // Une suppression doit atteindre Redis même pendant une pause : sinon une donnée périmée y resterait.
        if (distributed is null)
            return;

        try
        {
            await distributed.RemoveAsync(key, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            MettreRedisEnPause(ex, "REMOVE", key);
        }
    }

    public async Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
    {
        var matching = _l1Keys.Keys
            .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();

        foreach (var key in matching)
        {
            // RemoveAsync purge L1 + Redis pour chaque clé connue de cette instance.
            await RemoveAsync(key, ct);
        }

        // Exact known keys for common invalidation patterns
        if (prefix.StartsWith("directory:", StringComparison.Ordinal))
        {
            await RemoveAsync(KyntusCacheKeys.DirectoryOrgOverview(), ct);
        }
    }

    private void EcrireL1(string key, object value, TimeSpan ttl)
    {
        var options = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl };
        options.RegisterPostEvictionCallback(static (k, valeur, raison, etat) =>
        {
            // « Replaced » : la clé existe toujours avec une nouvelle valeur.
            if (raison != EvictionReason.Replaced && k is string cle && etat is ConcurrentDictionary<string, byte> cles)
                cles.TryRemove(cle, out _);
        }, _l1Keys);
        memory.Set(key, value, options);
        _l1Keys[key] = 0;
    }

    private void MettreRedisEnPause(Exception ex, string operation, string key)
    {
        var maintenant = _horloge.GetUtcNow().UtcTicks;
        var avant = Interlocked.Exchange(ref _redisEnPauseJusquA, maintenant + PauseRedis.Ticks);
        if (avant <= maintenant)
            logger.LogWarning(ex,
                "Redis indisponible ({Operation} {Key}) : cache partagé en pause {Secondes} s, lecture directe en base",
                operation, key, (int)PauseRedis.TotalSeconds);
        else
            logger.LogDebug(ex, "Redis {Operation} échoué pour {Key} (pause en cours)", operation, key);
    }
}
