using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Conge.Application.Abstractions;
using Conge.Application.Contracts;
using Conge.Domain.Entities;
using Conge.Domain.Enums;
using Conge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Services;

/// <summary>v119 — Un congé HTEL à venir, tel qu'affiché dans le rapport de synchronisation.</summary>
public sealed record CongeHtelAVenir(string Nom, DateTime Du, DateTime Au, double Jours);

/// <summary>
/// v119 — Rapport de synchronisation des congés HTEL à venir (aperçu ou appliqué).
/// <paramref name="DejaPresents"/> : périodes déjà reprises ; <paramref name="DejaDansMyKyntus"/> : périodes
/// ignorées parce qu'une demande MyKyntus couvre déjà ces dates (la demande MyKyntus fait foi).
/// </summary>
public sealed record SynchroHtelAVenirRapport(
    DateTime Le,
    bool Appliquee,
    bool Automatique,
    int FichesHtel,
    int PeriodesAVenir,
    int DejaPresents,
    IReadOnlyList<CongeHtelAVenir> Ajoutes,
    IReadOnlyList<CongeHtelAVenir> Retires,
    IReadOnlyList<CongeHtelAVenir> DejaDansMyKyntus,
    IReadOnlyList<ImportHtelPersonne> NonRattachees,
    IReadOnlyList<string> Erreurs,
    DateTime? DepuisLe = null,
    int Reconfirmes = 0,
    IReadOnlyList<CongeHtelAVenir>? Reattribues = null);

/// <summary>v119 — Dernière synchronisation enregistrée (affichée aux RH).</summary>
public sealed record SynchroHtelAVenirEtat(bool Auto, bool CleInterne, DateTime? DerniereLe, bool? DerniereAutomatique,
    int? DerniersAjoutes, int? DerniersRetires, int? DernieresErreurs);

/// <summary>
/// v119 — Décisions de la synchronisation, sans base ni réseau (testable) : quelles périodes HTEL à venir
/// ajouter, lesquelles retirer, lesquelles sont déjà présentes ou déjà couvertes par MyKyntus.
/// </summary>
public static class PlanSynchroHtel
{
    /// <summary>Période HTEL à venir ou en cours, rattachée à un agent.</summary>
    public sealed record Periode(int HtelId, Guid EmployeId, string Nom, string HtelNom, DateTime Du, DateTime Au, double Jours, string? Statut);

    /// <summary>Lien déjà enregistré (table conges_htel_importes).</summary>
    public sealed record Lien(int HtelId, DateTime Du, DateTime Au, Guid DemandeId, bool Synchro);

    /// <summary>Demande MyKyntus en cours ou validée.</summary>
    public sealed record Demande(Guid Id, Guid EmployeId, DateTime Debut, DateTime Fin);

    public sealed record Resultat(
        List<Periode> Ajouts, List<Lien> Retraits, int DejaPresents, List<Periode> DejaDansMyKyntus, List<string> Erreurs);

    /// <param name="aVenir">Périodes rattachées dont la fin n'est pas passée.</param>
    /// <param name="clesHtel">Toutes les périodes à venir lues dans HTEL (rattachées ou non).</param>
    /// <param name="fichesLues">Fiches HTEL présentes dans la réponse de l'API.</param>
    /// <param name="derniereAnneeLue">Dernière année lue avec succès dans l'API.</param>
    public static Resultat Calculer(
        IReadOnlyList<Periode> aVenir,
        IReadOnlySet<(int HtelId, DateTime Du, DateTime Au)> clesHtel,
        IReadOnlySet<int> fichesLues,
        int derniereAnneeLue,
        IReadOnlyList<Lien> liens,
        IReadOnlyList<Demande> demandes,
        DateTime aujourdhui)
    {
        // Retraits : seulement des congés posés par la synchronisation, pas encore terminés, dont la fiche a
        // bien été lue (une fiche absente de la réponse ne prouve rien) et que HTEL ne porte plus.
        var retraits = liens
            .Where(l => l.Synchro && l.Au.Date >= aujourdhui.Date && fichesLues.Contains(l.HtelId)
                        && l.Du.Year <= derniereAnneeLue && !clesHtel.Contains((l.HtelId, l.Du.Date, l.Au.Date)))
            .ToList();
        var retires = retraits.Select(l => l.DemandeId).ToHashSet();
        var dejaLies = liens.Select(l => (l.HtelId, l.Du.Date, l.Au.Date)).ToHashSet();
        var parAgent = demandes.Where(d => !retires.Contains(d.Id))
            .GroupBy(d => d.EmployeId).ToDictionary(g => g.Key, g => g.ToList());

        var ajouts = new List<Periode>();
        var couvertes = new List<Periode>();
        var erreurs = new List<string>();
        var deja = 0;
        foreach (var p in aVenir.OrderBy(p => p.Du))
        {
            if (dejaLies.Contains((p.HtelId, p.Du.Date, p.Au.Date))) { deja++; continue; }
            if (parAgent.TryGetValue(p.EmployeId, out var dem)
                && dem.Any(d => d.Debut.Date <= p.Au.Date && p.Du.Date <= d.Fin.Date))
            {
                couvertes.Add(p);
                continue;
            }
            if (ajouts.Any(a => a.EmployeId == p.EmployeId && a.Du.Date <= p.Au.Date && p.Du.Date <= a.Au.Date))
            {
                erreurs.Add($"{p.Nom} : périodes HTEL qui se chevauchent ({p.Du:dd/MM/yyyy} → {p.Au:dd/MM/yyyy}), seule la première est reprise.");
                continue;
            }
            ajouts.Add(p);
        }
        return new(ajouts, retraits, deja, couvertes, erreurs);
    }
}

