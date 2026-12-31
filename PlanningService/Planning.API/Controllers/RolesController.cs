using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.Abstractions;
using Planning.Application.DTOs;
using Planning.Application.Queries.Roles;
using KyntusRoleNames = Kyntus.Messaging.Contracts.KyntusRoleNames;

namespace Planning.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class RolesController(IMediator mediator, IRoleService roles) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAllRoles(CancellationToken ct)
    {
        var result = await mediator.Send(new GetAllRolesQuery(), ct);
        return Ok(result);
    }

    /// <summary>Gestion des rôles (Admin) : nombre de comptes et rôles système protégés.</summary>
    [HttpGet("admin")]
    [Authorize(Roles = KyntusRoleNames.Admin)]
    public async Task<IActionResult> GetAdmin(CancellationToken ct) =>
        Ok(await roles.GetRolesAdminAsync(ct));

    [HttpPost]
    [Authorize(Roles = KyntusRoleNames.Admin)]
    public Task<IActionResult> Creer([FromBody] RoleSaisieRequest body, CancellationToken ct) =>
        Executer(async () => Ok(await roles.CreerAsync(body, ct)));

    [HttpPut("{id:int}")]
    [Authorize(Roles = KyntusRoleNames.Admin)]
    public Task<IActionResult> Modifier(int id, [FromBody] RoleSaisieRequest body, CancellationToken ct) =>
        Executer(async () => Ok(await roles.ModifierAsync(id, body, ct)));

    /// <summary>Supprime le rôle après avoir basculé ses comptes vers <paramref name="remplacementId"/>.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = KyntusRoleNames.Admin)]
    public Task<IActionResult> Supprimer(int id, [FromQuery] int? remplacementId, CancellationToken ct) =>
        Executer(async () => Ok(await roles.SupprimerAsync(id, remplacementId, ct)));

    private async Task<IActionResult> Executer(Func<Task<IActionResult>> action)
    {
        // v190 — Créer, modifier ou supprimer un rôle : Super Admin seulement (comme « Accès par rôle »).
        if (!Kyntus.Iam.KyntusAdminClaims.IsSuperAdmin(User))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                code = "SUPER_ADMIN_ONLY",
                error = "Les rôles ne sont pas modifiables avec votre compte.",
                message = "Les rôles ne sont pas modifiables avec votre compte.",
            });
        try
        {
            return await action();
        }
        catch (RoleRegleException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }
}
