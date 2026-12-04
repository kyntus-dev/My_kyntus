using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Conge.Application.Abstractions;
using Conge.Application.Contracts;
using Conge.Domain.Entities;
using Conge.Domain.Enums;
using Conge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Services;

/// <summary>Table de liaison « période HTEL → congé MyKyntus » (créée au démarrage, aucune table existante modifiée).</summary>
public static class ImportCongesHtelSql
{
    public const string CreerTable = """
        CREATE TABLE IF NOT EXISTS conges_htel_importes (
            "Id" uuid NOT NULL PRIMARY KEY,
            "HtelId" integer NOT NULL,
            "HtelNom" character varying(200),
            "Du" date NOT NULL,
            "Au" date NOT NULL,
            "Jours" double precision NOT NULL,
            "Statut" character varying(30),
            "EmployeId" uuid NOT NULL,
            "DemandeId" uuid NOT NULL,
            "ImporteLe" timestamp with time zone NOT NULL,
            "ImportePar" character varying(200)
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "UX_conges_htel_importes_periode" ON conges_htel_importes ("HtelId", "Du", "Au");
        CREATE INDEX IF NOT EXISTS "IX_conges_htel_importes_DemandeId" ON conges_htel_importes ("DemandeId");
        ALTER TABLE conges_htel_importes ADD COLUMN IF NOT EXISTS "Synchro" boolean NOT NULL DEFAULT false;
        """;
}

public sealed record ImportHtelPersonne(int HtelId, string Nom, string? Code, int Periodes, string Raison);
public sealed record ImportHtelSoldeNegatif(Guid EmployeId, string Nom, int Annee, double SoldeRestant);
public sealed record ImportHtelRecouvrement(string Nom, DateTime Du, DateTime Au);

public sealed record ImportHtelRapport(
    int Annee,
    DateTime Avant,
    bool Applique,
    int FichesHtel,
    int PeriodesHtel,
    int PeriodesApresDate,
    int FichesRattacheesParLiaison,
    int FichesRattacheesParNom,
    int Importees,
    double JoursImportes,
    int AgentsConcernes,
    int DejaImportees,
    int DejaDansMyKyntus,
    IReadOnlyList<ImportHtelPersonne> NonRattachees,
    IReadOnlyList<ImportHtelSoldeNegatif> SoldesNegatifs,
    IReadOnlyList<ImportHtelRecouvrement> Recouvrements,
    IReadOnlyList<string> Erreurs);

public sealed record AnnulationImportHtelRapport(int CongesRetires, double JoursRendus, int DejaAnnules);

/// <summary>
/// v96 — Envoi des congés repris de HTEL vers le tableau de paie (absences Planning).
/// <paramref name="Envoyes"/> absences posées, <paramref name="SansAgent"/> congés dont l'agent n'a plus
/// de fiche, <paramref name="Echecs"/> envois refusés (file de messages indisponible).
/// </summary>
public sealed record PaieHtelRapport(int CongesRepris, int Envoyes, int SansAgent, int Echecs);

