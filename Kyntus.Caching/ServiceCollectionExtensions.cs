using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Kyntus.Caching;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Enregistre L1 (IMemoryCache) + L2 Redis si <c>KYNTUS_REDIS_CONNECTION</c> ou
    /// <c>ConnectionStrings:Redis</c> / <c>Caching:Redis</c> est défini ; sinon L1 seul.
    /// </summary>
    public static IServiceCollection AddKyntusCaching(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();

        var redis =
            configuration["KYNTUS_REDIS_CONNECTION"]
            ?? configuration.GetConnectionString("Redis")
            ?? configuration["Caching:Redis"]
            ?? configuration["Redis:ConnectionString"];

        if (!string.IsNullOrWhiteSpace(redis))
        {
            var options = OptionsRedis(redis, configuration["Caching:RedisPassword"]);
            services.AddStackExchangeRedisCache(o =>
            {
                o.ConfigurationOptions = options;
                o.InstanceName = configuration["Caching:InstanceName"] ?? "kyntus:";
            });
        }
        else
        {
            // Placeholder so HybridCacheService can inject IDistributedCache optionally via factory
            services.TryAddSingleton<IDistributedCache, NullDistributedCache>();
        }

        services.AddSingleton<ICacheService>(sp =>
        {
            var memory = sp.GetRequiredService<IMemoryCache>();
            var log = sp.GetRequiredService<ILogger<HybridCacheService>>();
            IDistributedCache? distributed = null;
            if (!string.IsNullOrWhiteSpace(redis))
            {
                try
                {
                    distributed = sp.GetService<IDistributedCache>();
                    if (distributed is NullDistributedCache)
                        distributed = null;
                }
                catch
                {
                    distributed = null;
                }
            }

            return new HybridCacheService(memory, distributed, log);
        });

        return services;
    }

    /// <summary>
    /// v123 — Options de connexion Redis : mot de passe (<c>Caching:RedisPassword</c>) ajouté s'il n'est pas déjà
    /// dans la chaîne ; jamais d'arrêt si Redis est absent au démarrage ; délais courts (2 s pour se connecter,
    /// 1 s par opération) pour qu'un Redis lent ne ralentisse pas les écrans.
    /// </summary>
    public static StackExchange.Redis.ConfigurationOptions OptionsRedis(string connexion, string? motDePasse)
    {
        var o = StackExchange.Redis.ConfigurationOptions.Parse(connexion.Trim(), ignoreUnknown: true);
        var brut = connexion.ToLowerInvariant();
        if (string.IsNullOrEmpty(o.Password) && !string.IsNullOrWhiteSpace(motDePasse))
            o.Password = motDePasse.Trim();
        if (!brut.Contains("abortconnect"))
            o.AbortOnConnectFail = false;
        if (!brut.Contains("connecttimeout"))
            o.ConnectTimeout = 2000;
        if (!brut.Contains("synctimeout"))
            o.SyncTimeout = 1000;
        if (!brut.Contains("asynctimeout"))
            o.AsyncTimeout = 1000;
        return o;
    }
}

/// <summary>No-op distributed cache when Redis is not configured.</summary>
internal sealed class NullDistributedCache : IDistributedCache
{
    public byte[]? Get(string key) => null;
    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult<byte[]?>(null);
    public void Refresh(string key) { }
    public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    public void Remove(string key) { }
    public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { }
    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
        Task.CompletedTask;
}
