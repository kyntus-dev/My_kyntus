using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.Abstractions;
using Planning.Application.DTOs;
using Planning.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Planning.API.Securite;
using Planning.Infrastructure.Persistence;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

[ApiController]
[Route("api/media")]
[Authorize]
public class MediaController : ControllerBase
{
    private readonly IMediaAssetService _media;
    private readonly ITicketCommentService _comments;
    private readonly ReclamationAcces _acces;
    private readonly AppDbContext _db;

    public MediaController(IMediaAssetService media, ITicketCommentService comments, ReclamationAcces acces, AppDbContext db)
    {
        _media = media;
        _comments = comments;
        _acces = acces;
        _db = db;
    }

    /// <summary>
    /// v152 — Pièces jointes et commentaires d'une réclamation : mêmes règles que la réclamation (auteur, assigné,
    /// encadrant du périmètre, Admin / RH / Audit). Fichier pas encore rattaché : celui qui l'a déposé (ou
    /// l'administration). Newsletters, guides, idées : inchangé.
    /// </summary>
    private async Task<bool> PeutVoirProprietaireAsync(MediaOwnerType type, int? ownerId, CancellationToken ct)
    {
        if (type == MediaOwnerType.TicketComment && ownerId is int cid)
        {
            var parent = await _db.TicketComments.AsNoTracking()
                .Where(c => c.Id == cid)
                .Select(c => new { c.OwnerType, c.OwnerId })
                .FirstOrDefaultAsync(ct);
            if (parent is null) return true;
            (type, ownerId) = (parent.OwnerType, parent.OwnerId);
        }
        if (type != MediaOwnerType.Reclamation || ownerId is not int rid) return true;
        return await _acces.PeutVoirAsync(User, rid, false, ct) != false;
    }

    private string CurrentUserId =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";

    private string CurrentUserName =>
        User.FindFirstValue(ClaimTypes.Name)
        ?? User.FindFirstValue("name")
        ?? CurrentUserId;

    private bool IsAdminLike =>
        User.IsInRole(KyntusRoleNames.Admin) || User.IsInRole(KyntusRoleNames.Rh) || User.IsInRole(KyntusRoleNames.Manager)
        || User.IsInRole(KyntusRoleNames.Rp) || User.IsInRole(KyntusRoleNames.Audit);

    [HttpPost]
    [RequestSizeLimit(160_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 160_000_000)]
    public async Task<ActionResult<MediaAssetDto>> Upload(IFormFile file, CancellationToken ct)
    {
        try
        {
            var result = await _media.UploadAsync(file, CurrentUserId, ct);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Download(int id, CancellationToken ct)
    {
        var asset = await _db.MediaAssets.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new { m.OwnerType, m.OwnerId, m.UploadedByUserId })
            .FirstOrDefaultAsync(ct);
        if (asset is null) return NotFound();
        if (asset.OwnerType == MediaOwnerType.Orphan
            && !IsAdminLike
            && !ReclamationAcces.Identifiants(User).Contains(asset.UploadedByUserId, StringComparer.OrdinalIgnoreCase))
            return Forbid();
        if (!await PeutVoirProprietaireAsync(asset.OwnerType, asset.OwnerId, ct)) return Forbid();
        var opened = await _media.OpenReadAsync(id, ct);
        if (opened is null) return NotFound();
        var (stream, contentType, fileName) = opened.Value;
        return File(stream, contentType, fileName);
    }

    [HttpGet("by-owner")]
    public async Task<ActionResult<IReadOnlyList<MediaAssetDto>>> ListByOwner(
        [FromQuery] string ownerType,
        [FromQuery] int ownerId,
        CancellationToken ct)
    {
        if (!Enum.TryParse<MediaOwnerType>(ownerType, true, out var type))
            return BadRequest(new { message = "ownerType invalide." });
        if (!await PeutVoirProprietaireAsync(type, ownerId, ct)) return Forbid();
        return Ok(await _media.ListByOwnerAsync(type, ownerId, ct));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var asset = await _db.MediaAssets.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new { m.OwnerType, m.OwnerId })
            .FirstOrDefaultAsync(ct);
        if (asset is not null && !await PeutVoirProprietaireAsync(asset.OwnerType, asset.OwnerId, ct)) return Forbid();
        try
        {
            var ok = await _media.DeleteAsync(id, CurrentUserId, IsAdminLike, ct);
            return ok ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return Forbid(ex.Message);
        }
    }

    [HttpGet("comments")]
    public async Task<ActionResult<IReadOnlyList<TicketCommentDto>>> ListComments(
        [FromQuery] string ownerType,
        [FromQuery] int ownerId,
        CancellationToken ct)
    {
        if (!Enum.TryParse<MediaOwnerType>(ownerType, true, out var type)
            || type is not (MediaOwnerType.Reclamation or MediaOwnerType.Proposition))
            return BadRequest(new { message = "ownerType invalide." });
        if (!await PeutVoirProprietaireAsync(type, ownerId, ct)) return Forbid();
        return Ok(await _comments.ListAsync(type, ownerId, ct));
    }

    [HttpPost("comments")]
    public async Task<ActionResult<TicketCommentDto>> AddComment(
        [FromQuery] string ownerType,
        [FromQuery] int ownerId,
        [FromBody] CreateTicketCommentDto dto,
        CancellationToken ct)
    {
        if (!Enum.TryParse<MediaOwnerType>(ownerType, true, out var type)
            || type is not (MediaOwnerType.Reclamation or MediaOwnerType.Proposition))
            return BadRequest(new { message = "ownerType invalide." });
        if (!await PeutVoirProprietaireAsync(type, ownerId, ct)) return Forbid();
        try
        {
            var result = await _comments.AddAsync(type, ownerId, dto, CurrentUserId, CurrentUserName, ct);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
