using EmployeeDirectory.API.Filters;
using EmployeeDirectory.Application.Org;
using EmployeeDirectory.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EmployeeDirectory.API.Controllers;

public sealed record LigneCollaborateurDto(
    string? Nom, string? Fonction, string? Contrat, string? Pole, string? Cellule,
    string? ReferentTechnique, string? Superviseur, string? ChefDeProjet);

/// <param name="Correspondances">Noms du fichier non reconnus, rattachés à un compte par l'Admin / RH dans l'aperçu.</param>
public sealed record ReorganisationRequest(IReadOnlyList<LigneCollaborateurDto>? Lignes, bool Appliquer,
    IReadOnlyDictionary<string, Guid>? Correspondances = null);

/// <summary>
/// v130 — Mise à jour de l'organisation depuis la liste des collaborateurs. <c>Appliquer = false</c> : aperçu sans
/// aucune écriture. <c>Appliquer = true</c> : applique (mêmes droits que l'écran Organisation).
/// </summary>
[ApiController]
[Route("api/directory/org/reorganisation-collaborateurs")]
[Authorize]
public sealed class ReorganisationCollaborateursController(IReorganisationCollaborateursService service) : ControllerBase
{
    private const int MaxLignes = 2000;

    [OrgWriteAccess]
    [HttpPost]
    public async Task<ActionResult<ResultatReorganisation>> Executer([FromBody] ReorganisationRequest body, CancellationToken ct)
    {
        var lignes = (body.Lignes ?? Array.Empty<LigneCollaborateurDto>())
            .Where(l => !string.IsNullOrWhiteSpace(l.Nom))
            .Select(l => new ImportCollaborateurs.Ligne(
                l.Nom!.Trim(), l.Fonction?.Trim() ?? "", l.Contrat?.Trim() ?? "", l.Pole?.Trim() ?? "", l.Cellule?.Trim() ?? "",
                l.ReferentTechnique?.Trim() ?? "", l.Superviseur?.Trim() ?? "", l.ChefDeProjet?.Trim() ?? ""))
            .ToList();
        if (lignes.Count == 0) return BadRequest(new { error = "Aucune ligne avec un nom dans le fichier." });
        if (lignes.Count > MaxLignes) return BadRequest(new { error = $"Fichier trop long (plus de {MaxLignes} lignes)." });

        try
        {
            // Aperçu et application ne dépendent pas de l'annulation de la requête une fois lancés.
            var resultat = await service.ExecuterAsync(lignes, body.Correspondances, body.Appliquer, User.GetSubjectId(),
                body.Appliquer ? CancellationToken.None : ct);
            return Ok(resultat);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }
}
