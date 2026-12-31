using EmployeeDirectory.Infrastructure.Persistence;
using Kyntus.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EmployeeDirectory.Infrastructure.Services;

/// <summary>
/// v188 — Au démarrage, renvoie le profil RH de chaque collaborateur actif aux autres modules (Congés, Planning,
/// Documents). Un profil RH reçu avant que la fiche Congés existe était perdu : la fiche gardait la date du compte
/// (ex. 01/09/2025) au lieu de la date d'ancienneté (ex. 21/07/2015). Les modules ignorent un profil inchangé.
/// Désactivable : <c>Directory:RepublierProfilsRhAuDemarrage=false</c>.
/// </summary>
public sealed class RepublicationProfilsRhAuDemarrage(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<RepublicationProfilsRhAuDemarrage> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Directory:RepublierProfilsRhAuDemarrage", true))
            return;
        try
        {
            // Laisse les autres services et la messagerie démarrer.
            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DirectoryDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();
            var actifs = await db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => e.Id).ToListAsync(stoppingToken);
            var profils = await db.EmployeeHrProfiles.AsNoTracking()
                .Where(p => actifs.Contains(p.EmployeeId))
                .ToListAsync(stoppingToken);
            foreach (var p in profils)
                await DirectoryHrProfileHelper.EnqueueHrProfileChangedAsync(outbox, p, isDeleted: false, stoppingToken);
            if (profils.Count > 0)
                await db.SaveChangesAsync(stoppingToken);
            logger.LogInformation("Profils RH renvoyés aux modules au démarrage : {Nombre}", profils.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Renvoi des profils RH au démarrage impossible.");
        }
    }
}
