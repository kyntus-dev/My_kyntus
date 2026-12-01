using System.Globalization;
using System.Net.Http.Json;
using Conge.Application.Abstractions;
using Conge.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Services;

/// <summary>
/// v99 — Samedis travaillés d'un agent, lus dans le Planning (GET api/planning/samedis-travailles),
/// avec le jeton de l'utilisateur. Toute erreur (Planning injoignable, refus, réponse illisible) donne
/// <see cref="CalendrierSamedis.NonVerifie"/> : aucun samedi décompté, comme avant la v99, et le décompte
/// le signale — jamais un congé bloqué parce que le Planning ne répond pas.
/// </summary>
public sealed class PlanningCalendrierSamedisProvider(
    IHttpClientFactory httpFactory,
    ILogger<PlanningCalendrierSamedisProvider> logger) : ICalendrierSamedisProvider
{
    public const string ClientName = "planning-samedis";

    public async Task<CalendrierSamedis> ObtenirAsync(Guid employeId, DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        if (au < du) (du, au) = (au, du);
        try
        {
            using var delai = CancellationTokenSource.CreateLinkedTokenSource(ct);
            delai.CancelAfter(TimeSpan.FromSeconds(5));
            var url = $"api/planning/samedis-travailles?employeId={employeId}"
                + $"&du={du.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                + $"&au={au.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
            using var reponse = await httpFactory.CreateClient(ClientName).GetAsync(url, delai.Token);
            if (!reponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Samedis travaillés de {EmployeId} : Planning a répondu {Code} ; aucun samedi décompté.",
                    employeId, (int)reponse.StatusCode);
                return CalendrierSamedis.NonVerifie();
            }

            var corps = await reponse.Content.ReadFromJsonAsync<Reponse>(cancellationToken: delai.Token);
            if (corps is null) return CalendrierSamedis.NonVerifie();
            var samedis = new List<(DateOnly, double)>();
            foreach (var s in corps.Samedis ?? [])
                if (DateOnly.TryParseExact(s.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jour))
                    samedis.Add((jour, s.Fraction));
            return CalendrierSamedis.Depuis(samedis, string.IsNullOrWhiteSpace(corps.Regle) ? "selon le Planning" : corps.Regle);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Samedis travaillés de {EmployeId} : Planning injoignable ; aucun samedi décompté.", employeId);
            return CalendrierSamedis.NonVerifie();
        }
    }

    private sealed record Reponse(string? Regle, List<Samedi>? Samedis);

    private sealed record Samedi(string? Date, double Fraction);
}
