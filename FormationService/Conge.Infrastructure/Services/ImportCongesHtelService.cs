using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Conge.Application.Abstractions;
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
public sealed class ImportCongesHtelService(
    CongeDbContext db,
    IHttpClientFactory httpFactory,
    IConfiguration configuration,
    IEmployeSnapshotEnsure snapshotEnsure,
    ILogger<ImportCongesHtelService> logger)
{
    public const string Motif = "Historique HTEL (calendrier de présence)";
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
        var parLiaison = agents.Where(a => a.IdTechnicien is > 0).GroupBy(a => a.IdTechnicien!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var parNom = new Dictionary<string, List<AgentDirectory>>();
        foreach (var a in agents)
            foreach (var cle in new[] { Normaliser($"{a.LastName} {a.FirstName}"), Normaliser($"{a.FirstName} {a.LastName}") }.Distinct())
            {
                if (cle.Length == 0) continue;
                if (!parNom.TryGetValue(cle, out var l)) parNom[cle] = l = [];
                if (l.All(x => x.Id != a.Id)) l.Add(a);
            }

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
            var candidats = parNom.TryGetValue(Normaliser(f.Nom), out var n) ? n : [];
            if (candidats.Count == 1) { rattachees.Add((f, candidats[0])); viaNom++; }
            else if (f.Periodes.Count > 0)
                nonRattachees.Add(new(f.Id, f.Nom ?? "", f.CodePersonnel, f.Periodes.Count,
                    candidats.Count > 1 ? "Nom porté par plusieurs agents" : "Aucun agent MyKyntus trouvé"));
        }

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
        }

        var negatifs = appliquer
            ? parAgentAnnee.Where(kv => kv.Value.SoldeRestant < 0)
                .Select(kv => new ImportHtelSoldeNegatif(kv.Key.Item1, importees.First(i => i.EmployeId == kv.Key.Item1).Nom, kv.Key.Item2, Math.Round(kv.Value.SoldeRestant, 2)))
            : projection.Where(kv => kv.Value < 0)
                .Select(kv => new ImportHtelSoldeNegatif(kv.Key.Item1, importees.First(i => i.EmployeId == kv.Key.Item1).Nom, kv.Key.Item2, Math.Round(kv.Value, 2)));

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

    /// <summary>
    /// Retire exactement les congés repris de HTEL (et rend leurs jours au solde). Un congé importé puis annulé
    /// dans MyKyntus a déjà rendu ses jours : il est retiré sans nouvelle restitution.
    /// </summary>
    public async Task<AnnulationImportHtelRapport> AnnulerAsync(CancellationToken ct)
    {
        var liens = await db.Database.SqlQuery<LienDemande>($"""SELECT "DemandeId", "Jours" FROM conges_htel_importes""").ToListAsync(ct);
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
        await tx.CommitAsync(ct);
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
