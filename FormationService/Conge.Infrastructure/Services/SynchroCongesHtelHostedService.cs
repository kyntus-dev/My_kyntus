using Conge.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Services;

/// <summary>
/// v119 — Synchronisation automatique des congés HTEL à venir, toutes les <c>Htel:SynchroAVenir:IntervalleHeures</c>
/// heures (4 par défaut). v121 : active par défaut, coupée si les RH décochent « Synchroniser automatiquement »
/// dans Congés › Historique ; impossible sans clé interne (l'annuaire est lu sans utilisateur connecté).
/// <c>Htel:SynchroAVenir:Actif=false</c> coupe la tâche entièrement.
/// </summary>
public sealed class SynchroCongesHtelHostedService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<SynchroCongesHtelHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(configuration["Htel:SynchroAVenir:Actif"]?.Trim(), "false", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("Synchro des congés HTEL à venir : tâche automatique coupée par la configuration.");
            return;
        }
        if (string.IsNullOrWhiteSpace(configuration["CongesHtel:CleInterne"]))
        {
            logger.LogWarning("Synchro des congés HTEL à venir : clé interne CongesHtel:CleInterne absente, synchronisation automatique impossible (« Synchroniser maintenant » reste disponible).");
            return;
        }

        var heures = Math.Clamp(Entier("Htel:SynchroAVenir:IntervalleHeures", 4), 1, 24);
        var delai = Math.Clamp(Entier("Htel:SynchroAVenir:DelaiDemarrageMinutes", 5), 0, 120);
        if (!await AttendreAsync(TimeSpan.FromMinutes(delai), stoppingToken)) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                // v121 — avant toute résolution : l'annuaire est lu avec la clé du service Congés (fiches Congés
                // créées sans utilisateur connecté).
                scope.ServiceProvider.GetRequiredService<ContexteServiceInterne>().Actif = true;
                var db = scope.ServiceProvider.GetRequiredService<CongeDbContext>();
                if (await SynchroHtelParametres.AutoAsync(db, stoppingToken))
                {
                    var service = scope.ServiceProvider.GetRequiredService<ImportCongesHtelService>();
                    var r = await service.SynchroniserAVenirAsync(true, true, Guid.Empty, ImportCongesHtelService.ActeurSynchro, stoppingToken);
                    logger.LogInformation(
                        "Synchro des congés HTEL à venir : {A} ajouté(s), {R} retiré(s), {D} déjà présent(s), {E} point(s) à vérifier.",
                        r.Ajoutes.Count, r.Retires.Count, r.DejaPresents, r.Erreurs.Count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // HTEL ou l'annuaire injoignable : rien n'est modifié, nouvel essai au prochain passage.
                logger.LogWarning(ex, "Synchro des congés HTEL à venir impossible : nouvel essai dans {H} h.", heures);
            }

            if (!await AttendreAsync(TimeSpan.FromHours(heures), stoppingToken)) return;
        }
    }

    private int Entier(string cle, int defaut) =>
        int.TryParse(configuration[cle], out var n) ? n : defaut;

    private static async Task<bool> AttendreAsync(TimeSpan duree, CancellationToken ct)
    {
        try
        {
            await Task.Delay(duree, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
