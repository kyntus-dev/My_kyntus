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
    [HttpGet("apercu")]
    public Task<IActionResult> Apercu([FromQuery] int? annee, [FromQuery] DateTime? avant, CancellationToken ct) =>
        ExecuterAsync(annee, avant, appliquer: false, ct);

    [HttpPost]
    public Task<IActionResult> Importer([FromQuery] int? annee, [FromQuery] DateTime? avant, CancellationToken ct) =>
        ExecuterAsync(annee, avant, appliquer: true, ct);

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

    private async Task<IActionResult> ExecuterAsync(int? annee, DateTime? avant, bool appliquer, CancellationToken ct)
    {
        var a = annee ?? DateTime.Today.Year;
        if (a < 2020 || a > 2100)
            return BadRequest(new { message = "Année invalide." });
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
            return Ok(await import.ExecuterAsync(a, date, appliquer, acteur?.EmployeId ?? acteurId, nom, ct));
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