/// <summary>v119 — Réglages de la synchronisation (table conges_parametres).</summary>
public static class SynchroHtelParametres
{
    public const string CleAuto = "htel_avenir_auto";
    public const string CleDerniere = "htel_avenir_derniere";

    private sealed class Ligne
    {
        public string Valeur { get; set; } = string.Empty;
    }

    private static async Task<string?> LireAsync(CongeDbContext db, string cle, CancellationToken ct)
    {
        try
        {
            return (await db.Database
                .SqlQuery<Ligne>($"""SELECT "Valeur" FROM conges_parametres WHERE "Cle" = {cle}""")
                .FirstOrDefaultAsync(ct))?.Valeur;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static Task EcrireAsync(CongeDbContext db, string cle, string valeur, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO conges_parametres ("Cle", "Valeur", "ModifieLe") VALUES ({cle}, {valeur}, now())
            ON CONFLICT ("Cle") DO UPDATE SET "Valeur" = EXCLUDED."Valeur", "ModifieLe" = now()
            """, ct);

    /// <summary>
    /// Synchronisation automatique : v121, active par défaut ; seule une case décochée par les RH (« 0 ») la coupe.
    /// </summary>
    public static async Task<bool> AutoAsync(CongeDbContext db, CancellationToken ct) =>
        await LireAsync(db, CleAuto, ct) != "0";

    public static Task DefinirAutoAsync(CongeDbContext db, bool actif, CancellationToken ct) =>
        EcrireAsync(db, CleAuto, actif ? "1" : "0", ct);

    public static Task EnregistrerDerniereAsync(CongeDbContext db, SynchroHtelAVenirRapport r, CancellationToken ct) =>
        EcrireAsync(db, CleDerniere, string.Join(';',
            r.Le.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            r.Automatique ? "auto" : "manuel",
            r.Ajoutes.Count.ToString(CultureInfo.InvariantCulture),
            r.Retires.Count.ToString(CultureInfo.InvariantCulture),
            r.Erreurs.Count.ToString(CultureInfo.InvariantCulture)), ct);

    public static async Task<SynchroHtelAVenirEtat> EtatAsync(CongeDbContext db, bool cleInterne, CancellationToken ct)
    {
        var auto = await AutoAsync(db, ct);
        var v = (await LireAsync(db, CleDerniere, ct))?.Split(';');
        if (v is not { Length: 5 }
            || !DateTime.TryParse(v[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var le))
            return new(auto, cleInterne, null, null, null, null, null);
        static int? N(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
        return new(auto, cleInterne, DateTime.SpecifyKind(le, DateTimeKind.Utc), v[1] == "auto", N(v[2]), N(v[3]), N(v[4]));
    }
}

public sealed partial class ImportCongesHtelService
{
    /// <summary>v119 — Motif des congés HTEL à venir repris automatiquement.</summary>
    public const string MotifAVenir = "Congé HTEL (calendrier de présence)";
    public const string ActeurSynchro = "Synchronisation HTEL";
    public const string ClientDirectoryInterne = "directory-interne";

    private static readonly SemaphoreSlim VerrouSynchro = new(1, 1);

    private sealed class LienSynchroSql
    {
        public int HtelId { get; set; }
        public DateTime Du { get; set; }
        public DateTime Au { get; set; }
        public Guid DemandeId { get; set; }
        public bool Synchro { get; set; }
    }

    /// <summary>
    /// v119 — Congés validés dans HTEL (calendrier de présence) à venir ou en cours, absents de MyKyntus :
    /// repris comme congés validés (soldes déduits), leur absence est envoyée au Planning (tableau de présence,
    /// journées des plannings existants marquées en congé, sans régénération) ; personne n'est notifié.
    /// Une période retirée de HTEL est retirée de MyKyntus (jours rendus). Une demande MyKyntus fait foi.
    /// <paramref name="automatique"/> : appel de la tâche de fond (annuaire lu avec la clé interne).
    /// </summary>
    public async Task<SynchroHtelAVenirRapport> SynchroniserAVenirAsync(
        bool appliquer, bool automatique, Guid acteurId, string? acteurNom, CancellationToken ct)
    {
        if (!appliquer)
            return await SynchroniserAVenirSansVerrouAsync(false, automatique, acteurId, acteurNom, ct);
        if (!await VerrouSynchro.WaitAsync(TimeSpan.FromSeconds(5), ct))
            throw new InvalidOperationException("Une synchronisation des congés HTEL est déjà en cours, réessayez dans une minute.");
        try
        {
            var r = await SynchroniserAVenirSansVerrouAsync(true, automatique, acteurId, acteurNom, ct);
            try { await SynchroHtelParametres.EnregistrerDerniereAsync(db, r, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogDebug(ex, "Synchro HTEL : bilan non enregistré."); }
            return r;
        }
        finally
        {
            VerrouSynchro.Release();
        }
    }

    private async Task<SynchroHtelAVenirRapport> SynchroniserAVenirSansVerrouAsync(
        bool appliquer, bool automatique, Guid acteurId, string? acteurNom, CancellationToken ct)
    {
        var aujourdhui = DateTime.Today;
        var erreurs = new List<string>();

        // ── Lecture HTEL : l'année en cours, la précédente (v121) et la suivante à partir d'octobre ────────
        // v121 — fenêtre : tout congé HTEL qui se termine depuis le 1er janvier de l'an dernier (début du
        // compteur cumulé), passé, en cours ou à venir ; les plus anciens restent à la reprise de l'historique.
        var fiches = await LireHtelAsync(aujourdhui.Year, ct);
        var debutFenetre = new DateTime(aujourdhui.Year - 1, 1, 1);
        try
        {
            fiches = Fusionner(await LireHtelAsync(aujourdhui.Year - 1, ct), fiches);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            debutFenetre = new DateTime(aujourdhui.Year, 1, 1);
            erreurs.Add($"Année {aujourdhui.Year - 1} non lue dans HTEL : ses congés seront repris à la prochaine synchronisation.");
            logger.LogWarning(ex, "Synchro HTEL : année {Annee} non lue.", aujourdhui.Year - 1);
        }
        var derniereAnneeLue = aujourdhui.Year;
        if (aujourdhui.Month >= 10)
        {
            try
            {
                fiches = Fusionner(fiches, await LireHtelAsync(aujourdhui.Year + 1, ct));
                derniereAnneeLue = aujourdhui.Year + 1;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                erreurs.Add($"Année {aujourdhui.Year + 1} non lue dans HTEL : ses congés seront repris à la prochaine synchronisation.");
                logger.LogWarning(ex, "Synchro HTEL : année {Annee} non lue.", aujourdhui.Year + 1);
            }
        }

        var agents = automatique ? await LireAgentsInterneAsync(ct) : await LireAgentsAsync(ct);
        var (rattachees, nonRattachees, _, _) = Rattacher(fiches, agents);

        bool Lire(PeriodeHtel p, out DateTime du, out DateTime au) =>
            DateTime.TryParseExact(p.Du, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out du)
            & DateTime.TryParseExact(p.Au, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out au);

        var clesHtel = new HashSet<(int, DateTime, DateTime)>();
        var fichesAVenir = new HashSet<int>();
        foreach (var f in fiches)
            foreach (var p in f.Periodes)
                if (Lire(p, out var du, out var au))
                {
                    if (au.Date >= aujourdhui) clesHtel.Add((f.Id, du.Date, au.Date));
                    if (au.Date >= debutFenetre) fichesAVenir.Add(f.Id);
                }

        var aVenir = new List<PlanSynchroHtel.Periode>();
        foreach (var (f, a) in rattachees)
        {
            var nom = $"{a.LastName} {a.FirstName}".Trim();
            foreach (var p in f.Periodes)
            {
                if (!Lire(p, out var du, out var au))
                {
                    erreurs.Add($"{nom} : période illisible ({p.Du} → {p.Au}).");
                    continue;
                }
                if (au.Date < debutFenetre || au.Date < du.Date) continue;
                var jours = p.JoursTotal ?? p.Jours;
                if (jours is not > 0) continue;
                aVenir.Add(new(f.Id, a.Id, nom, f.Nom ?? "", du.Date, au.Date, jours.Value, p.Statut));
            }
        }

        // ── v124 : périodes portées par un autre agent que celui de la liaison HTEL (liaison corrigée après la
        // reprise, liaisons inversées) : retirées de cet agent, puis reprises ci-dessous chez le bon. ──────────
        var proprietaires = PlanRattachementHtel.ProprietairesParLiaison(agents.Select(a => (a.Id, a.IdTechnicien)));
        var liensAgents = await LireLiensAgentsAsync(ct);
        var malRattaches = PlanRattachementHtel.MalRattaches(liensAgents, proprietaires, debutFenetre);
        var anciensMalRattaches = PlanRattachementHtel.MalRattaches(liensAgents, proprietaires, DateTime.MinValue).Count - malRattaches.Count;
        if (anciensMalRattaches > 0)
            erreurs.Add($"{anciensMalRattaches} congé(s) HTEL terminé(s) avant le {debutFenetre:dd/MM/yyyy} rattaché(s) à un autre agent que celui de la liaison HTEL : "
                        + "hors de la fenêtre de synchronisation, non déplacé(s) (à revoir avec la reprise de l'historique).");
        var reattribues = new List<CongeHtelAVenir>();
        var horsRattachement = new HashSet<Guid>();
        if (malRattaches.Count > 0)
        {
            var nomsAgents = agents.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => $"{g.First().LastName} {g.First().FirstName}".Trim());
            var idsMal = malRattaches.Select(l => l.DemandeId).ToList();
            var joursMal = await db.DemandeConges.AsNoTracking().Where(d => idsMal.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, d => d.NombreJours, ct);
            reattribues = DecrireReattributions(malRattaches, proprietaires, nomsAgents, joursMal);
            if (!appliquer || await RetirerMalRattachesAsync(malRattaches, erreurs, ct))
                horsRattachement = idsMal.ToHashSet();
            else
                reattribues.Clear();
        }

        var liens = (await db.Database.SqlQuery<LienSynchroSql>($"""
                SELECT "HtelId", "Du"::timestamp AS "Du", "Au"::timestamp AS "Au", "DemandeId", "Synchro" FROM conges_htel_importes
                """).ToListAsync(ct))
            .Where(l => !horsRattachement.Contains(l.DemandeId))
            .Select(l => new PlanSynchroHtel.Lien(l.HtelId, l.Du.Date, l.Au.Date, l.DemandeId, l.Synchro))
            .ToList();
        var employes = aVenir.Select(p => p.EmployeId).Distinct().ToList();
        var demandes = await db.DemandeConges.AsNoTracking()
            .Where(d => employes.Contains(d.EmployeId)
                        && (d.Statut == StatutDemande.EnAttente || d.Statut == StatutDemande.EnAttenteRh || d.Statut == StatutDemande.Validee))
            .Select(d => new PlanSynchroHtel.Demande(d.Id, d.EmployeId, d.DateDebut, d.DateFin))
            .ToListAsync(ct);

        var plan = PlanSynchroHtel.Calculer(aVenir, clesHtel, fiches.Select(f => f.Id).ToHashSet(), derniereAnneeLue, liens, demandes, aujourdhui);
        erreurs.AddRange(plan.Erreurs);

        var nomsRetraits = new Dictionary<Guid, CongeHtelAVenir>();
        var ajoutes = new List<CongeHtelAVenir>();
        var reconfirmes = 0;
        if (appliquer)
        {
            if (plan.Retraits.Count > 0)
                await RetirerAVenirAsync(plan.Retraits, nomsRetraits, erreurs, ct);
            // Avant les ajouts : seuls les congés déjà synchronisés sont renvoyés.
            reconfirmes = await ReconfirmerAsync(plan, aujourdhui, ct);
            if (plan.Ajouts.Count > 0)
                ajoutes = await AjouterAVenirAsync(plan.Ajouts, acteurId, acteurNom ?? ActeurSynchro, erreurs, ct);
            // v121 — compteur cumulé ouvert : son départ couvre les congés repris de l'an dernier.
            if (ajoutes.Count > 0 && plan.Ajouts.Min(p => p.Du.Year) < aujourdhui.Year)
            {
                try
                {
                    if (await CompteurCongesParametres.LireDebutAsync(db, ct) is not null)
                        await CompteurCongesParametres.FixerDebutAsync(db, plan.Ajouts.Min(p => p.Du.Year), ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogDebug(ex, "Synchro HTEL : départ du compteur non ajusté.");
                }
            }
        }
        else
        {
            ajoutes = plan.Ajouts.Select(p => new CongeHtelAVenir(p.Nom, p.Du, p.Au, p.Jours)).ToList();
            await NommerRetraitsAsync(plan.Retraits, nomsRetraits, ct);
        }

        var retires = plan.Retraits
            .Select(l => nomsRetraits.TryGetValue(l.DemandeId, out var c) ? c : new CongeHtelAVenir($"HTEL {l.HtelId}", l.Du, l.Au, 0))
            .ToList();
        if (appliquer && (ajoutes.Count > 0 || retires.Count > 0 || reattribues.Count > 0))
            logger.LogInformation("Synchro HTEL ({Mode}) : {A} congé(s) à venir ajouté(s), {R} retiré(s).",
                automatique ? "auto" : acteurNom, ajoutes.Count, retires.Count);

        return new SynchroHtelAVenirRapport(
            DateTime.UtcNow, appliquer, automatique, fiches.Count, aVenir.Count, plan.DejaPresents,
            ajoutes.OrderBy(c => c.Du).ThenBy(c => c.Nom).ToList(),
            retires.OrderBy(c => c.Du).ThenBy(c => c.Nom).ToList(),
            plan.DejaDansMyKyntus.Select(p => new CongeHtelAVenir(p.Nom, p.Du, p.Au, p.Jours)).OrderBy(c => c.Du).ThenBy(c => c.Nom).ToList(),
            nonRattachees.Where(n => fichesAVenir.Contains(n.HtelId)).OrderBy(n => n.Nom).ToList(),
            erreurs,
            debutFenetre,
            reconfirmes,
            reattribues);
    }

    /// <summary>
    /// v121 — Réconciliation : les congés HTEL déjà synchronisés, toujours validés et pas encore terminés, sont
    /// renvoyés au Planning (sans effet s'ils y sont déjà). Rattrape un message perdu, un agent créé dans le
    /// Planning après la synchronisation, ou un planning généré entre-temps. Personne n'est notifié.
    /// </summary>
    private async Task<int> ReconfirmerAsync(PlanSynchroHtel.Resultat plan, DateTime aujourdhui, CancellationToken ct)
    {
        var exclus = plan.Retraits.Select(l => l.DemandeId).ToHashSet();
        var ids = (await db.Database.SqlQuery<Guid>($"""
                SELECT "DemandeId" AS "Value" FROM conges_htel_importes WHERE "Synchro" AND "Au" >= {DateOnly.FromDateTime(aujourdhui)}
                """).ToListAsync(ct))
            .Where(id => !exclus.Contains(id))
            .Distinct()
            .ToList();
        if (ids.Count == 0) return 0;
        var demandes = await db.DemandeConges.AsNoTracking()
            .Where(d => ids.Contains(d.Id) && d.Statut == StatutDemande.Validee)
            .Select(d => new { d.Id, d.EmployeId, d.DateDebut, d.DateFin, d.NombreJours })
            .ToListAsync(ct);
        var n = 0;
        foreach (var d in demandes)
        {
            try
            {
                await publisher.PublishCongeHtelAVenirAsync(d.EmployeId, d.Id, d.DateDebut, d.DateFin, d.NombreJours, ct);
                n++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Synchro HTEL : congé {DemandeId} non renvoyé au planning.", d.Id);
            }
        }
        return n;
    }

    private async Task<List<CongeHtelAVenir>> AjouterAVenirAsync(
        List<PlanSynchroHtel.Periode> ajouts, Guid acteurId, string acteurNom, List<string> erreurs, CancellationToken ct)
    {
        var concernes = ajouts.Select(x => x.EmployeId).Distinct().ToList();
        var snapshots = await db.EmployeSnapshots.Where(s => concernes.Contains(s.EmployeId)).ToDictionaryAsync(s => s.EmployeId, ct);
        foreach (var id in concernes.Where(id => !snapshots.ContainsKey(id)))
        {
            try
            {
                var s = await snapshotEnsure.EnsureAsync(new EmployeSnapshotEnsureRequest(id, null, null, null, false), ct);
                if (s is not null) snapshots[id] = s;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Synchro HTEL : fiche Congés non créée pour {Id}", id);
            }
        }
        var annees = ajouts.Select(x => x.Du.Year).Distinct().ToList();
        var soldes = await db.SoldeConges.Where(s => concernes.Contains(s.EmployeId) && annees.Contains(s.Annee)).ToListAsync(ct);

        var liens = new List<(Guid DemandeId, PlanSynchroHtel.Periode P)>();
        foreach (var x in ajouts)
        {
            if (!snapshots.TryGetValue(x.EmployeId, out var snap))
            {
                erreurs.Add($"{x.Nom} : fiche Congés introuvable, congé du {x.Du:dd/MM/yyyy} au {x.Au:dd/MM/yyyy} repris à la prochaine synchronisation "
                            + "(ou par « Synchroniser maintenant »).");
                continue;
            }
            var solde = soldes.FirstOrDefault(s => s.EmployeId == x.EmployeId && s.Annee == x.Du.Year);
            if (solde is null)
            {
                solde = SoldeConge.Initialiser(x.EmployeId,
                    PolitiqueConge.CalculerSoldeAnnuel(snap.GetAncienneteAnnees(), snap.EstMineur), x.Du.Year);
                db.SoldeConges.Add(solde);
                soldes.Add(solde);
            }
            var demande = DemandeConge.ImporterHistoriqueHtel(x.EmployeId, snap.ManagerId, x.Du, x.Au, x.Jours, MotifAVenir, acteurId, acteurNom,
                "Congé accordé dans HTEL (calendrier de présence), repris automatiquement");
            db.DemandeConges.Add(demande);
            solde.DeduireJoursDejaPris(x.Jours);
            liens.Add((demande.Id, x));
        }
        if (liens.Count == 0)
            return [];

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            var maintenant = DateTime.UtcNow;
            foreach (var (demandeId, x) in liens)
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO conges_htel_importes ("Id", "HtelId", "HtelNom", "Du", "Au", "Jours", "Statut", "EmployeId", "DemandeId", "ImporteLe", "ImportePar", "Synchro")
                    VALUES ({Guid.NewGuid()}, {x.HtelId}, {Tronquer(x.HtelNom, 200)}, {DateOnly.FromDateTime(x.Du)}, {DateOnly.FromDateTime(x.Au)},
                            {x.Jours}, {Tronquer(x.Statut, 30)}, {x.EmployeId}, {demandeId}, {maintenant}, {Tronquer(acteurNom, 200)}, true)
                    """, ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Rien n'est enregistré (une reprise concurrente a pu poser une même période) : prochaine synchro.
            logger.LogWarning(ex, "Synchro HTEL : congés à venir non enregistrés.");
            db.ChangeTracker.Clear();
            erreurs.Add("Congés à venir non enregistrés (base occupée ou reprise simultanée) : rien n'a été modifié, ils seront repris à la prochaine synchronisation.");
            return [];
        }

        foreach (var (demandeId, x) in liens)
        {
            try
            {
                await publisher.PublishCongeHtelAVenirAsync(x.EmployeId, demandeId, x.Du, x.Au, x.Jours, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                erreurs.Add($"{x.Nom} : absence non transmise au planning ({x.Du:dd/MM/yyyy} → {x.Au:dd/MM/yyyy}).");
                logger.LogWarning(ex, "Synchro HTEL : absence non transmise pour la demande {DemandeId}.", demandeId);
            }
        }
        return liens.Select(l => new CongeHtelAVenir(l.P.Nom, l.P.Du, l.P.Au, l.P.Jours)).ToList();
    }

    private async Task NommerRetraitsAsync(List<PlanSynchroHtel.Lien> retraits, Dictionary<Guid, CongeHtelAVenir> noms, CancellationToken ct)
    {
        if (retraits.Count == 0) return;
        var ids = retraits.Select(l => l.DemandeId).ToList();
        var demandes = await db.DemandeConges.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.EmployeId, d.DateDebut, d.DateFin, d.NombreJours }).ToListAsync(ct);
        var emp = demandes.Select(d => d.EmployeId).Distinct().ToList();
        var snaps = await db.EmployeSnapshots.AsNoTracking().Where(s => emp.Contains(s.EmployeId)).ToDictionaryAsync(s => s.EmployeId, ct);
        foreach (var d in demandes)
            noms[d.Id] = new(snaps.TryGetValue(d.EmployeId, out var s) && s.NomComplet is { Length: > 0 } n ? n : "Agent",
                d.DateDebut.Date, d.DateFin.Date, d.NombreJours);
    }

