using System.Globalization;
using Glpi.API.Donnees;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Glpi.API.Controllers;

/// <summary>
/// Dashboard GLPI. Chaque appel vérifie le droit « glpi.dashboard » (Accès par rôle / par compte), côté
/// serveur : sans ce droit, aucune donnée GLPI n'est renvoyée, même en appelant l'API directement.
/// Lecture seule : ce contrôleur n'expose que des GET.
/// </summary>
[ApiController]
[Route("api/glpi")]
[Authorize]
public sealed class GlpiDashboardController(
    MagasinGlpi magasin,
    IPolicyEvaluator policy,
    IOptions<GlpiOptions> options) : ControllerBase
{
    public const string Droit = "glpi.dashboard.View";
    private static Contexte? _contexte;
    private static readonly object VerrouContexte = new();

    private async Task<IActionResult?> RefusAsync(CancellationToken ct)
    {
        var sujet = User.GetSubjectId();
        if (sujet is null || sujet == Guid.Empty) return Unauthorized();
        var decision = await policy.EvaluateAsync(new PolicyRequest(sujet.Value, User.GetAuthRole() ?? "", Droit, "platform"), ct);
        return decision.Allowed ? null : StatusCode(StatusCodes.Status403Forbidden, new { message = "Droit « Dashboard GLPI » requis." });
    }

    private Contexte? ContexteCourant()
    {
        var i = magasin.Courant;
        if (i is null) return null;
        lock (VerrouContexte)
        {
            if (_contexte is null || !ReferenceEquals(_contexte.Source, i)) _contexte = new Contexte(i);
            return _contexte;
        }
    }

    private object Etat(Contexte? c) => new
    {
        configure = !string.IsNullOrWhiteSpace(options.Value.ConnectionString),
        luLe = c?.Source.LuLe,
        actualisationSecondes = options.Value.DelaiActualisation(),
        erreur = magasin.DerniereErreur,
        groupeSupport = options.Value.GroupeSupport,
        urlWeb = string.IsNullOrWhiteSpace(options.Value.UrlWeb) ? null : options.Value.UrlWeb.TrimEnd('/'),
    };

    private IActionResult Indisponible() =>
        StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = magasin.DerniereErreur ?? "Données GLPI pas encore lues.", etat = Etat(null) });

    private FiltresGlpi? LireFiltres(string? debut, string? fin, string? etage, int? type, string? statut, int? categorie, int? technicien)
    {
        var fuseau = FuseauOuUtc(options.Value.Fuseau);
        var aujourdhui = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, fuseau).Date;
        DateTime d = aujourdhui.AddDays(-29), f = aujourdhui;
        if (!string.IsNullOrWhiteSpace(debut) && !DateTime.TryParseExact(debut, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return null;
        if (!string.IsNullOrWhiteSpace(fin) && !DateTime.TryParseExact(fin, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out f)) return null;
        if (f < d || (f - d).TotalDays > 3660) return null;
        if (type is not null and not (Calculs.Incident or Calculs.Demande)) return null;
        if (statut is not null && Calculs.GroupesStatut.All(g => g.Cle != statut)) return null;
        if (etage is not null && Calculs.Etages.All(e => e.Cle != etage)) return null;
        return new FiltresGlpi(d.Date, f.Date.AddDays(1), etage, type, statut, categorie, technicien);
    }

    private static TimeZoneInfo FuseauOuUtc(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
    }

    [HttpGet("tableau")]
    public async Task<IActionResult> Tableau(
        CancellationToken ct,
        [FromQuery] string? debut = null, [FromQuery] string? fin = null, [FromQuery] string? etage = null,
        [FromQuery] int? type = null, [FromQuery] string? statut = null, [FromQuery] int? categorie = null,
        [FromQuery] int? technicien = null)
    {
        if (await RefusAsync(ct) is { } refus) return refus;
        var c = ContexteCourant();
        if (c is null) return Indisponible();
        var f = LireFiltres(debut, fin, etage, type, statut, categorie, technicien);
        if (f is null) return BadRequest(new { message = "Filtres invalides." });

        var tickets = c.Source.Tickets.Where(t => Calculs.PasseFiltres(t, f, c)).ToList();
        var crees = tickets.Where(t => Calculs.DansPeriode(t.Creation, f)).ToList();
        var resolus = tickets.Where(t => Calculs.DansPeriode(t.Resolution, f)).ToList();
        var durees = resolus.Where(t => t.Resolution >= t.Creation)
            .Select(t => (t.Resolution!.Value - t.Creation).TotalDays).ToList();

        var kpis = new
        {
            nonResolus = tickets.Count(t => Calculs.EstNonResolu(t.Statut)),
            enCours = tickets.Count(t => t.Statut is 2 or 3),
            enAttente = tickets.Count(t => t.Statut is 4 or 10),
            resolus = resolus.Count,
            resolusNonClos = tickets.Count(t => t.Statut == 5),
            clos = tickets.Count(t => Calculs.DansPeriode(t.Cloture, f)),
            dureeMoyenneJours = durees.Count > 0 ? Math.Round(durees.Average(), 1) : (double?)null,
            dureeMedianeJours = Calculs.Mediane(durees) is { } med ? Math.Round(med, 1) : (double?)null,
            incidents = crees.Count(t => t.Type == Calculs.Incident),
            demandes = crees.Count(t => t.Type == Calculs.Demande),
            crees = crees.Count,
        };

        var parEtage = Calculs.Etages.Select(e => new { cle = e.Cle, libelle = e.Libelle, tickets = crees.Count(t => c.Etage(t) == e.Cle) });
        var parStatut = Calculs.GroupesStatut.Select(g => new { cle = g.Cle, libelle = g.Libelle, tickets = crees.Count(t => g.Codes.Contains(t.Statut)) });

        var pas = Calculs.Pas(f);
        var evolution = new List<object>();
        for (var b = Calculs.DebutDuPas(f.Debut, pas); b < f.FinExclusive; b = Calculs.PasSuivant(b, pas))
        {
            var fin2 = Calculs.PasSuivant(b, pas);
            var bf = f with { Debut = b < f.Debut ? f.Debut : b, FinExclusive = fin2 > f.FinExclusive ? f.FinExclusive : fin2 };
            evolution.Add(new
            {
                debut = Calculs.CleDuPas(b, pas),
                crees = tickets.Count(t => Calculs.DansPeriode(t.Creation, bf)),
                resolus = tickets.Count(t => Calculs.DansPeriode(t.Resolution, bf)),
                clos = tickets.Count(t => Calculs.DansPeriode(t.Cloture, bf)),
            });
        }

        // Performance Support IT : passages en résolu / clos faits par les membres du groupe, dans la période.
        var parTicket = tickets.ToDictionary(t => t.Id);
        var passages = c.Source.Passages
            .Where(p => p.AuteurId is { } a && c.Source.MembresSupport.ContainsKey(a) && parTicket.ContainsKey(p.TicketId)
                        && p.Date >= f.Debut && p.Date < f.FinExclusive)
            .ToList();
        var supportIt = c.Source.MembresSupport
            .Select(m => new
            {
                id = m.Key,
                nom = m.Value,
                resolus = passages.Where(p => p.AuteurId == m.Key && p.NouveauStatut == 5).Select(p => p.TicketId).Distinct().Count(),
                clos = passages.Where(p => p.AuteurId == m.Key && p.NouveauStatut == 6).Select(p => p.TicketId).Distinct().Count(),
                tous = passages.Where(p => p.AuteurId == m.Key).Select(p => p.TicketId).Distinct().Count(),
            })
            .OrderByDescending(x => x.tous).ThenBy(x => x.nom)
            .ToList();

        var incidents = crees.Where(t => t.Type == Calculs.Incident).ToList();
        var categories = incidents
            .GroupBy(t => c.SansCategorie(t) ? 0 : t.CategorieId)
            .Select(g => new
            {
                id = g.Key,
                libelle = g.Key == 0 ? "Sans catégorie" : c.Source.Categories[g.Key],
                incidents = g.Count(),
                pourcentage = incidents.Count == 0 ? 0 : Math.Round(100.0 * g.Count() / incidents.Count, 1),
            })
            .OrderByDescending(x => x.incidents)
            .ToList();

        return Ok(new
        {
            etat = Etat(c),
            periode = new { debut = f.Debut.ToString("yyyy-MM-dd"), fin = f.FinExclusive.AddDays(-1).ToString("yyyy-MM-dd"), pas },
            kpis,
            parEtage,
            parStatut,
            evolution,
            supportIt,
            categoriesIncidents = new { total = incidents.Count, categories },
            options = new
            {
                etages = Calculs.Etages.Select(e => new { cle = e.Cle, libelle = e.Libelle }),
                statuts = Calculs.GroupesStatut.Select(g => new { cle = g.Cle, libelle = g.Libelle }),
                categories = c.Source.Categories.OrderBy(x => x.Value).Select(x => new { id = x.Key, libelle = x.Value }),
                techniciens = c.Source.MembresSupport.OrderBy(x => x.Value).Select(x => new { id = x.Key, nom = x.Value }),
            },
        });
    }

    /// <summary>
    /// Liste des tickets derrière une carte ou une partie de graphique (500 au plus, les plus récents d'abord).
    /// segment : non-resolus | en-cours | en-attente | resolus | clos | resolus-non-clos | incidents | demandes | crees
    ///           | etage:&lt;clé&gt; | statut:&lt;clé&gt; | categorie:&lt;id&gt; | technicien:&lt;id&gt;:&lt;resolus|clos|tous&gt;
    /// </summary>
    [HttpGet("tickets")]
    public async Task<IActionResult> Tickets(
        CancellationToken ct,
        [FromQuery] string segment = "crees",
        [FromQuery] string? debut = null, [FromQuery] string? fin = null, [FromQuery] string? etage = null,
        [FromQuery] int? type = null, [FromQuery] string? statut = null, [FromQuery] int? categorie = null,
        [FromQuery] int? technicien = null)
    {
        if (await RefusAsync(ct) is { } refus) return refus;
        var c = ContexteCourant();
        if (c is null) return Indisponible();
        var f = LireFiltres(debut, fin, etage, type, statut, categorie, technicien);
        if (f is null) return BadRequest(new { message = "Filtres invalides." });

        var tickets = c.Source.Tickets.Where(t => Calculs.PasseFiltres(t, f, c));
        var parts = (segment ?? "crees").Split(':');
        var id = parts.Length >= 2 && int.TryParse(parts[1], out var n) ? n : (int?)null;
        bool Cree(TicketGlpi t) => Calculs.DansPeriode(t.Creation, f);
        IEnumerable<TicketGlpi>? choisis = parts[0] switch
        {
            "non-resolus" => tickets.Where(t => Calculs.EstNonResolu(t.Statut)),
            "en-cours" => tickets.Where(t => t.Statut is 2 or 3),
            "en-attente" => tickets.Where(t => t.Statut is 4 or 10),
            "resolus" => tickets.Where(t => Calculs.DansPeriode(t.Resolution, f)),
            "resolus-non-clos" => tickets.Where(t => t.Statut == 5),
            "clos" => tickets.Where(t => Calculs.DansPeriode(t.Cloture, f)),
            "incidents" => tickets.Where(t => Cree(t) && t.Type == Calculs.Incident),
            "demandes" => tickets.Where(t => Cree(t) && t.Type == Calculs.Demande),
            "crees" => tickets.Where(Cree),
            "etage" when parts.Length == 2 => tickets.Where(t => Cree(t) && c.Etage(t) == parts[1]),
            "statut" when parts.Length == 2 => tickets.Where(t => Cree(t) && Calculs.GroupeStatut(t.Statut) == parts[1]),
            "categorie" when parts.Length == 2 && id is not null =>
                tickets.Where(t => Cree(t) && t.Type == Calculs.Incident && (id == 0 ? c.SansCategorie(t) : t.CategorieId == id)),
            "technicien" when parts.Length == 3 && id is not null && parts[2] is "resolus" or "clos" or "tous" =>
                TicketsDuTechnicien(c, f, tickets, id.Value, parts[2]),
            _ => null,
        };
        if (choisis is null) return BadRequest(new { message = "Segment inconnu." });

        var liste = choisis.OrderByDescending(t => t.Creation).ToList();
        return Ok(new
        {
            total = liste.Count,
            tickets = liste.Take(500).Select(t => new
            {
                id = t.Id,
                titre = t.Titre,
                creation = t.Creation,
                resolution = t.Resolution,
                cloture = t.Cloture,
                statut = Calculs.LibelleStatut(t.Statut),
                statutCle = Calculs.GroupeStatut(t.Statut),
                type = t.Type == Calculs.Incident ? "Incident" : t.Type == Calculs.Demande ? "Demande" : "Autre",
                categorie = c.Categorie(t),
                etage = Calculs.Etages.FirstOrDefault(e => e.Cle == c.Etage(t)).Libelle ?? "Sans lieu",
                technicien = c.NomTechnicien(t.Id),
            }),
            etat = Etat(c),
        });
    }

    private static IEnumerable<TicketGlpi> TicketsDuTechnicien(Contexte c, FiltresGlpi f, IEnumerable<TicketGlpi> tickets, int tech, string mode)
    {
        var ids = c.Source.Passages
            .Where(p => p.AuteurId == tech && p.Date >= f.Debut && p.Date < f.FinExclusive
                        && (mode == "tous" || (mode == "resolus" ? p.NouveauStatut == 5 : p.NouveauStatut == 6)))
            .Select(p => p.TicketId)
            .ToHashSet();
        return tickets.Where(t => ids.Contains(t.Id));
    }

    /// <summary>
    /// « Actualiser » : relit GLPI tout de suite (au plus une fois toutes les 10 secondes, pour ne jamais
    /// solliciter GLPI à chaque clic) et attend la nouvelle lecture, 20 secondes au plus. Lecture seule.
    /// </summary>
    [HttpGet("actualiser")]
    public async Task<IActionResult> Actualiser(CancellationToken ct)
    {
        if (await RefusAsync(ct) is { } refus) return refus;
        var avant = magasin.Courant?.LuLe;
        if (avant is null || DateTime.UtcNow - avant.Value > TimeSpan.FromSeconds(10))
        {
            magasin.DemanderLecture();
            await magasin.AttendreLectureAsync(avant, TimeSpan.FromSeconds(20), ct);
        }
        return Ok(Etat(ContexteCourant()));
    }

    /// <summary>État de la connexion GLPI (pour le bandeau de l'écran), sous le même droit.</summary>
    [HttpGet("etat")]
    public async Task<IActionResult> EtatGlpi(CancellationToken ct)
    {
        if (await RefusAsync(ct) is { } refus) return refus;
        return Ok(Etat(ContexteCourant()));
    }
}
