using Kyntus.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace Planning.UnitTests;

/// <summary>v123 — cache partagé : pause Redis, construction unique par clé, clés mémoire libérées.</summary>
public class CacheKyntusV123Tests
{
    private sealed class RedisEnPanne : IDistributedCache
    {
        public int Appels;
        public byte[]? Get(string key) => throw new InvalidOperationException("panne");
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) { Appels++; throw new InvalidOperationException("panne"); }
        public void Refresh(string key) => throw new InvalidOperationException("panne");
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("panne");
        public void Remove(string key) => throw new InvalidOperationException("panne");
        public Task RemoveAsync(string key, CancellationToken token = default) { Appels++; throw new InvalidOperationException("panne"); }
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new InvalidOperationException("panne");
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) { Appels++; throw new InvalidOperationException("panne"); }
    }

    private sealed class Horloge : TimeProvider
    {
        public DateTimeOffset Maintenant = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Maintenant;
    }

    private static MemoryCache Memoire() => new(new MemoryCacheOptions());

    [Fact]
    public async Task Redis_en_panne_mis_en_pause_puis_reessaye_apres_30_s()
    {
        var redis = new RedisEnPanne();
        var horloge = new Horloge();
        var cache = new HybridCacheService(Memoire(), redis, NullLogger<HybridCacheService>.Instance, horloge);

        Assert.Equal(1, await cache.GetOrCreateAsync("a", _ => Task.FromResult(1), TimeSpan.FromMinutes(5)));
        var apresPremiere = redis.Appels;
        Assert.True(cache.RedisEnPause);

        // Pendant la pause : plus aucun appel à Redis en lecture/écriture.
        Assert.Equal(2, await cache.GetOrCreateAsync("b", _ => Task.FromResult(2), TimeSpan.FromMinutes(5)));
        Assert.Equal(apresPremiere, redis.Appels);

        horloge.Maintenant = horloge.Maintenant.AddSeconds(31);
        Assert.False(cache.RedisEnPause);
        await cache.GetOrCreateAsync("c", _ => Task.FromResult(3), TimeSpan.FromMinutes(5));
        Assert.True(redis.Appels > apresPremiere);
    }

    [Fact]
    public async Task Une_seule_construction_pour_des_demandes_simultanees()
    {
        var cache = new HybridCacheService(Memoire(), null, NullLogger<HybridCacheService>.Instance);
        var constructions = 0;
        var porte = new TaskCompletionSource();

        async Task<int> Fabrique(CancellationToken _)
        {
            Interlocked.Increment(ref constructions);
            await porte.Task;
            return 42;
        }

        var demandes = Enumerable.Range(0, 20)
            .Select(_ => cache.GetOrCreateAsync("cle", Fabrique, TimeSpan.FromMinutes(5)))
            .ToList();
        await Task.Delay(50);
        porte.SetResult();
        var resultats = await Task.WhenAll(demandes);

        Assert.Equal(1, constructions);
        Assert.All(resultats, r => Assert.Equal(42, r));
    }

    [Fact]
    public async Task Echec_de_construction_non_memorise()
    {
        var cache = new HybridCacheService(Memoire(), null, NullLogger<HybridCacheService>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cache.GetOrCreateAsync<int>("x", _ => throw new InvalidOperationException("base"), TimeSpan.FromMinutes(1)));
        Assert.Equal(7, await cache.GetOrCreateAsync("x", _ => Task.FromResult(7), TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Cles_memoire_liberees_a_la_suppression_et_a_l_expiration()
    {
        var memoire = Memoire();
        var cache = new HybridCacheService(memoire, null, NullLogger<HybridCacheService>.Instance);
        await cache.SetAsync("k1", 1, TimeSpan.FromMinutes(1));
        await cache.SetAsync("k2", 2, TimeSpan.FromMinutes(1));
        Assert.Equal(2, cache.ClesMemoireSuivies);

        await cache.RemoveAsync("k1");
        Assert.Equal(1, cache.ClesMemoireSuivies);

        memoire.Compact(1.0); // expulse tout, comme une expiration
        // Rappels d'expulsion asynchrones : jusqu'à 5 s sur un serveur occupé (100 ms fixes ne suffisaient pas toujours).
        for (var i = 0; i < 100 && cache.ClesMemoireSuivies > 0; i++) await Task.Delay(50);
        Assert.Equal(0, cache.ClesMemoireSuivies);
    }

    [Fact]
    public void Options_redis_mot_de_passe_et_delais()
    {
        var o = ServiceCollectionExtensions.OptionsRedis("redis:6379", "secret");
        Assert.Equal("secret", o.Password);
        Assert.False(o.AbortOnConnectFail);
        Assert.Equal(2000, o.ConnectTimeout);

        var garde = ServiceCollectionExtensions.OptionsRedis("redis:6379,password=deja,connectTimeout=5000", "autre");
        Assert.Equal("deja", garde.Password);
        Assert.Equal(5000, garde.ConnectTimeout);

        Assert.Null(ServiceCollectionExtensions.OptionsRedis("redis:6379", "").Password);
    }
}
