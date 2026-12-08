using Conge.Domain.Interfaces;
using Conge.Infrastructure.Services;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Conge.API.Controllers;

/// <summary>
/// v95 — Reprise de l'historique des congés HTEL (période d'avant MyKyntus). Admin et RH uniquement.
/// GET = aperçu sans rien écrire ; POST = import (relançable sans doublon) ; POST annuler = retrait exact.
/// </summary>
[ApiController]
[Route("api/conges/import-htel")]
[Authorize(Roles = "Admin,RH")]
public sealed class ImportHtelController(
    ImportCongesHtelService import,
    IEmployeSnapshotRepository employes,
    ILogger<ImportHtelController> logger) : ControllerBase
{
    /// <summary>v105 — <paramref name="depuis"/> : reprendre aussi les années précédentes, depuis celle-ci.</summary>
    [HttpGet("apercu")]
    public Task<IActionResult> Apercu([FromQuery] int? annee, [FromQuery] DateTime? avant, [FromQuery] int? depuis, CancellationToken ct) =>
        ExecuterAsync(annee, avant, appliquer: false, ct, depuis);

    [HttpPost]
    public Task<IActionResult> Importer([FromQuery] int? annee, [FromQuery] DateTime? avant, [FromQuery] int? depuis, CancellationToken ct) =>
        ExecuterAsync(annee, avant, appliquer: true, ct, depuis);

    /// <summary>
    /// v96 — Envoie au tableau de paie les congés déjà repris de HTEL (rattrapage). Relançable sans
    /// doublon : aucun planning publié n'est régénéré, aucun agent n'est prévenu.
    /// </summary>
    [HttpPost("paie")]
    public async Task<IActionResult> EnvoyerAuTableauDePaie(CancellationToken ct)
    {
        try
        {
            var acteurId = User.GetSubjectId() ?? Guid.Empty;
            var email = User.GetEmail();
            var acteur = await employes.GetByEmployeIdOrEmailAsync(acteurId, email, ct);
            var nom = acteur?.NomComplet is { Length: > 0 } n ? n : email ?? "RH";
            return Ok(await import.EnvoyerAuTableauDePaieAsync(acteur?.EmployeId ?? acteurId, nom, ct));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Envoi des absences au tableau de paie impossible.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "Envoi impossible : aucun congé repris n'a été modifié." });
        }
    }

    /// <summary>v105.1 — Départ au plus tôt du compteur cumulé des congés (null : pas encore ouvert).</summary>
    [HttpGet("compteur")]
    public async Task<IActionResult> Compteur(
        [FromServices] Conge.Infrastructure.Persistence.CongeDbContext db, CancellationToken ct)
    {
        var debut = await CompteurCongesParametres.LireDebutAsync(db, ct);
        return Ok(new { debut = debut?.ToString("yyyy-MM-dd") });
    }

    /// <summary>
    /// v105.1 — Fixe à la main le départ au plus tôt du compteur cumulé (ex. 2025-01-01) : chacun cumule
    /// 1,5 j par mois depuis son ancienneté, au plus tôt depuis cette date. Admin et RH.
    /// </summary>
    [HttpPut("compteur")]
    public async Task<IActionResult> DefinirCompteur(
        [FromQuery] DateOnly debut, [FromServices] Conge.Infrastructure.Persistence.CongeDbContext db, CancellationToken ct)
    {
        if (debut.Year < 2000 || debut > DateOnly.FromDateTime(DateTime.Today))
            return BadRequest(new { message = "Date de départ invalide (entre 2000 et aujourd'hui)." });
        await CompteurCongesParametres.DefinirDebutAsync(db, debut, ct);
        logger.LogInformation("Départ du compteur cumulé des congés fixé au {Debut} par {Acteur}.", debut, User.GetEmail());
        // v107 — renvoie le départ effectif (au plus tard le 1er janvier de l'année précédente).
        var effectif = await CompteurCongesParametres.LireDebutAsync(db, ct) ?? debut;
        return Ok(new { debut = effectif.ToString("yyyy-MM-dd") });
    }

    /// <summary>
    /// v119 — Congés validés dans HTEL, à venir ou en cours, absents de MyKyntus : aperçu (ne modifie rien).
    /// </summary>
    [HttpGet("a-venir/apercu")]
    public Task<IActionResult> AVenirApercu(CancellationToken ct) => SynchroAVenirAsync(false, ct);

    /// <summary>
    /// v119 — Synchronise maintenant : congés HTEL à venir repris (soldes déduits, absence au planning sans
    /// régénération, aucune notification), congés retirés de HTEL retirés. Relançable sans doublon.
    /// </summary>
    [HttpPost("a-venir")]
    public Task<IActionResult> AVenirSynchroniser(CancellationToken ct) => SynchroAVenirAsync(true, ct);

    /// <summary>v119 — Synchronisation automatique activée ou non, et bilan de la dernière.</summary>
    [HttpGet("a-venir/etat")]
    public async Task<IActionResult> AVenirEtat(
        [FromServices] Conge.Infrastructure.Persistence.CongeDbContext db, [FromServices] IConfiguration configuration, CancellationToken ct) =>
        Ok(await SynchroHtelParametres.EtatAsync(db, !string.IsNullOrWhiteSpace(configuration["CongesHtel:CleInterne"]), ct));

    /// <summary>v119 — Active ou coupe la synchronisation automatique (toutes les 4 heures).</summary>
    [HttpPut("a-venir/auto")]
    public async Task<IActionResult> AVenirAuto(
        [FromQuery] bool actif, [FromServices] Conge.Infrastructure.Persistence.CongeDbContext db,
        [FromServices] IConfiguration configuration, CancellationToken ct)
    {
        await SynchroHtelParametres.DefinirAutoAsync(db, actif, ct);
        logger.LogInformation("Synchro automatique des congés HTEL à venir {Etat} par {Acteur}.", actif ? "activée" : "coupée", User.GetEmail());
        return Ok(await SynchroHtelParametres.EtatAsync(db, !string.IsNullOrWhiteSpace(configuration["CongesHtel:CleInterne"]), ct));
    }

    private async Task<IActionResult> SynchroAVenirAsync(bool appliquer, CancellationToken ct)
    {
        var acteurId = User.GetSubjectId() ?? Guid.Empty;
        var email = User.GetEmail();
        var acteur = await employes.GetByEmployeIdOrEmailAsync(acteurId, email, ct);
        var nom = acteur?.NomComplet is { Length: > 0 } n ? n : email ?? "RH";
        try
        {
            return Ok(await import.SynchroniserAVenirAsync(appliquer, false, acteur?.EmployeId ?? acteurId, nom, ct));
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Synchro HTEL : service distant injoignable.");
            return StatusCode(StatusCodes.Status502BadGateway, new { message = "HTEL ou l'annuaire ne répond pas : rien n'a été modifié." });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Synchro HTEL : {Message}", ex.Message);
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message + " Rien n'a été modifié." });
        }
    }

    [HttpPost("annuler")]
    public async Task<IActionResult> Annuler(CancellationToken ct)
    {
        try
        {
            return Ok(await import.AnnulerAsync(ct));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Annulation de l'import HTEL impossible.");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Annulation impossible : rien n'a été modifié." });
        }
    }

    private async Task<IActionResult> ExecuterAsync(int? annee, DateTime? avant, bool appliquer, CancellationToken ct, int? depuis = null)
    {
        var a = annee ?? DateTime.Today.Year;
        if (a < 2020 || a > 2100)
            return BadRequest(new { message = "Année invalide." });
        if (depuis is { } d0 && (d0 < 2000 || d0 > a))
            return BadRequest(new { message = "L'année de départ doit précéder l'année choisie (2000 au plus tôt)." });
        // Par défaut : jusqu'au début du mois précédent (les congés se saisissent dans MyKyntus depuis).
        var aujourdhui = DateTime.Today;
        var date = (avant ?? new DateTime(aujourdhui.Year, aujourdhui.Month, 1).AddMonths(-1)).Date;
        if (date.Year < a || date > new DateTime(a + 1, 1, 1))
            return BadRequest(new { message = "La date de fin de l'historique doit tomber dans l'année choisie." });

        var acteurId = User.GetSubjectId() ?? Guid.Empty;
        var email = User.GetEmail();
        var acteur = await employes.GetByEmployeIdOrEmailAsync(acteurId, email, ct);
        var nom = acteur?.NomComplet is { Length: > 0 } n ? n : email ?? "RH";
        try
        {
            return depuis is { } d && d < a
                ? Ok(await import.ExecuterPlusieursAsync(d, a, date, appliquer, acteur?.EmployeId ?? acteurId, nom, ct))
                : Ok(await import.ExecuterAsync(a, date, appliquer, acteur?.EmployeId ?? acteurId, nom, ct));
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Import HTEL : service distant injoignable.");
            return StatusCode(StatusCodes.Status502BadGateway, new { message = "HTEL ou l'annuaire ne répond pas : rien n'a été modifié." });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Import HTEL : {Message}", ex.Message);
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message + " Rien n'a été modifié." });
        }
    }
}