/// <summary>
/// v95 — Reprise de l'historique des congés depuis HTEL (v2_api_conges.php), pour la période d'avant MyKyntus.
/// <list type="bullet">
/// <item>Chaque période HTEL commencée avant la date choisie devient un congé annuel « Validée » : visible dans
/// Mes congés, l'historique (selon le périmètre de chacun), les congés de l'équipe et les soldes.</item>
/// <item>Les jours sont ceux de HTEL (« jours » = jours dans l'année demandée), déduits du solde de l'année, même
/// s'il devient négatif : ces congés ont réellement été pris (les cas négatifs sont listés pour les RH).</item>
/// <item>MyKyntus fait foi : une période qui recouvre un congé déjà présent (en attente ou validé) est ignorée.</item>
/// <item>Rattachement par la liaison HTEL (identifiant technicien), à défaut par le nom exact ; un nom porté par
/// plusieurs agents n'est jamais deviné.</item>
/// <item>Rien n'est envoyé : ni planning, ni présences, ni notification, ni e-mail.</item>
/// <item>Relancer l'import ne crée jamais de doublon ; l'annulation retire exactement ce qui a été importé.</item>
/// </list>
/// </summary>
public sealed partial class ImportCongesHtelService(
    CongeDbContext db,
    IHttpClientFactory httpFactory,
    IConfiguration configuration,
    IEmployeSnapshotEnsure snapshotEnsure,
    ICongeEventPublisher publisher,
    ILogger<ImportCongesHtelService> logger)
{
    public const string Motif = "Historique HTEL (calendrier de présence)";

    /// <summary>
    /// v96 — Nature portée au tableau de paie pour un congé repris de HTEL : congé payé (code « CP »).
    /// L'API HTEL des congés ne distingue aucune nature — ses périodes n'ont que des dates, un nombre de
    /// jours et un état (pris / à venir / en cours). Les arrêts maladie et les absences viendront d'une
    /// autre source : il suffira alors de publier « Maladie » ou le type voulu, que Planning sait déjà
    /// traduire en code paie (AM, AT, ABS…).
    /// </summary>
    public const string TypeCongePaie = "Annuel";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString };

    // Lignes lues en SQL (types hors modèle EF) : propriétés à setter, noms = colonnes.
    private sealed class LienImporte
    {
        public int HtelId { get; set; }
        public DateTime Du { get; set; }
        public DateTime Au { get; set; }
    }

    private sealed class LienDemande
    {
        public Guid DemandeId { get; set; }
        public double Jours { get; set; }
    }
    private sealed record AImporter(Guid EmployeId, string Nom, int HtelId, string HtelNom, DateTime Du, DateTime Au, DateTime Debut, double Jours, string? Statut);

    public async Task<ImportHtelRapport> ExecuterAsync(
        int annee, DateTime avant, bool appliquer, Guid acteurId, string? acteurNom, CancellationToken ct)
    {
        _liens.Clear();
        var fiches = await LireHtelAsync(annee, ct);
        var agents = await LireAgentsAsync(ct);
        var erreurs = new List<string>();

        // ── Rattachement ────────────────────────────────────────────────────────────────────────────
        var (rattachees, nonRattachees, viaLiaison, viaNom) = Rattacher(fiches, agents);

        // ── Périodes à reprendre ────────────────────────────────────────────────────────────────────
        var dejaImportes = (await db.Database.SqlQuery<LienImporte>(
                $"""SELECT "HtelId", "Du"::timestamp AS "Du", "Au"::timestamp AS "Au" FROM conges_htel_importes""").ToListAsync(ct))
            .Select(l => (l.HtelId, l.Du.Date, l.Au.Date)).ToHashSet();
        var demandesImportees = (await db.Database.SqlQuery<Guid>($"""SELECT "DemandeId" AS "Value" FROM conges_htel_importes""").ToListAsync(ct)).ToHashSet();

        var employes = rattachees.Select(r => r.Agent.Id).Distinct().ToList();
        var existantes = await db.DemandeConges.AsNoTracking()
            .Where(d => employes.Contains(d.EmployeId)
                        && (d.Statut == StatutDemande.EnAttente || d.Statut == StatutDemande.EnAttenteRh || d.Statut == StatutDemande.Validee))
            .Select(d => new { d.Id, d.EmployeId, d.DateDebut, d.DateFin })
            .ToListAsync(ct);
        var existantesParAgent = existantes.Where(d => !demandesImportees.Contains(d.Id))
            .GroupBy(d => d.EmployeId).ToDictionary(g => g.Key, g => g.ToList());

        var debutAnnee = new DateTime(annee, 1, 1);
        int periodes = fiches.Sum(f => f.Periodes.Count), apresDate = 0, deja = 0;
        var recouvrements = new List<ImportHtelRecouvrement>();
        var aImporter = new List<AImporter>();
        foreach (var (f, a) in rattachees)
        {
            var nom = $"{a.LastName} {a.FirstName}".Trim();
            foreach (var p in f.Periodes)
            {
                if (!DateTime.TryParseExact(p.Du, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var du)
                    || !DateTime.TryParseExact(p.Au, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var au))
                {
                    erreurs.Add($"{nom} : période illisible ({p.Du} → {p.Au}).");
                    continue;
                }
                if (du >= avant.Date) { apresDate++; continue; }
                if (p.Jours is not > 0) continue;
                if (dejaImportes.Contains((f.Id, du.Date, au.Date))) { deja++; continue; }
                var debut = du < debutAnnee ? debutAnnee : du;
                if (existantesParAgent.TryGetValue(a.Id, out var dem)
                    && dem.Any(d => d.DateDebut.Date <= au.Date && debut.Date <= d.DateFin.Date))
                {
                    recouvrements.Add(new(nom, du, au));
                    continue;
                }
                aImporter.Add(new(a.Id, nom, f.Id, f.Nom ?? "", du, au, debut, p.Jours.Value, p.Statut));
            }
        }

        // ── Soldes de l'année ───────────────────────────────────────────────────────────────────────
        var annees = aImporter.Select(x => x.Debut.Year).Distinct().ToList();
        var concernes = aImporter.Select(x => x.EmployeId).Distinct().ToList();
        var soldes = await db.SoldeConges
            .Where(s => concernes.Contains(s.EmployeId) && annees.Contains(s.Annee))
            .ToListAsync(ct);
        var snapshots = await db.EmployeSnapshots
            .Where(s => concernes.Contains(s.EmployeId))
            .ToDictionaryAsync(s => s.EmployeId, ct);

        if (appliquer && aImporter.Count > 0)
        {
            // Fiche Congés absente (agent jamais passé par Congés) : créée depuis l'annuaire, comme à sa première demande.
            foreach (var id in concernes.Where(id => !snapshots.ContainsKey(id)))
            {
                try
                {
                    var s = await snapshotEnsure.EnsureAsync(new EmployeSnapshotEnsureRequest(id, null, null, null, false), ct);
                    if (s is not null) snapshots[id] = s;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Import HTEL : fiche Congés non créée pour {Id}", id);
                }
            }
            soldes = await db.SoldeConges
                .Where(s => concernes.Contains(s.EmployeId) && annees.Contains(s.Annee))
                .ToListAsync(ct);
        }

        double SoldeDeDepart(Guid employeId) =>
            snapshots.TryGetValue(employeId, out var s)
                ? PolitiqueConge.CalculerSoldeAnnuel(s.GetAncienneteAnnees(), s.EstMineur)
                : PolitiqueConge.CalculerSoldeAnnuel(0, false);

        var importees = new List<AImporter>();
        var parAgentAnnee = new Dictionary<(Guid, int), SoldeConge>();
        var projection = new Dictionary<(Guid, int), double>();
        foreach (var x in aImporter)
        {
            var cle = (x.EmployeId, x.Debut.Year);
            if (appliquer)
            {
                if (!snapshots.TryGetValue(x.EmployeId, out var snap))
                {
                    erreurs.Add($"{x.Nom} : fiche Congés introuvable, période {x.Du:dd/MM/yyyy} → {x.Au:dd/MM/yyyy} non reprise.");
                    continue;
                }
                if (!parAgentAnnee.TryGetValue(cle, out var solde))
                {
                    solde = soldes.FirstOrDefault(s => s.EmployeId == x.EmployeId && s.Annee == x.Debut.Year);
                    if (solde is null)
                    {
                        solde = SoldeConge.Initialiser(x.EmployeId, SoldeDeDepart(x.EmployeId), x.Debut.Year);
                        db.SoldeConges.Add(solde);
                        soldes.Add(solde);
                    }
                    parAgentAnnee[cle] = solde;
                }
                var demande = DemandeConge.ImporterHistoriqueHtel(
                    x.EmployeId, snap.ManagerId, x.Debut, x.Au, x.Jours, Motif, acteurId, acteurNom);
                db.DemandeConges.Add(demande);
                solde.DeduireJoursDejaPris(x.Jours);
                importees.Add(x);
                _liens.Add((demande.Id, x));
            }
            else
            {
                if (!projection.ContainsKey(cle))
                {
                    var s = soldes.FirstOrDefault(o => o.EmployeId == x.EmployeId && o.Annee == x.Debut.Year);
                    projection[cle] = s?.SoldeRestant ?? SoldeDeDepart(x.EmployeId);
                }
                projection[cle] -= x.Jours;
                importees.Add(x);
            }
        }

        if (appliquer && _liens.Count > 0)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            var maintenant = DateTime.UtcNow;
            foreach (var (demandeId, x) in _liens)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO conges_htel_importes ("Id", "HtelId", "HtelNom", "Du", "Au", "Jours", "Statut", "EmployeId", "DemandeId", "ImporteLe", "ImportePar")
                    VALUES ({Guid.NewGuid()}, {x.HtelId}, {Tronquer(x.HtelNom, 200)}, {DateOnly.FromDateTime(x.Du)}, {DateOnly.FromDateTime(x.Au)},
                            {x.Jours}, {Tronquer(x.Statut, 30)}, {x.EmployeId}, {demandeId}, {maintenant}, {Tronquer(acteurNom, 200)})
                    """, ct);
            }
            await tx.CommitAsync(ct);
            logger.LogInformation("Import HTEL {Annee} : {N} congé(s), {J} jour(s), par {Acteur}.",
                annee, _liens.Count, importees.Sum(i => i.Jours), acteurNom);

            // v96 — Le tableau de paie lit les absences Planning : chaque congé repris y est envoyé.
            // Période passée : Planning enregistre l'absence sans régénérer les plannings publiés et
            // sans prévenir l'agent. Un échec d'envoi ne remet pas en cause l'import déjà validé :
            // « Envoyer au tableau de paie » le rejoue sans rien dupliquer.
            foreach (var (demandeId, x) in _liens)
            {
                try
                {
                    await publisher.PublishCongeHistoriqueAsync(
                        x.EmployeId, demandeId, x.Debut, x.Au, x.Jours, TypeCongePaie, acteurId, acteurNom, ct);
                }
                catch (Exception ex)
                {
                    erreurs.Add($"{x.Nom} : absence non transmise au tableau de paie ({x.Du:dd/MM/yyyy} → {x.Au:dd/MM/yyyy}).");
                    logger.LogWarning(ex, "Import HTEL : absence non transmise pour la demande {DemandeId}.", demandeId);
                }
            }
        }

        // v105.1 : une année dont l'API HTEL renvoie des congés ouvre (ou recule) le départ du compteur au
        // 1er janvier une fois appliquée, même si toutes ses périodes étaient déjà reprises : l'historique
        // de cette année est connu. Une année sans aucune période dans HTEL ne compte pas.
        var anneeLue = periodes > 0;
        if (appliquer && anneeLue)
            await CompteurCongesParametres.FixerDebutAsync(db, annee, ct);
        if (anneeLue) _anneesLues.Add(annee);

        _importees.AddRange(importees.Select(i => (i.EmployeId, i.Nom, i.Debut.Year, i.Jours, appliquer)));
        var negatifs = await CompteurActifAsync(anneeLue ? annee : null, ct) is { } debutCompteur
            // v105 : compteur cumulé — restant = acquis depuis le départ − tous les jours pris depuis.
            ? await NegatifsCumulesAsync(importees.Select(i => (i.EmployeId, i.Nom)), debutCompteur, appliquer ? Enumerable.Empty<(Guid, int, double)>() : importees.Select(i => (i.EmployeId, i.Debut.Year, i.Jours)), ct)
            : appliquer
                ? parAgentAnnee.Where(kv => kv.Value.SoldeRestant < 0)
                    .Select(kv => new ImportHtelSoldeNegatif(kv.Key.Item1, importees.First(i => i.EmployeId == kv.Key.Item1).Nom, kv.Key.Item2, Math.Round(kv.Value.SoldeRestant, 2)))
                    .ToList()
                : projection.Where(kv => kv.Value < 0)
                    .Select(kv => new ImportHtelSoldeNegatif(kv.Key.Item1, importees.First(i => i.EmployeId == kv.Key.Item1).Nom, kv.Key.Item2, Math.Round(kv.Value, 2)))
                    .ToList();

        return new ImportHtelRapport(
            annee, avant.Date, appliquer && importees.Count > 0,
            fiches.Count, periodes, apresDate, viaLiaison, viaNom,
            importees.Count, importees.Sum(i => i.Jours), importees.Select(i => i.EmployeId).Distinct().Count(),
            deja, recouvrements.Count,
            nonRattachees.OrderBy(n => n.Nom).ToList(),
            negatifs.OrderBy(n => n.SoldeRestant).ToList(),
            recouvrements.OrderBy(r => r.Nom).ThenBy(r => r.Du).ToList(),
            erreurs);
    }

    private readonly List<(Guid DemandeId, AImporter Periode)> _liens = [];

    /// <summary>v105 — Périodes reprises (ou prévues, en aperçu) par les appels de cette instance.</summary>
    private readonly List<(Guid EmployeId, string Nom, int Annee, double Jours, bool Appliquee)> _importees = [];

    /// <summary>v105.1 — Années effectivement lues dans l'API HTEL par cette instance.</summary>
    private readonly List<int> _anneesLues = [];

    /// <summary>
    /// v105 — Départ du compteur cumulé : celui déjà ouvert, reculé au 1er janvier de
    /// <paramref name="anneeReprise"/> si des congés de cette année sont repris ; null si aucun.
    /// </summary>
    private async Task<DateOnly?> CompteurActifAsync(int? anneeReprise, CancellationToken ct)
    {
        var debut = await CompteurCongesParametres.LireDebutAsync(db, ct);
        if (anneeReprise is { } a)
        {
            var d = new DateOnly(a, 1, 1);
            if (debut is null || d < debut) debut = d;
        }
        return debut;
    }

    /// <summary>
    /// v105 — Agents dont le compteur cumulé serait (aperçu) ou est (import fait) négatif : jours acquis
    /// depuis le départ moins les jours pris enregistrés, moins les jours encore à reprendre en aperçu.
    /// </summary>
    private async Task<List<ImportHtelSoldeNegatif>> NegatifsCumulesAsync(
        IEnumerable<(Guid EmployeId, string Nom)> agents, DateOnly debutCompteur,
        IEnumerable<(Guid EmployeId, int Annee, double Jours)> aReprendre, CancellationToken ct)
    {
        var noms = agents.GroupBy(a => a.EmployeId).ToDictionary(g => g.Key, g => g.First().Nom);
        if (noms.Count == 0) return [];
        var ids = noms.Keys.ToList();
        var snaps = await db.EmployeSnapshots.AsNoTracking()
            .Where(e => ids.Contains(e.EmployeId))
            .Select(e => new { e.EmployeId, e.DateEmbauche, e.EstMineur })
            .ToListAsync(ct);
        var utilises = await db.SoldeConges.AsNoTracking()
            .Where(s => ids.Contains(s.EmployeId))
            .Select(s => new { s.EmployeId, s.Annee, s.SoldeUtilise })
            .ToListAsync(ct);
        var enPlus = aReprendre.ToList();
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        var res = new List<ImportHtelSoldeNegatif>();
        foreach (var e in snaps)
        {
            var anciennete = DateOnly.FromDateTime(e.DateEmbauche);
            var depart = CompteurConges.Depart(anciennete, debutCompteur);
            var pris = utilises.Where(u => u.EmployeId == e.EmployeId && u.Annee >= depart.Year).Sum(u => u.SoldeUtilise)
                       + enPlus.Where(x => x.EmployeId == e.EmployeId && x.Annee >= depart.Year).Sum(x => x.Jours);
            var restant = CompteurConges.Acquis(anciennete, debutCompteur, aujourdhui, e.EstMineur) - pris;
            if (restant < 0)
                res.Add(new ImportHtelSoldeNegatif(e.EmployeId, noms[e.EmployeId], aujourdhui.Year, Math.Round(restant, 2)));
        }
        return res;
    }

    /// <summary>
    /// v105 — Reprise de plusieurs années d'un coup (de la plus ancienne à <paramref name="annee"/>) :
    /// chaque année passée est reprise en entier, l'année demandée jusqu'à <paramref name="avant"/>. Le
    /// compteur cumulé part ensuite du 1er janvier de la plus ancienne année reprise.
    /// </summary>
    public async Task<ImportHtelRapport> ExecuterPlusieursAsync(
        int depuis, int annee, DateTime avant, bool appliquer, Guid acteurId, string? acteurNom, CancellationToken ct)
    {
        _importees.Clear();
        _anneesLues.Clear();
        var rapports = new List<ImportHtelRapport>();
        for (var y = depuis; y <= annee; y++)
            rapports.Add(await ExecuterAsync(y, y < annee ? new DateTime(y + 1, 1, 1) : avant, appliquer, acteurId, acteurNom, ct));

        var premiere = _anneesLues.Count > 0 ? _anneesLues.Min() : (int?)null;
        var negatifs = await CompteurActifAsync(premiere, ct) is { } debut
            ? await NegatifsCumulesAsync(_importees.Select(i => (i.EmployeId, i.Nom)), debut,
                _importees.Where(i => !i.Appliquee).Select(i => (i.EmployeId, i.Annee, i.Jours)), ct)
            : rapports.SelectMany(r => r.SoldesNegatifs).ToList();
        var dernier = rapports[^1];
        return new ImportHtelRapport(
            annee, dernier.Avant, rapports.Any(r => r.Applique),
            rapports.Max(r => r.FichesHtel), rapports.Sum(r => r.PeriodesHtel), rapports.Sum(r => r.PeriodesApresDate),
            rapports.Max(r => r.FichesRattacheesParLiaison), rapports.Max(r => r.FichesRattacheesParNom),
            rapports.Sum(r => r.Importees), rapports.Sum(r => r.JoursImportes), _importees.Select(i => i.EmployeId).Distinct().Count(),
            rapports.Sum(r => r.DejaImportees), rapports.Sum(r => r.DejaDansMyKyntus),
            rapports.SelectMany(r => r.NonRattachees).GroupBy(n => n.HtelId)
                .Select(g => g.First() with { Periodes = g.Sum(x => x.Periodes) }).OrderBy(n => n.Nom).ToList(),
            negatifs.OrderBy(n => n.SoldeRestant).ToList(),
            rapports.SelectMany(r => r.Recouvrements).OrderBy(r => r.Nom).ThenBy(r => r.Du).ToList(),
            rapports.SelectMany(r => r.Erreurs.Select(e => $"{r.Annee} — {e}")).ToList());
    }

    /// <summary>
    /// Retire exactement les congés repris de HTEL (et rend leurs jours au solde). Un congé importé puis annulé
    /// dans MyKyntus a déjà rendu ses jours : il est retiré sans nouvelle restitution.
    /// </summary>
    /// <summary>
    /// v96 — Envoie au tableau de paie les congés déjà repris de HTEL (rattrapage de la v95, qui ne
    /// posait aucune absence). Relançable : Planning reconnaît chaque absence à l'identifiant de sa
    /// demande, donc rien n'est dupliqué. Aucun planning publié n'est régénéré, aucun agent prévenu.
    /// </summary>
    public async Task<PaieHtelRapport> EnvoyerAuTableauDePaieAsync(Guid acteurId, string? acteurNom, CancellationToken ct)
    {
        // v119 : les congés HTEL à venir (synchronisés) ont déjà leur absence : ils ne sont pas renvoyés.
        var liens = await db.Database
            .SqlQuery<Guid>($"""SELECT "DemandeId" AS "Value" FROM conges_htel_importes WHERE NOT "Synchro" """)
            .ToListAsync(ct);
        if (liens.Count == 0)
            return new(0, 0, 0, 0);

        var demandes = await db.DemandeConges.AsNoTracking()
            .Where(d => liens.Contains(d.Id))
            .Select(d => new { d.Id, d.EmployeId, d.DateDebut, d.DateFin, d.NombreJours })
            .ToListAsync(ct);

        int envoyes = 0, echecs = 0;
        foreach (var d in demandes)
        {
            try
            {
                await publisher.PublishCongeHistoriqueAsync(
                    d.EmployeId, d.Id, d.DateDebut, d.DateFin, d.NombreJours, TypeCongePaie, acteurId, acteurNom, ct);
                envoyes++;
            }
            catch (Exception ex)
            {
                echecs++;
                logger.LogWarning(ex, "Envoi au tableau de paie refusé pour la demande {DemandeId}.", d.Id);
            }
        }

        var sansAgent = liens.Count - demandes.Count;
        logger.LogInformation(
            "Tableau de paie : {N} absence(s) envoyée(s) sur {T} congé(s) repris ({S} sans demande, {E} échec(s)), par {Acteur}.",
            envoyes, liens.Count, sansAgent, echecs, acteurNom);
        return new(liens.Count, envoyes, sansAgent, echecs);
    }

    public async Task<AnnulationImportHtelRapport> AnnulerAsync(CancellationToken ct)
    {
        // v119 : seule la reprise de l'historique est annulée ; les congés HTEL à venir suivent HTEL.
        var liens = await db.Database.SqlQuery<LienDemande>($"""SELECT "DemandeId", "Jours" FROM conges_htel_importes WHERE NOT "Synchro" """).ToListAsync(ct);
        if (liens.Count == 0)
            return new(0, 0, 0);
        var ids = liens.Select(l => l.DemandeId).ToList();
        var demandes = await db.DemandeConges.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var employes = demandes.Select(d => d.EmployeId).Distinct().ToList();
        var soldes = await db.SoldeConges.Where(s => employes.Contains(s.EmployeId)).ToListAsync(ct);

        double rendus = 0;
        int dejaAnnules = 0;
        foreach (var d in demandes)
        {
            if (d.Statut == StatutDemande.Validee && d.TypeConge == TypeConge.Annuel && d.NombreJours > 0)
            {
                var solde = soldes.FirstOrDefault(s => s.EmployeId == d.EmployeId && s.Annee == d.DateDebut.Year);
                if (solde is not null)
                {
                    solde.RestituerSolde(d.NombreJours);
                    rendus += d.NombreJours;
                }
            }
            else
            {
                dejaAnnules++;
            }
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM demande_conge_decisions WHERE "DemandeId" = ANY({ids.ToArray()})""", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM demandes_conge WHERE "Id" = ANY({ids.ToArray()})""", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM conges_htel_importes WHERE "DemandeId" = ANY({ids.ToArray()})""", ct);
        // v105 : plus d'historique repris → compteur cumulé refermé (solde annuel d'avant).
        await CompteurCongesParametres.RetirerDebutAsync(db, ct);
        await tx.CommitAsync(ct);

        // v96 — les absences correspondantes sont retirées du tableau de paie, silencieusement.
        foreach (var d in demandes)
        {
            try
            {
                await publisher.PublishCongeHistoriqueRetireAsync(d.EmployeId, d.Id, ct: ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Annulation HTEL : absence non retirée du tableau de paie pour la demande {DemandeId}.", d.Id);
            }
        }

        logger.LogInformation("Import HTEL annulé : {N} congé(s) retiré(s), {J} jour(s) rendu(s).", demandes.Count, rendus);
        return new(demandes.Count, rendus, dejaAnnules);
    }

    // ── Lecture HTEL ────────────────────────────────────────────────────────────────────────────────
    private sealed class RacineHtel
    {
        [JsonPropertyName("salaries")] public List<FicheHtel>? Salaries { get; set; }
    }

    private sealed class FicheHtel
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("nom")] public string? Nom { get; set; }
        [JsonPropertyName("code_personnel")] public string? CodePersonnel { get; set; }
        /// <summary>v121 — e-mail de la fiche HTEL : rattachement quand la liaison HTEL manque.</summary>
        [JsonPropertyName("mail")] public string? Mail { get; set; }
        [JsonPropertyName("conges")] public CongesHtel? Conges { get; set; }
        [JsonIgnore] public List<PeriodeHtel> Periodes => Conges?.Periodes ?? [];
    }

    private sealed class CongesHtel
    {
        [JsonPropertyName("periodes")] public List<PeriodeHtel>? Periodes { get; set; }
    }

    private sealed class PeriodeHtel
    {
        [JsonPropertyName("du")] public string? Du { get; set; }
        [JsonPropertyName("au")] public string? Au { get; set; }
        [JsonPropertyName("jours")] public double? Jours { get; set; }
        /// <summary>v119 — jours de toute la période (« jours » : seulement ceux de l'année demandée).</summary>
        [JsonPropertyName("jours_total")] public double? JoursTotal { get; set; }
        [JsonPropertyName("statut")] public string? Statut { get; set; }
    }

    private async Task<List<FicheHtel>> LireHtelAsync(int annee, CancellationToken ct)
    {
        var url = configuration["Htel:CongesUrl"]?.Trim();
        if (string.IsNullOrEmpty(url)) url = "https://htel-groupe.fr/v2_api_conges.php";
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{url}{(url.Contains('?') ? '&' : '?')}annee={annee}");
        var cle = configuration["Htel:ApiKey"]?.Trim();
        if (!string.IsNullOrEmpty(cle)) req.Headers.TryAddWithoutValidation("X-Api-Key", cle);
        using var resp = await httpFactory.CreateClient("htel-conges").SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"API HTEL : réponse {(int)resp.StatusCode}.");
        var racine = await resp.Content.ReadFromJsonAsync<RacineHtel>(Json, ct);
        return racine?.Salaries?.Where(f => f.Id > 0).ToList()
            ?? throw new InvalidOperationException("API HTEL : liste « salaries » absente.");
    }

    private sealed record AgentDirectory(Guid Id, string FirstName, string LastName, string Email, bool IsActive, int? IdTechnicien);

    private async Task<List<AgentDirectory>> LireAgentsAsync(CancellationToken ct)
    {
        var http = httpFactory.CreateClient("directory-org");
        var liste = await http.GetFromJsonAsync<List<AgentDirectory>>("api/directory/htel/correspondance-conges", Json, ct);
        return liste ?? throw new InvalidOperationException("Annuaire : correspondance HTEL indisponible.");
    }

    /// <summary>
    /// Rattache chaque fiche HTEL à un agent MyKyntus : par la liaison HTEL d'abord, puis (v121) par l'e-mail
    /// quand il ne désigne qu'un agent sans autre liaison, sinon par le nom (nom prénom ou prénom nom, sans
    /// accents) quand il ne désigne qu'un agent.
    /// </summary>
    private static (List<(FicheHtel Fiche, AgentDirectory Agent)> Rattachees, List<ImportHtelPersonne> NonRattachees, int ViaLiaison, int ViaNom)
        Rattacher(List<FicheHtel> fiches, List<AgentDirectory> agents)
    {
        var parLiaison = agents.Where(a => a.IdTechnicien is > 0).GroupBy(a => a.IdTechnicien!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var parNom = new Dictionary<string, List<AgentDirectory>>();
        foreach (var a in agents)
            foreach (var cle in new[] { Normaliser($"{a.LastName} {a.FirstName}"), Normaliser($"{a.FirstName} {a.LastName}") }.Distinct())
            {
                if (cle.Length == 0) continue;
                if (!parNom.TryGetValue(cle, out var l)) parNom[cle] = l = [];
                if (l.All(x => x.Id != a.Id)) l.Add(a);
            }

        // v121 — e-mail : seulement les agents sans liaison HTEL (ou liés à cette même fiche).
        var parEmail = agents
            .Where(a => !string.IsNullOrWhiteSpace(a.Email))
            .GroupBy(a => a.Email.Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.ToList());

        int viaLiaison = 0, viaNom = 0;
        var nonRattachees = new List<ImportHtelPersonne>();
        var rattachees = new List<(FicheHtel Fiche, AgentDirectory Agent)>();
        foreach (var f in fiches)
        {
            if (parLiaison.TryGetValue(f.Id, out var l) && l.Count == 1) { rattachees.Add((f, l[0])); viaLiaison++; continue; }
            if (parLiaison.TryGetValue(f.Id, out l) && l.Count > 1)
            {
                nonRattachees.Add(new(f.Id, f.Nom ?? "", f.CodePersonnel, f.Periodes.Count, "Liaison HTEL portée par plusieurs fiches"));
                continue;
            }
            if (!string.IsNullOrWhiteSpace(f.Mail)
                && parEmail.TryGetValue(f.Mail.Trim().ToLowerInvariant(), out var parMail)
                && parMail.Count == 1
                && parMail[0].IdTechnicien is null or <= 0)
            {
                rattachees.Add((f, parMail[0]));
                viaNom++;
                continue;
            }
            var candidats = parNom.TryGetValue(Normaliser(f.Nom), out var n) ? n : [];
            if (candidats.Count == 1) { rattachees.Add((f, candidats[0])); viaNom++; }
            else if (f.Periodes.Count > 0)
                nonRattachees.Add(new(f.Id, f.Nom ?? "", f.CodePersonnel, f.Periodes.Count,
                    candidats.Count > 1 ? "Nom porté par plusieurs agents" : "Aucun agent MyKyntus trouvé"));
        }
        return (rattachees, nonRattachees, viaLiaison, viaNom);
    }

    public static string Normaliser(string? s)
    {
        var d = (s ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string? Tronquer(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
