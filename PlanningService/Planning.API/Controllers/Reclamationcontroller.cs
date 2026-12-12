using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using System.Security.Claims;
using Planning.API.Securite;

namespace Planning.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ReclamationController : ControllerBase
    {
        private readonly IReclamationService _service;
        private readonly ReclamationAcces _acces;

        public ReclamationController(IReclamationService service, ReclamationAcces acces)
        {
            _service = service;
            _acces = acces;
        }

        // v152 -- Perimetre : voir Planning.API.Securite.ReclamationAcces.
        private Task<IReadOnlyCollection<string>?> AuteursAsync(CancellationToken ct) => _acces.AuteursAsync(User, ct);

        private Task<bool?> PeutVoirAsync(int id, bool traitement, CancellationToken ct) => _acces.PeutVoirAsync(User, id, traitement, ct);

        // --------------------------------------------------------------
        // POST /api/reclamation ó Soumettre (tous les rÙles)
        // --------------------------------------------------------------
        [HttpPost]
        [Authorize(Roles = "Employee,Ing√©nieur,Support IT,RH,Manager,Coach,RP,Admin,Audit,EquipeFormation")]
        public async Task<ActionResult<ReclamationDto>> Soumettre([FromBody] CreateReclamationDto dto)
        {
            // ? AJOUTEZ CES DEUX LIGNES
            Console.WriteLine($"?? UserId claim: '{UserId}'");
            Console.WriteLine($"?? UserNom claim: '{UserNom}'");

            var result = await _service.SoumettreAsync(dto, UserId, UserNom, UserRole);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }

        // --------------------------------------------------------------
        // GET /api/reclamation/mes-demandes ó Suivre ses demandes (tous)
        // --------------------------------------------------------------
        [HttpGet("mes-demandes")]
        [Authorize(Roles = "Employee,Ing√©nieur,Support IT,RH,Manager,Coach,RP,Admin,Audit,Equipe_Formation")]
        public async Task<ActionResult<PaginatedResult<ReclamationDto>>> MesDemandes(
            [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        {
            var result = await _service.GetMesDemandesAsync(UserId, page, pageSize);
            return Ok(result);
        }

        // --------------------------------------------------------------
        // GET /api/reclamation/{id}
        // --------------------------------------------------------------
        [HttpGet("{id:int}")]
        [Authorize(Roles = "Employee,Ing√©nieur,Support IT,RH,Manager,Coach,RP,Admin,Audit,EquipeFormation")]
        public async Task<ActionResult<ReclamationDetailDto>> GetById(int id, CancellationToken ct = default)
        {
            // v152 : plus de lecture d'une demande d'autrui par son numero (auteur, assignee ou perimetre).
            var peut = await PeutVoirAsync(id, false, ct);
            if (peut is null) return NotFound();
            if (peut == false) return Forbid();
            var result = await _service.GetByIdAsync(id, UserId);
            return result is null ? NotFound() : Ok(result);
        }

        // --------------------------------------------------------------
        // GET /api/reclamation ó Toutes (RH, Manager, RP, Admin)
        // --------------------------------------------------------------
        [HttpGet]
        [Authorize(Roles = "RH,Manager,RP,Admin")]
        public async Task<ActionResult<PaginatedResult<ReclamationDto>>> GetAll(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? status = null,
            [FromQuery] string? priorite = null,
            CancellationToken ct = default)
        {
            var result = await _service.GetAllAsync(page, pageSize, status, priorite, await AuteursAsync(ct), UserId);
            return Ok(result);
        }

        // --------------------------------------------------------------
        // PUT /api/reclamation/{id}/traiter (RH, Manager, RP, Admin)
        // --------------------------------------------------------------
        [HttpPut("{id:int}/traiter")]
        [Authorize(Roles = "RH,Manager,RP,Admin")]
        public async Task<IActionResult> Traiter(
            int id, [FromBody] UpdateReclamationStatusDto dto, CancellationToken ct = default)
        {
            var peut = await PeutVoirAsync(id, true, ct);
            if (peut is null) return NotFound();
            if (peut == false) return Forbid();
            await _service.TraiterAsync(id, dto, UserId, UserNom);
            return NoContent();
        }

        // --------------------------------------------------------------
        // PUT /api/reclamation/{id}/assigner (RH, Manager, RP, Admin)
        // --------------------------------------------------------------
        [HttpPut("{id:int}/assigner")]
        [Authorize(Roles = "RH,Manager,RP,Admin")]
        public async Task<IActionResult> Assigner(
            int id, [FromBody] AssignReclamationDto dto, CancellationToken ct = default)
        {
            var peut = await PeutVoirAsync(id, true, ct);
            if (peut is null) return NotFound();
            if (peut == false) return Forbid();
            await _service.AssignerAsync(id, dto, UserId, UserNom);
            return NoContent();
        }

        // --------------------------------------------------------------
        // PUT /api/reclamation/{id}/prioriser (RH, Manager, RP, Admin)
        // --------------------------------------------------------------
        [HttpPut("{id:int}/prioriser")]
        [Authorize(Roles = "RH,Manager,RP,Admin")]
        public async Task<IActionResult> Prioriser(
            int id, [FromBody] PrioriserReclamationDto dto, CancellationToken ct = default)
        {
            var peut = await PeutVoirAsync(id, true, ct);
            if (peut is null) return NotFound();
            if (peut == false) return Forbid();
            await _service.PrioriserAsync(id, dto, UserId, UserNom);
            return NoContent();
        }

        // --------------------------------------------------------------
        // GET /api/reclamation/reporting (RH, Manager, RP, Admin, Audit)
        // --------------------------------------------------------------
        [HttpGet("reporting")]
        [Authorize(Roles = "RH,Manager,RP,Admin,Audit")]
        public async Task<ActionResult<SatisfactionReportDto>> Reporting(
            [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null,
            CancellationToken ct = default)
        {
            var result = await _service.GetReportSatisfactionAsync(from, to, await AuteursAsync(ct), UserId);
            return Ok(result);
        }

        // --------------------------------------------------------------
        // GET /api/reclamation/historique (RP, Admin, Audit)
        // --------------------------------------------------------------
        [HttpGet("historique")]
        [Authorize(Roles = "RP,Admin,Audit")]
        public async Task<ActionResult<PaginatedResult<ReclamationDetailDto>>> Historique(
            [FromQuery] int? reclamationId = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken ct = default)
        {
            var result = await _service.GetHistoriqueAsync(reclamationId, page, pageSize, await AuteursAsync(ct), UserId);
            return Ok(result);
        }

        // --------------------------------------------------------------
        // POST /api/reclamation/{id}/satisfaction (auteur uniquement)
        // --------------------------------------------------------------
        [HttpPost("{id:int}/satisfaction")]
        [Authorize(Roles = "Employee,Ing√©nieur,Support IT,RH,Manager,Coach,RP,Admin,Audit,EquipeFormation")]
        public async Task<IActionResult> NoteSatisfaction(int id, [FromBody] SatisfactionDto dto)
        {
            try
            {
                await _service.NoteSatisfactionAsync(id, dto, UserId);
                return NoContent();
            }
            catch (UnauthorizedAccessException ex)
            {
                return Forbid(); // 403
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message }); // 400
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message }); // 404
            }
        }
        // --------------------------------------------------------------
        // Claims helpers
        // --------------------------------------------------------------
        private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        private string UserNom => User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        private string UserRole => User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
    }
}