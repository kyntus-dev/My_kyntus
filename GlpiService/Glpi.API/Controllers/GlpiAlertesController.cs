using System.Net.Mail;
using Glpi.API.Donnees;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Glpi.API.Controllers;

/// <summary>
/// Alertes mail du Dashboard GLPI (v93d). Consulter : droit « Dashboard GLPI » (Voir). Modifier les
/// destinataires / mots-clés ou envoyer un mail de test : droit « Dashboard GLPI » (Configurer).
/// Rien n'est écrit dans GLPI : les réglages sont gardés par ce service.
/// </summary>
[ApiController]
[Route("api/glpi/alertes")]
[Authorize]
public sealed class GlpiAlertesController(AlertesGlpi alertes, IPolicyEvaluator policy) : ControllerBase
{
    public const string DroitVoir = "glpi.dashboard.View";
    public const string DroitConfigurer = "glpi.dashboard.Configure";
    public const int MaxDestinataires = 10;
    public const int MaxMotsCles = 30;

    public sealed record ReglagesAlertesRequete(bool Active, List<string>? Destinataires, List<string>? MotsCles);
    public sealed record TestAlertesRequete(List<string>? Destinataires);

    private async Task<bool> AAsync(string droit, CancellationToken ct)
    {
        var sujet = User.GetSubjectId();
        if (sujet is null || sujet == Guid.Empty) return false;
        var d = await policy.EvaluateAsync(new PolicyRequest(sujet.Value, User.GetAuthRole() ?? "", droit, "platform"), ct);
        return d.Allowed;
    }

    private string Auteur() => User.GetEmail() ?? User.GetSubjectId()?.ToString() ?? "inconnu";

    private object Vue(EtatAlertes e, bool peutConfigurer) => new
    {
        active = e.Active,
        destinataires = e.Destinataires,
        motsCles = e.MotsCles,
        profilRh = alertes.ProfilRh,
        mailConfigure = alertes.MailConfigure,
        expediteur = alertes.MailConfigure ? alertes.Expediteur : null,
        peutConfigurer,
        modifiePar = e.ModifiePar,
        modifieLe = e.ModifieLe,
        derniereVerification = alertes.DerniereVerification,
        erreur = alertes.DerniereErreur,
        journal = e.Journal.Take(20).Select(j => new
        {
            le = j.Le, ticketId = j.TicketId, titre = j.Titre, motifs = j.Motifs, envoye = j.Envoye, statut = j.Statut,
        }),
    };

    /// <summary>Adresses valides, sans doublon ; null si une adresse est invalide.</summary>
    public static List<string>? Adresses(IEnumerable<string>? brutes, out string? invalide)
    {
        invalide = null;
        var l = new List<string>();
        foreach (var b in brutes ?? [])
        {
            var a = (b ?? "").Trim();
            if (a.Length == 0) continue;
            if (a.Length > 200 || !MailAddress.TryCreate(a, out var m) || m.Address != a || !a.Contains('.', StringComparison.Ordinal))
            {
                invalide = a;
                return null;
            }
            if (!l.Contains(a, StringComparer.OrdinalIgnoreCase)) l.Add(a);
        }
        return l;
    }

    [HttpGet]
    public async Task<IActionResult> Lire(CancellationToken ct)
    {
        if (!await AAsync(DroitVoir, ct)) return StatusCode(StatusCodes.Status403Forbidden, new { message = "Droit « Dashboard GLPI » requis." });
        var peut = await AAsync(DroitConfigurer, ct);
        return Ok(Vue(await alertes.CopieAsync(ct), peut));
    }

    [HttpPut]
    public async Task<IActionResult> Regler([FromBody] ReglagesAlertesRequete r, CancellationToken ct)
    {
        if (!await AAsync(DroitConfigurer, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Droit « Dashboard GLPI › Configurer » requis pour modifier les alertes." });
        var dest = Adresses(r.Destinataires, out var invalide);
        if (dest is null) return BadRequest(new { message = $"Adresse mail invalide : « {invalide} »." });
        if (dest.Count > MaxDestinataires) return BadRequest(new { message = $"{MaxDestinataires} destinataires au plus." });
        if (r.Active && dest.Count == 0) return BadRequest(new { message = "Indiquez au moins un destinataire pour activer les alertes." });
        var mots = (r.MotsCles ?? []).Select(m => (m ?? "").Trim()).Where(m => m.Length > 0)
            .DistinctBy(DetectionAlertes.Normaliser).ToList();
        if (mots.Count > MaxMotsCles) return BadRequest(new { message = $"{MaxMotsCles} mots-clés au plus." });
        if (mots.Any(m => m.Length > 60 || DetectionAlertes.Normaliser(m).Length < 3))
            return BadRequest(new { message = "Chaque mot-clé doit faire entre 3 et 60 caractères (lettres ou chiffres)." });
        var e = await alertes.ReglerAsync(r.Active, dest, mots, Auteur(), ct);
        return Ok(Vue(e, true));
    }

    [HttpPost("test")]
    public async Task<IActionResult> Tester([FromBody] TestAlertesRequete r, CancellationToken ct)
    {
        if (!await AAsync(DroitConfigurer, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Droit « Dashboard GLPI › Configurer » requis." });
        if (!alertes.MailConfigure)
            return BadRequest(new { message = "Le serveur d'envoi de mails n'est pas encore configuré (KYNTUS_GLPI_SMTP_… dans .env)." });
        var dest = Adresses(r.Destinataires, out var invalide);
        if (dest is null) return BadRequest(new { message = $"Adresse mail invalide : « {invalide} »." });
        if (dest.Count == 0) return BadRequest(new { message = "Indiquez au moins un destinataire." });
        if (dest.Count > MaxDestinataires) return BadRequest(new { message = $"{MaxDestinataires} destinataires au plus." });
        try
        {
            await alertes.EnvoyerTestAsync(dest, Auteur(), ct);
            return Ok(new { message = $"Mail de test envoyé à {string.Join(", ", dest)}." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Message du serveur de mails (jamais le mot de passe) : utile pour régler Microsoft 365.
            var detail = ex.InnerException?.Message is { Length: > 0 } inner ? $"{ex.Message} ({inner})" : ex.Message;
            return StatusCode(StatusCodes.Status502BadGateway, new { message = "Envoi impossible : " + detail });
        }
    }
}
