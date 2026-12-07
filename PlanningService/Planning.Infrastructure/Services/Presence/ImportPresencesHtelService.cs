using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Planning.Application.Presence;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services.Presence;

/// <summary>
/// v125 — Reprise de l'historique du calendrier de présence HTEL (v2_api_commentaires.php) dans les tableaux
/// MyKyntus : tableau des présences (motif, absence partielle, retard / pause autorisés, commentaire),
/// manquements et éléments variables de paie. Règles : <see cref="HistoriqueHtel"/>.
/// <list type="bullet">
/// <item>Journées passées seulement (jusqu'à hier) ; agent relié par sa liaison HTEL (un seul compte), jamais par le nom.</item>
/// <item>Une saisie MyKyntus n'est jamais modifiée ; une période de paie validée n'est jamais touchée.</item>
/// <item>Relançable : les lignes reprises suivent HTEL (mises à jour, retirées si HTEL ne les porte plus) ;
/// « Annuler » retire tout ce que la reprise a écrit pour l'année.</item>
/// <item>Aucun événement : ni planning, ni notification (historique seulement).</item>
/// </list>
/// </summary>
public sealed class ImportPresencesHtelService(
    AppDbContext db,
    IHttpClientFactory httpFactory,
    IConfiguration configuration,
    ILogger<ImportPresencesHtelService> logger)
{
    public const string ClientHttp = "htel-presences";
    private const int MaxExemples = 25;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public async Task<ImportPresencesHtelRapport> ExecuterAsync(int annee, bool appliquer, CancellationToken ct = default)
    {
        var hier = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        var du = new DateOnly(annee, 1, 1);
        var au = new DateOnly(annee, 12, 31) < hier ? new DateOnly(annee, 12, 31) : hier;
        var erreurs = new List<string>();

        var fiches = await LireHtelAsync(annee, ct);

        // ── Agents : liaison HTEL (Users.IdTechnicien) portée par un seul compte ──────────────────────
        var liaisons = await db.Users.AsNoTracking()
            .Where(u => u.IdTechnicien != null && u.IdTechnicien > 0)
            .Select(u => new { u.Id, u.IdTechnicien, u.LastName, u.FirstName })
            .ToListAsync(ct);
        var parHtel = liaisons.GroupBy(u => u.IdTechnicien!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var nonRattaches = new List<AgentHtelNonRattache>();
        var agents = new List<(FicheHtel Fiche, int UserId, string Nom)>();
        foreach (var f in fiches)
        {
            var nb = f.Journees?.Count ?? 0;
            if (!parHtel.TryGetValue(f.Id, out var comptes))
                nonRattaches.Add(new(f.Id, f.Nom ?? $"HTEL {f.Id}", nb, "aucun compte MyKyntus relié (Utilisateurs › Liaisons HTEL)"));
            else if (comptes.Count > 1)
                nonRattaches.Add(new(f.Id, f.Nom ?? $"HTEL {f.Id}", nb, $"liaison HTEL portée par {comptes.Count} comptes"));
            else
                agents.Add((f, comptes[0].Id, $"{comptes[0].LastName} {comptes[0].FirstName}".Trim()));
        }

        var ids = agents.Select(a => a.UserId).ToList();
        var profils = await db.UserHrProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, ct);
        var presences = await db.PresenceJours
            .Where(p => ids.Contains(p.UserId) && p.Jour >= du && p.Jour <= au)
            .ToDictionaryAsync(p => (p.UserId, p.Jour), ct);
        var manquementsRepris = (await db.Avertissements
                .Where(a => ids.Contains(a.UserId) && a.Date >= du && a.Date <= au && a.CreatedBy == null && a.CreatedByNom != null)
                .ToListAsync(ct))
            .Where(a => HistoriqueHtel.EstReprise(a.CreatedByNom)).ToList();
        var evpRepris = (await db.ElementsVariablesPaie
                .Where(e => ids.Contains(e.UserId) && e.Date >= du && e.Date <= au && e.CreatedBy == null && e.CreatedByNom != null)
                .ToListAsync(ct))
            .Where(e => HistoriqueHtel.EstReprise(e.CreatedByNom)).ToList();
        var verrous = await db.PaiePeriodeValidations.AsNoTracking()
            .Where(v => v.RouvertLe == null && v.PeriodeAu >= du && v.PeriodeDu <= au)
            .Select(v => new { v.PeriodeDu, v.PeriodeAu })
            .ToListAsync(ct);
        bool PaieValidee(DateOnly j) => verrous.Any(v => v.PeriodeDu <= j && j <= v.PeriodeAu);

        int crees = 0, misAJour = 0, retires = 0, dejaMyKyntus = 0, horsContrat = 0, paieValidee = 0, journeesHtel = 0;
        int manqAjoutes = 0, manqRetires = 0, evpAjoutes = 0, evpRetires = 0;
        var inconnus = new Dictionary<string, (string? Libelle, int Nb)>(StringComparer.OrdinalIgnoreCase);
        var exemples = new List<ExemplePresenceHtel>();
        var traites = new HashSet<(int, DateOnly)>();
        var manqVoulus = new HashSet<(int, DateOnly, string, string)>();
        var evpVoulus = new HashSet<(int, DateOnly, string, decimal, string)>();

        void Exemple(string agent, DateOnly jour, string avant, string apres)
        {
            if (exemples.Count < MaxExemples) exemples.Add(new(agent, jour, avant, apres));
        }

        foreach (var (fiche, userId, nom) in agents)
        {
            var contrat = ContratPeriode.De(profils.GetValueOrDefault(userId));
            foreach (var brut in fiche.Journees ?? new List<JourneeHtelBrute>())
            {
                if (VersJournee(brut) is not { } j || j.Date < du || j.Date > au) continue;
                journeesHtel++;
                var verrou = PaieValidee(j.Date);

                // Manquements : historique sans effet sur la paie, repris même en période validée.
                foreach (var m in HistoriqueHtel.VersManquements(j))
                {
                    manqVoulus.Add((userId, j.Date, m.Type, m.Commentaire));
                    if (!manquementsRepris.Any(a => a.UserId == userId && a.Date == j.Date && a.Type == m.Type && a.Commentaire == m.Commentaire))
                    {
                        manqAjoutes++;
                        if (appliquer)
                            db.Avertissements.Add(new Avertissement
                            {
                                UserId = userId, Date = j.Date, Type = m.Type, Commentaire = m.Commentaire,
                                CreatedBy = null, CreatedByNom = HistoriqueHtel.NomAuteur(j.SaisiPar, j.SaisiLe),
                            });
                        Exemple(nom, j.Date, "aucun manquement", $"manquement « {m.Type} » : {m.Commentaire}");
                    }
                }

                if (verrou)
                {
                    paieValidee++;
                    // les éléments déjà repris de ce jour restent tels quels (période de paie validée)
                    foreach (var e in evpRepris.Where(e => e.UserId == userId && e.Date == j.Date))
                        evpVoulus.Add((e.UserId, e.Date, e.Type, e.Montant, e.Commentaire));
                    traites.Add((userId, j.Date));
                    continue;
                }

                if (HistoriqueHtel.VersEvp(j) is { } evp)
                {
                    evpVoulus.Add((userId, j.Date, evp.Type, evp.Montant, evp.Commentaire));
                    if (!evpRepris.Any(e => e.UserId == userId && e.Date == j.Date && e.Type == evp.Type && e.Montant == evp.Montant && e.Commentaire == evp.Commentaire))
                    {
                        evpAjoutes++;
                        if (appliquer)
                            db.ElementsVariablesPaie.Add(new ElementVariablePaie
                            {
                                UserId = userId, Date = j.Date, Type = evp.Type, Montant = evp.Montant, Commentaire = evp.Commentaire,
                                CreatedBy = null, CreatedByNom = HistoriqueHtel.NomAuteur(j.SaisiPar, j.SaisiLe),
                            });
                        Exemple(nom, j.Date, "aucun élément de paie", $"élément « {evp.Type} » {evp.Montant.ToString("0.##", CultureInfo.InvariantCulture)} : {evp.Commentaire}");
                    }
                }

                var sousContrat = contrat.Couvre(j.Date);
                var cible = HistoriqueHtel.VersPresence(j, sousContrat);
                if (!sousContrat && HistoriqueHtel.VersPresence(j) is { } complete
                    && (complete.Code is not null || complete.RetardAutorise || complete.RetardPauseAutorise || complete.AbsencePartielle))
                    horsContrat++;
                if (cible?.CodeInconnu is { } ci)
                {
                    var prec = inconnus.GetValueOrDefault(ci);
                    inconnus[ci] = (prec.Libelle ?? j.AbsenceLibelle, prec.Nb + 1);
                }

                presences.TryGetValue((userId, j.Date), out var existante);
                traites.Add((userId, j.Date));
                if (existante is not null && !(existante.UpdatedBy is null && HistoriqueHtel.EstReprise(existante.UpdatedByNom)))
                {
                    if (cible is not null) dejaMyKyntus++;
                    continue; // saisie MyKyntus : elle fait foi
                }
                if (cible is null)
                {
                    if (existante is not null)
                    {
                        retires++;
                        if (appliquer) db.PresenceJours.Remove(existante);
                    }
                    continue;
                }
                if (existante is null)
                {
                    crees++;
                    if (appliquer)
                        db.PresenceJours.Add(Remplir(new PresenceJour { UserId = userId, Jour = j.Date }, cible));
                    Exemple(nom, j.Date, "aucune saisie (journée calculée)", Resume(cible));
                }
                else if (Differe(existante, cible))
                {
                    misAJour++;
                    var avant = HistoriqueHtel.Resume(existante.Code, existante.RetardAutorise, existante.RetardPauseAutorise, existante.AbsencePartielle, existante.Commentaire);
                    if (appliquer) Remplir(existante, cible);
                    Exemple(nom, j.Date, avant + " (reprise HTEL précédente)", Resume(cible));
                }
            }
        }

        // ── Lignes reprises que HTEL ne porte plus (agents lus dans la réponse, hors paie validée) ───────
        foreach (var p in presences.Values.Where(p => p.UpdatedBy is null && HistoriqueHtel.EstReprise(p.UpdatedByNom)
                                                      && ids.Contains(p.UserId) && !traites.Contains((p.UserId, p.Jour)) && !PaieValidee(p.Jour)))
        {
            retires++;
            if (appliquer) db.PresenceJours.Remove(p);
        }
        foreach (var a in manquementsRepris.Where(a => !manqVoulus.Contains((a.UserId, a.Date, a.Type, a.Commentaire))))
        {
            manqRetires++;
            if (appliquer) db.Avertissements.Remove(a);
        }
        foreach (var e in evpRepris.Where(e => !PaieValidee(e.Date) && !evpVoulus.Contains((e.UserId, e.Date, e.Type, e.Montant, e.Commentaire))))
        {
            evpRetires++;
            if (appliquer) db.ElementsVariablesPaie.Remove(e);
        }

        if (appliquer)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            logger.LogInformation(
                "Reprise présences HTEL {Annee} : {C} journée(s) créée(s), {M} mise(s) à jour, {R} retirée(s), {MA} manquement(s), {EA} élément(s) de paie.",
                annee, crees, misAJour, retires, manqAjoutes, evpAjoutes);
        }

        return new ImportPresencesHtelRapport(
            annee, appliquer, DateTime.UtcNow, fiches.Count, agents.Count, journeesHtel,
            crees, misAJour, retires, dejaMyKyntus, horsContrat, paieValidee,
            manqAjoutes, manqRetires, evpAjoutes, evpRetires,
            nonRattaches.OrderByDescending(n => n.Journees).ToList(),
            inconnus.Select(kv => new CodeHtelInconnu(kv.Key, kv.Value.Libelle, kv.Value.Nb)).OrderByDescending(c => c.Journees).ToList(),
            exemples, erreurs);
    }

    /// <summary>Retire tout ce que la reprise a écrit pour l'année (sauf en période de paie validée).</summary>
    public async Task<AnnulationPresencesHtelRapport> AnnulerAsync(int annee, CancellationToken ct = default)
    {
        var du = new DateOnly(annee, 1, 1);
        var au = new DateOnly(annee, 12, 31);
        var verrous = await db.PaiePeriodeValidations.AsNoTracking()
            .Where(v => v.RouvertLe == null && v.PeriodeAu >= du && v.PeriodeDu <= au)
            .Select(v => new { v.PeriodeDu, v.PeriodeAu }).ToListAsync(ct);
        bool PaieValidee(DateOnly j) => verrous.Any(v => v.PeriodeDu <= j && j <= v.PeriodeAu);

        var jours = (await db.PresenceJours.Where(p => p.Jour >= du && p.Jour <= au && p.UpdatedBy == null && p.UpdatedByNom != null).ToListAsync(ct))
            .Where(p => HistoriqueHtel.EstReprise(p.UpdatedByNom)).ToList();
        var manq = (await db.Avertissements.Where(a => a.Date >= du && a.Date <= au && a.CreatedBy == null && a.CreatedByNom != null).ToListAsync(ct))
            .Where(a => HistoriqueHtel.EstReprise(a.CreatedByNom)).ToList();
        var evp = (await db.ElementsVariablesPaie.Where(e => e.Date >= du && e.Date <= au && e.CreatedBy == null && e.CreatedByNom != null).ToListAsync(ct))
            .Where(e => HistoriqueHtel.EstReprise(e.CreatedByNom)).ToList();

        var joursLibres = jours.Where(p => !PaieValidee(p.Jour)).ToList();
        var evpLibres = evp.Where(e => !PaieValidee(e.Date)).ToList();
        db.PresenceJours.RemoveRange(joursLibres);
        db.Avertissements.RemoveRange(manq);
        db.ElementsVariablesPaie.RemoveRange(evpLibres);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Reprise présences HTEL {Annee} annulée : {J} journée(s), {M} manquement(s), {E} élément(s) de paie.",
            annee, joursLibres.Count, manq.Count, evpLibres.Count);
        return new AnnulationPresencesHtelRapport(annee, joursLibres.Count, manq.Count, evpLibres.Count,
            jours.Count - joursLibres.Count + evp.Count - evpLibres.Count);
    }

    private static PresenceJour Remplir(PresenceJour p, PresenceHtelCible c)
    {
        p.Code = c.Code;
        p.RetardAutorise = c.RetardAutorise;
        p.RetardPauseAutorise = c.RetardPauseAutorise;
        p.MotifAutorisation = c.MotifAutorisation;
        p.Commentaire = c.Commentaire;
        p.AbsencePartielle = c.AbsencePartielle;
        p.UpdatedBy = null;
        p.UpdatedByNom = c.Auteur;
        p.UpdatedAt = DateTime.UtcNow;
        return p;
    }

    private static bool Differe(PresenceJour p, PresenceHtelCible c) =>
        p.Code != c.Code || p.RetardAutorise != c.RetardAutorise || p.RetardPauseAutorise != c.RetardPauseAutorise
        || p.MotifAutorisation != c.MotifAutorisation || p.Commentaire != c.Commentaire
        || p.AbsencePartielle != c.AbsencePartielle || p.UpdatedByNom != c.Auteur;

    private static string Resume(PresenceHtelCible c) =>
        HistoriqueHtel.Resume(c.Code, c.RetardAutorise, c.RetardPauseAutorise, c.AbsencePartielle, c.Commentaire) + $" — {c.Auteur}";

    // ── Lecture de l'API HTEL ─────────────────────────────────────────────────────────────────────────

    private async Task<List<FicheHtel>> LireHtelAsync(int annee, CancellationToken ct)
    {
        var url = configuration["Htel:CommentairesUrl"]?.Trim();
        if (string.IsNullOrEmpty(url)) url = "https://htel-groupe.fr/v2_api_commentaires.php";
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{url}{(url.Contains('?') ? '&' : '?')}annee={annee}");
        var cle = configuration["Htel:ApiKey"]?.Trim();
        if (!string.IsNullOrEmpty(cle)) req.Headers.TryAddWithoutValidation("X-Api-Key", cle);
        using var resp = await httpFactory.CreateClient(ClientHttp).SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"API HTEL (calendrier de présence) : réponse {(int)resp.StatusCode}.");
        var racine = await resp.Content.ReadFromJsonAsync<RacineHtel>(Json, ct);
        if (racine is null || racine.Ok == false)
            throw new InvalidOperationException("API HTEL (calendrier de présence) : réponse « ok » absente ou fausse.");
        return racine.Agents?.Where(a => a.Id > 0).ToList()
               ?? throw new InvalidOperationException("API HTEL (calendrier de présence) : liste « agents » absente.");
    }

    /// <summary>Journée HTEL brute → <see cref="JourneeHtel"/> (null si la date est illisible).</summary>
    public static JourneeHtel? VersJournee(JourneeHtelBrute b)
    {
        if (!DateOnly.TryParseExact(b.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;
        DateTime? saisiLe = DateTime.TryParseExact(b.SaisiLe, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var le)
            ? le : null;
        return new JourneeHtel(
            date,
            b.Absence?.Code,
            b.Absence?.Libelle,
            b.AbsencePartielle ?? false,
            b.Commentaire,
            b.CommentaireProduction,
            b.CommentaireIndicateur,
            ElementPaie(b.ElementPaie),
            b.Autorisations ?? new List<string>(),
            b.Signalements ?? new List<string>(),
            b.Autres ?? new List<string>(),
            b.SaisiPar,
            saisiLe);
    }

    /// <summary>
    /// « element_paie » : objet (libelle / code / type, montant, commentaire) ou texte ; repris tel quel, rien n'est déduit.
    /// </summary>
    public static ElementPaieHtel? ElementPaie(JsonElement? e)
    {
        if (e is not { } v) return null;
        switch (v.ValueKind)
        {
            case JsonValueKind.String:
                var t = v.GetString();
                return string.IsNullOrWhiteSpace(t) ? null : new ElementPaieHtel(t.Trim(), 0, null);
            case JsonValueKind.Object:
                string? Texte(params string[] noms)
                {
                    foreach (var n in noms)
                        if (v.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString()))
                            return p.GetString()!.Trim();
                    return null;
                }
                decimal montant = 0;
                if (v.TryGetProperty("montant", out var m))
                {
                    if (m.ValueKind == JsonValueKind.Number) montant = m.GetDecimal();
                    else if (m.ValueKind == JsonValueKind.String
                             && decimal.TryParse(m.GetString()?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) montant = d;
                }
                var libelle = Texte("libelle", "type", "code", "nom");
                return libelle is null ? null : new ElementPaieHtel(libelle, montant, Texte("commentaire", "detail", "motif"));
            default:
                return null;
        }
    }

    public sealed class RacineHtel
    {
        [JsonPropertyName("ok")] public bool? Ok { get; set; }
        [JsonPropertyName("agents")] public List<FicheHtel>? Agents { get; set; }
    }

    public sealed class FicheHtel
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("nom")] public string? Nom { get; set; }
        [JsonPropertyName("journees")] public List<JourneeHtelBrute>? Journees { get; set; }
    }

    public sealed class JourneeHtelBrute
    {
        [JsonPropertyName("date")] public string? Date { get; set; }
        [JsonPropertyName("absence")] public AbsenceHtel? Absence { get; set; }
        [JsonPropertyName("absence_partielle")] public bool? AbsencePartielle { get; set; }
        [JsonPropertyName("commentaire")] public string? Commentaire { get; set; }
        [JsonPropertyName("commentaire_production")] public string? CommentaireProduction { get; set; }
        [JsonPropertyName("commentaire_indicateur")] public string? CommentaireIndicateur { get; set; }
        [JsonPropertyName("element_paie")] public JsonElement? ElementPaie { get; set; }
        [JsonPropertyName("autorisations")] public List<string>? Autorisations { get; set; }
        [JsonPropertyName("signalements")] public List<string>? Signalements { get; set; }
        [JsonPropertyName("autres")] public List<string>? Autres { get; set; }
        [JsonPropertyName("saisi_par")] public string? SaisiPar { get; set; }
        [JsonPropertyName("saisi_le")] public string? SaisiLe { get; set; }
    }

    public sealed class AbsenceHtel
    {
        [JsonPropertyName("code")] public string? Code { get; set; }
        [JsonPropertyName("libelle")] public string? Libelle { get; set; }
    }
}
