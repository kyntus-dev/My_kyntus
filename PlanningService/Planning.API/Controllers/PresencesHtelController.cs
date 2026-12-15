using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.Presence;
using Planning.Infrastructure.Services.Presence;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

/// <summary>
/// v125 — Reprise de l'historique du calendrier de présence HTEL (motifs, autorisations, commentaires,
/// manquements, éléments de paie) dans les tableaux MyKyntus. Touche toute l'entreprise : réservé à ceux qui
/// modifient le tableau des présences (« Tableau des présences › Modifier ») avec une vue de toute l'entreprise
/// (Admin, RH, ou portée « Toute l'entreprise »).
/// </summary>
[ApiController]
[Authorize]
[Route("api/planning/presences/historique-htel")]
public sealed class PresencesHtelController(ImportPresencesHtelService import, IPolicyEvaluator policy) : ControllerBase
{
    private const string CapVoir = "presences.View";
    private const string CapAgir = "presences.Act";

    /// <summary>Aperçu : ce que la reprise écrirait pour l'année (rien n'est modifié).</summary>
    [HttpGet("apercu")]
    public Task<ActionResult<ImportPresencesHtelRapport>> Apercu([FromQuery] int? annee, CancellationToken ct) =>
        ExecuterAsync(annee, appliquer: false, ct);

    /// <summary>Reprise de l'année (relançable : suit HTEL, ne touche jamais une saisie MyKyntus).</summary>
    [HttpPost]
    public Task<ActionResult<ImportPresencesHtelRapport>> Appliquer([FromQuery] int? annee, CancellationToken ct) =>
        ExecuterAsync(annee, appliquer: true, ct);

    /// <summary>Retire tout ce que la reprise a écrit pour l'année (périodes de paie validées exceptées).</summary>
    [HttpDelete]
    public async Task<ActionResult<AnnulationPresencesHtelRapport>> Annuler([FromQuery] int? annee, CancellationToken ct)
    {
        if (!await AutoriseAsync(ct)) return Forbid();
        if (Annee(annee) is not int a) return BadRequest(new { message = "Année invalide." });
        return Ok(await import.AnnulerAsync(a, ct));
    }

    private async Task<ActionResult<ImportPresencesHtelRapport>> ExecuterAsync(int? annee, bool appliquer, CancellationToken ct)
    {
        if (!await AutoriseAsync(ct)) return Forbid();
        if (Annee(annee) is not int a) return BadRequest(new { message = "Année invalide." });
        try
        {
            return Ok(await import.ExecuterAsync(a, appliquer, ct));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message is { Length: > 0 } m ? m : "API HTEL indisponible." });
        }
    }

    private static int? Annee(int? annee)
    {
        var courante = DateTime.UtcNow.Year;
        var a = annee ?? courante;
        return a >= 2015 && a <= courante ? a : null;
    }

    private async Task<bool> AutoriseAsync(CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? KyntusRoleNames.Employee;
        var sujet = User.GetSubjectId() ?? Guid.Empty;
        if (!(await policy.EvaluateAsync(new PolicyRequest(sujet, role, CapAgir, "platform"), ct)).Allowed) return false;
        if (string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase) || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase))
            return true;
        return (await policy.EvaluateAsync(new PolicyRequest(sujet, role, CapVoir, "platform", "toute-l-entreprise"), ct)).Allowed;
    }
}
