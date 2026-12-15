using Kyntus.Identity.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.Abstractions;
using Planning.Application.DTOs;
using Planning.Application.Users;
using Planning.Infrastructure.Services;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

/// <summary>
/// v49 — Import du fichier RH depuis l'écran « Liaisons HTEL » : les employés sont créés en lot,
/// sans mail interne (v47). Réservé aux RH, chefs de projet (RP compris) et à l'Admin.
/// <para>
/// v66 — Chaque import vérifie aussi les fiches existantes : une ligne dont la fiche existe déjà
/// (CIN, puis nom) met cette fiche en conformité avec le fichier au lieu d'être écartée ; seules les
/// lignes sans fiche sont créées, et les cas douteux sont signalés sans rien modifier.
/// </para>
/// </summary>
[ApiController]
[Authorize]
[Route("api/users/import-employes")]
public sealed class ImportEmployesController(
    IUserService userService,
    IFichesReferenceService fiches,
    IFormationInitialTrainingClient formationInitiale) : ControllerBase
{
    private const int MaxLignes = 500;

    private static readonly string[] RolesAutorises =
        [KyntusRoleNames.Admin, KyntusRoleNames.Rh, KyntusRoleNames.Rp, KyntusRoleNames.ChefDeProjet];

    [HttpPost]
    public async Task<IActionResult> Importer([FromBody] ImportEmployesRequest request, CancellationToken ct)
    {
        var role = User.GetAuthRole() ?? string.Empty;
        if (!RolesAutorises.Contains(role, StringComparer.OrdinalIgnoreCase))
            return Forbid();

        var lignes = request?.Lignes ?? new List<LigneImportEmployeDto>();
        if (lignes.Count == 0)
            return BadRequest(new { message = "Aucune ligne à importer." });
        if (lignes.Count > MaxLignes)
            return BadRequest(new { message = $"Fichier trop volumineux ({lignes.Count} lignes, maximum {MaxLignes})." });
        if (request!.RoleId <= 0)
            return BadRequest(new { message = "Choisissez le rôle des employés importés." });

        try
        {
            // 1. Fiches existantes : vérification et mise à jour d'après le fichier.
            var auteur = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value
                         ?? User.FindFirst("email")?.Value
                         ?? User.Identity?.Name
                         ?? "inconnu";
            var synchro = await fiches.SynchroniserImportEmployesAsync(lignes, auteur, ct);

            // 2. Lignes sans fiche : création (avec le contrôle de doublon existant).
            var aCreer = lignes.Where(l => synchro.ACreer.Contains(l.Numero)).ToList();
            var creation = aCreer.Count == 0
                ? new ImportEmployesResultDto(new List<ImportEmployeResultatDto>(), 0, 0)
                : await userService.ImporterEmployesAsync(request with { Lignes = aCreer }, ct);

            // 3. v114 — Agents créés en formation : parcours de formation initiale, comme à la création
            // d'une fiche à la main. Un échec n'annule pas la fiche : il est signalé sur la ligne.
            var creees = await CreerParcoursFormationAsync(request, aCreer, creation.Resultats, ct);

            var resultats = synchro.Resultats.Concat(creees).OrderBy(r => r.Numero).ToList();
            int Nb(string statut) => resultats.Count(r => r.Statut == statut);
            return Ok(new ImportEmployesResultDto(
                resultats,
                creation.Crees,
                Nb(ImportEmployeStatuts.Erreur),
                Nb(ImportEmployeStatuts.MisAJour),
                Nb(ImportEmployeStatuts.AJour),
                Nb(ImportEmployeStatuts.AVerifier),
                resultats.Any(r => r.Statut == ImportEmployeStatuts.MisAJour) ? synchro.ImportId : null));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private async Task<List<ImportEmployeResultatDto>> CreerParcoursFormationAsync(
        ImportEmployesRequest request,
        List<LigneImportEmployeDto> lignes,
        List<ImportEmployeResultatDto> resultats,
        CancellationToken ct)
    {
        var parNumero = lignes.GroupBy(l => l.Numero).ToDictionary(g => g.Key, g => g.First());
        var sortie = new List<ImportEmployeResultatDto>(resultats.Count);
        foreach (var r in resultats)
        {
            if (!r.Ok || r.Statut != ImportEmployeStatuts.Cree
                || !Guid.TryParse(r.Guid, out var guid)
                || !parNumero.TryGetValue(r.Numero, out var ligne))
            {
                sortie.Add(r);
                continue;
            }

            var formation = FormationImportEmploye.Resoudre(ligne, request);
            if (!formation.EnFormation || formation.Debut is not DateOnly debut || formation.FinPrevue is not DateOnly fin)
            {
                sortie.Add(r);
                continue;
            }

            var ok = await formationInitiale.TryCreateInitialPathAsync(
                guid,
                $"{r.Prenom} {r.Nom}".Trim(),
                debut.ToDateTime(TimeOnly.MinValue),
                fin.ToDateTime(TimeOnly.MinValue),
                ct);
            sortie.Add(ok ? r : r with
            {
                Message = "Employé créé en formation ; parcours de formation à créer depuis sa fiche.",
            });
        }
        return sortie;
    }
}
