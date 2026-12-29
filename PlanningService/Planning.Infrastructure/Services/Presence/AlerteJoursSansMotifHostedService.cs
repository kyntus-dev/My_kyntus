using Kyntus.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Planning.Application.Abstractions;
using Planning.Application.NotificationEmail;
using Planning.Application.Presence;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services.Presence;

/// <summary>
/// v213 — Chaque matin (9 h, heure de Casablanca, sauf dimanche) : cloche aux RP et superviseurs (les personnes de leur
/// périmètre), aux RH et aux Admin (toute l'entreprise) quand des jours sont restés vides sans motif. 31 derniers jours,
/// hors périodes de paie validées. Une seule cloche par personne : elle est mise à jour tant qu'elle n'est pas lue.
/// Lecture seule : aucune présence n'est modifiée.
/// </summary>
public sealed class AlerteJoursSansMotifHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<AlerteJoursSansMotifHostedService> logger) : BackgroundService
{
    private const int Heure = 9;
    private DateOnly? _dernierEnvoi;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var maintenant = HeureLocale();
                var jour = DateOnly.FromDateTime(maintenant);
                if (maintenant.Hour == Heure && maintenant.DayOfWeek != DayOfWeek.Sunday && _dernierEnvoi != jour)
                {
                    _dernierEnvoi = jour;
                    using var scope = scopeFactory.CreateScope();
                    var n = await EnvoyerAsync(scope.ServiceProvider, jour, stoppingToken);
                    logger.LogInformation("Jours sans motif : {Nombre} responsable(s) prévenu(s).", n);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Alerte des jours sans motif non envoyée.");
            }
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }

    private static DateTime HeureLocale()
    {
        foreach (var id in new[] { "Africa/Casablanca", "Morocco Standard Time" })
        {
            try { return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(id)); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return DateTime.UtcNow.AddHours(1);
    }

    private static async Task<int> EnvoyerAsync(IServiceProvider services, DateOnly aujourdhui, CancellationToken ct)
    {
        var presences = services.GetRequiredService<IPresenceService>();
        var paie = services.GetRequiredService<IPaieValidationService>();
        var notifier = services.GetRequiredService<IAppNotifier>();
        var db = services.GetRequiredService<AppDbContext>();

        var au = aujourdhui.AddDays(-1);
        var du = au.AddDays(1 - PresenceService.PeriodeMaxJours);
        var grille = await presences.GetGrilleAsync(new PresenceViewer(null, null, null, KyntusRoleNames.Rh, true), du, au, false, ct);
        if (grille is null) return 0;

        var verrouilles = new HashSet<DateOnly>();
        for (var j = du; j <= au; j = j.AddDays(1))
            if (await paie.VerrouDuJourAsync(j, ct) is not null) verrouilles.Add(j);

        var parAgent = grille.Agents
            .Select(a => (a.UserId, Nom: a.Pilote ?? a.Nom,
                Jours: (IReadOnlyList<DateOnly>)a.Jours.Where(j => j.MotifManquant && !verrouilles.Contains(j.Jour)).Select(j => j.Jour).ToList()))
            .Where(a => a.Jours.Count > 0)
            .ToList();
        if (parAgent.Count == 0) return 0;

        var comptes = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.AuthUserId != null && u.Role != null)
            .Select(u => new { u.Id, u.AuthUserId, u.Email, Role = u.Role!.Name })
            .ToListAsync(ct);
        var prevenus = 0;
        foreach (var c in comptes)
        {
            var global = string.Equals(c.Role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase)
                         || string.Equals(c.Role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);
            if (!global && !KyntusRoleNames.IsChefDeProjet(c.Role) && !KyntusRoleNames.IsSuperviseur(c.Role)) continue;
            if (await PresenceVuePersonnelle.ActiveAsync(db, c.Email, ct)) continue;

            var siens = parAgent.Where(a => a.UserId != c.Id).ToList();
            if (!global)
            {
                var auteur = await presences.ResoudreAsync(new PresenceViewer(c.AuthUserId, null, c.Email, c.Role, false), ct);
                siens = siens.Where(a => auteur.Agents?.Contains(a.UserId) == true).ToList();
            }
            if (JoursSansMotif.Message(siens.Select(a => (a.Nom, a.Jours)).ToList()) is not { } message) continue;
            prevenus += await notifier.NotifierAsync(
                new NotificationEmailRecipients(UserIds: [c.Id]),
                new AppNotification("presences", "Jours vides sans motif", message, "/presences", "JOURS-SANS-MOTIF"), ct: ct);
        }
        return prevenus;
    }
}
