using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services.Pointage;

/// <summary>
/// Synchronisation ZKBio Time → My-Kyntus, appelée chaque minute par <see cref="PointageSyncHostedService"/>.
///
/// - relit la fenêtre récente (48 h par défaut) : une pointeuse momentanément hors ligne envoie
///   ses pointages plus tard (jusqu'à 7 h constatées le 02/11/2026) ;
/// - relit les 7 derniers jours une fois par nuit, et l'historique initial au premier passage ;
/// - n'ajoute que les pointages absents (clé = identifiant ZKBio Time) : aucun doublon ;
/// - crée la correspondance de chaque nouvel ID pointeuse, rapprochée par le nom quand c'est
///   sans ambiguïté (statut « Auto », à valider par RH) ;
/// - v216 : retire les pointages supprimés dans ZKBio Time, sur la période relue (voir <see cref="PointageRetraits"/>).
/// ZKBio Time n'est jamais modifié.
/// </summary>
public sealed class PointageSyncService(
    AppDbContext db,
    BioTimeClient client,
    IOptionsMonitor<PointageOptions> options,
    ILogger<PointageSyncService> logger) : IPointageSyncService
{
    public async Task<int> SynchroniserAsync(CancellationToken ct = default)
    {
        var o = options.CurrentValue;
        if (!o.Enabled || string.IsNullOrWhiteSpace(o.BaseUrl) || string.IsNullOrWhiteSpace(o.Username))
            return 0;

        var state = await db.PointageSyncStates.FirstOrDefaultAsync(s => s.Id == PointageSyncState.SingletonId, ct);
        if (state is null)
        {
            state = new PointageSyncState();
            db.PointageSyncStates.Add(state);
        }

        var nowUtc = DateTime.UtcNow;
        // Heures ZKBio Time = heure locale de la pointeuse : marge de ±3 h autour de l'UTC.
        var fin = DateTime.SpecifyKind(nowUtc.AddHours(3), DateTimeKind.Unspecified);
        var heures = state.DerniereSynchro is null
            ? o.HistoriqueInitialJours * 24
            : NeedsNightlyReread(state, nowUtc) ? o.RelectureJours * 24 : o.FenetreHeures;
        var debut = DateTime.SpecifyKind(nowUtc.AddHours(-heures - 3), DateTimeKind.Unspecified);

        var lecture = await client.LireTransactionsAsync(debut, fin, ct);
        var ajoutes = await EnregistrerAsync(lecture.Transactions, ct);
        var alerte = await RetirerSupprimesAsync(lecture, debut, fin, ct);

        if (state.DerniereSynchroCollaborateurs is null || nowUtc - state.DerniereSynchroCollaborateurs > TimeSpan.FromHours(1))
        {
            var employes = await client.GetEmployeesAsync(ct);
            await MettreAJourCorrespondancesAsync(
                employes.Select(e => (e.EmpCode, e.FirstName, e.LastName, e.Department)), ct);
            state.DerniereSynchroCollaborateurs = nowUtc;
        }

        if (heures >= o.RelectureJours * 24)
            state.DerniereRelectureComplete = nowUtc;
        state.DerniereSynchro = nowUtc;
        state.DerniersPointagesRecus = ajoutes;
        state.DerniereErreur = alerte;
        if (alerte is not null)
            state.DerniereErreurAt = nowUtc;
        await db.SaveChangesAsync(ct);

        if (ajoutes > 0)
            logger.LogInformation("Pointage : {Count} nouveau(x) pointage(s) ZKBio Time.", ajoutes);
        return ajoutes;
    }

    /// <summary>Relecture longue une fois par jour, après 1 h du matin (UTC).</summary>
    internal static bool NeedsNightlyReread(PointageSyncState state, DateTime nowUtc) =>
        nowUtc.Hour >= 1
        && (state.DerniereRelectureComplete is null || state.DerniereRelectureComplete.Value.Date < nowUtc.Date);

    internal async Task<int> EnregistrerAsync(IReadOnlyList<BioTimeTransaction> transactions, CancellationToken ct)
    {
        if (transactions.Count == 0)
            return 0;

        var ids = transactions.Select(t => t.Id).Distinct().ToList();
        var existants = new HashSet<long>();
        foreach (var chunk in ids.Chunk(2000))
        {
            // v216 : y compris les pointages retirés, pour ne pas les ajouter une seconde fois.
            var part = await db.PointagesBruts.IgnoreQueryFilters().AsNoTracking()
                .Where(p => chunk.Contains(p.Id))
                .Select(p => new { p.Id, Retire = p.RetireLe != null })
                .ToListAsync(ct);
            existants.UnionWith(part.Select(p => p.Id));
            await RemettreAsync(part.Where(p => p.Retire).Select(p => p.Id).ToList(), transactions, ct);
        }

        var nouveaux = transactions
            .Where(t => !existants.Contains(t.Id))
            .GroupBy(t => t.Id)
            .Select(g => g.First())
            .ToList();
        foreach (var t in nouveaux)
        {
            db.PointagesBruts.Add(new PointageBrut
            {
                Id = t.Id,
                EmpCode = t.EmpCode,
                PunchTime = t.PunchTime,
                UploadTime = t.UploadTime,
                TerminalSn = Truncate(t.TerminalSn, 64),
                TerminalAlias = Truncate(t.TerminalAlias, 128),
                VerifyType = t.VerifyType,
                NomBioTime = Truncate($"{t.LastName} {t.FirstName}".Trim(), 200),
                ReceivedAt = DateTime.UtcNow,
            });
        }

        await MettreAJourCorrespondancesAsync(
            nouveaux.Select(t => (t.EmpCode, t.FirstName, t.LastName, t.Department)), ct);
        await db.SaveChangesAsync(ct);
        return nouveaux.Count;
    }

    /// <summary>v216 — Pointages retirés que ZKBio Time renvoie de nouveau : ils reviennent, avec leurs valeurs actuelles.</summary>
    private async Task RemettreAsync(List<long> ids, IReadOnlyList<BioTimeTransaction> transactions, CancellationToken ct)
    {
        if (ids.Count == 0)
            return;
        var retires = await db.PointagesBruts.IgnoreQueryFilters().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        foreach (var p in retires)
        {
            var t = transactions.First(x => x.Id == p.Id);
            p.EmpCode = t.EmpCode;
            p.PunchTime = t.PunchTime;
            p.UploadTime = t.UploadTime;
            p.RetireLe = null;
        }
        logger.LogInformation("Pointage : {Count} pointage(s) de nouveau présent(s) dans ZKBio Time, remis.", retires.Count);
    }

    /// <summary>
    /// v216 — Retire les pointages supprimés dans ZKBio Time. Chacun est vérifié par une seconde lecture ; au moindre
    /// doute (lecture incomplète, personne absente de ZKBio Time, trop de disparitions d'un coup), rien n'est retiré.
    /// </summary>
    /// <returns>Message à afficher à RH et Admin si les retraits ont été suspendus ; sinon null.</returns>
    internal async Task<string?> RetirerSupprimesAsync(BioTimeLecture lecture, DateTime debut, DateTime fin, CancellationToken ct)
    {
        if (!PointageRetraits.Fiable(lecture, debut, fin))
            return null;

        var connus = await db.PointagesBruts.AsNoTracking()
            .Where(p => p.PunchTime >= debut && p.PunchTime <= fin)
            .Select(p => new PointageRetraits.Connu(p.Id, p.EmpCode, p.PunchTime, p.UploadTime))
            .ToListAsync(ct);
        if (PointageRetraits.Absents(connus, lecture, debut, fin).Count == 0)
            return null;

        try
        {
            var codes = (await client.GetEmployeesAsync(ct)).Select(e => e.EmpCode).ToHashSet(StringComparer.Ordinal);
            var absents = PointageRetraits.Absents(connus, lecture, debut, fin, codes);
            if (absents.Count > options.CurrentValue.RetraitsMaxParPassage)
            {
                logger.LogWarning("Pointage : {Count} pointages absents de ZKBio Time d'un coup, aucun retiré.", absents.Count);
                return $"{absents.Count} pointages ont disparu de ZKBio Time d'un coup : par sécurité, aucun n'a été retiré de My Kyntus.";
            }

            var confirmes = new List<long>();
            foreach (var p in absents)
                if (await EstSupprimeAsync(p, ct))
                    confirmes.Add(p.Id);
            if (confirmes.Count == 0)
                return null;

            foreach (var p in await db.PointagesBruts.Where(p => confirmes.Contains(p.Id)).ToListAsync(ct))
            {
                p.RetireLe = DateTime.UtcNow;
                logger.LogInformation(
                    "Pointage {Id} (ID pointeuse {Code}, {Heure:dd/MM/yyyy HH:mm}) supprimé dans ZKBio Time : retiré.",
                    p.Id, p.EmpCode, p.PunchTime);
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                   || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            // La lecture principale est enregistrée ; la vérification reprendra au prochain passage.
            logger.LogWarning(ex, "Pointage : suppressions ZKBio Time non vérifiées, nouvel essai au prochain passage.");
        }
        return null;
    }

    private async Task<bool> EstSupprimeAsync(PointageRetraits.Connu p, CancellationToken ct)
    {
        foreach (var (debut, fin) in PointageRetraits.Verifications(p))
        {
            var relu = await client.LireTransactionsAsync(debut, fin, ct);
            if (!relu.Complete || relu.Ids.Contains(p.Id))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Crée les correspondances manquantes (rapprochement par le nom si un seul collaborateur actif
    /// correspond) et complète le nom / département ZKBio Time. Ne remplace jamais un choix de RH.
    /// </summary>
    internal async Task MettreAJourCorrespondancesAsync(
        IEnumerable<(string EmpCode, string? FirstName, string? LastName, string? Department)> source,
        CancellationToken ct)
    {
        var parCode = source
            .Where(s => !string.IsNullOrWhiteSpace(s.EmpCode))
            .GroupBy(s => s.EmpCode.Trim())
            .ToDictionary(g => g.Key, g => g.First());
        if (parCode.Count == 0)
            return;

        var codes = parCode.Keys.ToList();
        var existantes = await db.PointageCorrespondances
            .Where(c => codes.Contains(c.EmpCode))
            .ToDictionaryAsync(c => c.EmpCode, ct);

        Dictionary<string, List<int>>? index = null;
        foreach (var (code, s) in parCode)
        {
            var nom = Truncate($"{s.LastName} {s.FirstName}".Trim(), 200);
            if (existantes.TryGetValue(code, out var c))
            {
                if (!string.IsNullOrWhiteSpace(nom)) c.NomBioTime = nom;
                if (!string.IsNullOrWhiteSpace(s.Department)) c.DepartementBioTime = Truncate(s.Department, 200);
                continue;
            }

            index ??= await BuildNameIndexAsync(ct);
            var key = PointageNameMatcher.Cle(s.FirstName, s.LastName);
            var candidats = key.Length > 0 && index.TryGetValue(key, out var ids) ? ids : new List<int>();
            db.PointageCorrespondances.Add(new PointageCorrespondance
            {
                EmpCode = code,
                UserId = candidats.Count == 1 ? candidats[0] : null,
                Statut = candidats.Count == 1 ? PointageCorrespondanceStatuts.Auto : PointageCorrespondanceStatuts.AValider,
                NomBioTime = nom,
                DepartementBioTime = Truncate(s.Department, 200),
                UpdatedAt = DateTime.UtcNow,
            });
        }
    }

    private async Task<Dictionary<string, List<int>>> BuildNameIndexAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive)
            .Select(u => new { u.Id, u.FirstName, u.LastName })
            .ToListAsync(ct);
        return users
            .GroupBy(u => PointageNameMatcher.Cle(u.FirstName, u.LastName))
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => g.Select(u => u.Id).ToList());
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
}