    private async Task RetirerAVenirAsync(
        List<PlanSynchroHtel.Lien> retraits, Dictionary<Guid, CongeHtelAVenir> noms, List<string> erreurs, CancellationToken ct)
    {
        await NommerRetraitsAsync(retraits, noms, ct);
        var ids = retraits.Select(l => l.DemandeId).ToList();
        var demandes = await db.DemandeConges.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var employes = demandes.Select(d => d.EmployeId).Distinct().ToList();
        var soldes = await db.SoldeConges.Where(s => employes.Contains(s.EmployeId)).ToListAsync(ct);
        foreach (var d in demandes.Where(d => d.Statut == StatutDemande.Validee && d.TypeConge == TypeConge.Annuel && d.NombreJours > 0))
            soldes.FirstOrDefault(s => s.EmployeId == d.EmployeId && s.Annee == d.DateDebut.Year)?.RestituerSolde(d.NombreJours);

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            var tableau = ids.ToArray();
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM demande_conge_decisions WHERE "DemandeId" = ANY({tableau})""", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM demandes_conge WHERE "Id" = ANY({tableau})""", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM conges_htel_importes WHERE "DemandeId" = ANY({tableau}) AND "Synchro" """, ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Synchro HTEL : congés retirés de HTEL non retirés de MyKyntus.");
            db.ChangeTracker.Clear();
            noms.Clear();
            retraits.Clear();
            erreurs.Add("Congés retirés de HTEL non retirés de MyKyntus (base occupée) : rien n'a été modifié, nouvel essai à la prochaine synchronisation.");
            return;
        }

        foreach (var d in demandes)
        {
            try
            {
                await publisher.PublishCongeHtelAVenirRetireAsync(d.EmployeId, d.Id, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                erreurs.Add($"Absence du {d.DateDebut:dd/MM/yyyy} au {d.DateFin:dd/MM/yyyy} non retirée du planning.");
                logger.LogWarning(ex, "Synchro HTEL : absence non retirée pour la demande {DemandeId}.", d.Id);
            }
        }
    }

    /// <summary>Fiches de deux années réunies : périodes dédoublonnées par dates (jours de toute la période gardés).</summary>
    private static List<FicheHtel> Fusionner(List<FicheHtel> a, List<FicheHtel> b) =>
        a.Concat(b).GroupBy(f => f.Id).Select(g =>
        {
            var premiere = g.First();
            if (g.Count() == 1) return premiere;
            var periodes = g.SelectMany(f => f.Periodes)
                .GroupBy(p => (p.Du, p.Au))
                .Select(pg => pg.OrderByDescending(p => p.JoursTotal ?? p.Jours ?? 0).First())
                .ToList();
            return new FicheHtel { Id = premiere.Id, Nom = premiere.Nom, CodePersonnel = premiere.CodePersonnel, Conges = new CongesHtel { Periodes = periodes } };
        }).ToList();

    /// <summary>Annuaire lu sans utilisateur connecté (tâche de fond) : clé interne des services.</summary>
    private async Task<List<AgentDirectory>> LireAgentsInterneAsync(CancellationToken ct)
    {
        var http = httpFactory.CreateClient(ClientDirectoryInterne);
        var liste = await http.GetFromJsonAsync<List<AgentDirectory>>("api/directory/htel/correspondance-conges/interne", Json, ct);
        return liste ?? throw new InvalidOperationException("Annuaire : correspondance HTEL indisponible.");
    }
}
