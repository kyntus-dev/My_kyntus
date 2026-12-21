using System.Globalization;
using Kyntus.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Planning.Application.PlanningIt;
using Planning.Application.Pointage;
using Planning.Application.Presence;
using Planning.Domain.Enums;
using Planning.Domain.Entities;
using Planning.Infrastructure.Persistence;

namespace Planning.Infrastructure.Services.PlanningIt;

/// <summary>
/// Planning IT partagé : chaque membre (rôles Ingénieur et Support IT) saisit ses horaires et voit
/// ceux de ses collègues ; l'Admin peut corriger toutes les lignes. Les saisies restent modifiables.
/// Ces horaires sont la référence du pointage des membres IT (voir PointageQueryService).
/// </summary>
public sealed class PlanningItService(AppDbContext db, IPointageQueryService? pointage = null) : IPlanningItService
{
    public async Task<PlanningItSoldesDto> GetSoldesAsync(int? viewerUserId, PlanningItDroits droits, int annee, CancellationToken ct = default)
    {
        if (!droits.Voir)
            throw new UnauthorizedAccessException("Accès au planning IT non autorisé.");
        var du = new DateOnly(annee, 1, 1);
        var au = new DateOnly(annee, 12, 31);
        var membres = await MembresAsync(ct);
        // Données personnelles : chacun voit son solde ; « Modifier tout » voit ceux de toute la cellule.
        var ids = membres.Select(m => m.Id)
            .Where(id => droits.ModifierTout || id == viewerUserId)
            .ToList();
        if (ids.Count == 0 || pointage is null)
            return new PlanningItSoldesDto(annee, du, au, []);

        var aujourdhui = DateOnly.FromDateTime(DateTime.UtcNow);
        // v71 : lecture élargie au début du solde d'heures (cumulé, jamais remis à zéro le 24) ; les
        // compteurs de l'année restent limités à l'année.
        var debutSolde = PlanningItRegles.DebutSoldeHeures;
        var lireDu = debutSolde < du ? debutSolde : du;
        var lireAu = au;
        var suivis = await pointage.CalculerPourAsync(ids, lireDu, lireAu, ct);
        return new PlanningItSoldesDto(annee, du, au,
            suivis.Select(s => PlanningItRegles.Solde(s.UserId, s.Jours, aujourdhui, du, au)).ToList());
    }

    public async Task<PlanningItSemaineDto> GetSemaineAsync(int? viewerUserId, PlanningItDroits droits, DateOnly jour, CancellationToken ct = default)
    {
        if (!droits.Voir)
            throw new UnauthorizedAccessException("Accès au planning IT non autorisé.");

        var du = PlanningItRegles.Lundi(jour);
        var au = du.AddDays(6);
        var membres = await MembresAsync(ct);
        var ids = membres.Select(m => m.Id).ToList();

        var horaires = await db.PlanningItHoraires.AsNoTracking()
            .Where(h => ids.Contains(h.UserId) && h.Jour >= du && h.Jour <= au)
            .ToListAsync(ct);
        var commentaires = await db.PlanningItCommentaires.AsNoTracking()
            .Where(c => ids.Contains(c.UserId) && c.Semaine == du)
            .ToDictionaryAsync(c => c.UserId, c => c.Texte, ct);
        var auteurIds = horaires.Where(h => h.UpdatedBy != null).Select(h => h.UpdatedBy!.Value).Distinct().ToList();
        var auteurs = await db.Users.AsNoTracking().Where(u => auteurIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim(), ct);
        var parCle = horaires.ToDictionary(h => (h.UserId, h.Jour));
        // v184 — Absences (motif saisi au tableau de présence, sinon congé validé) affichées sur la case.
        var absences = await AbsencesAsync(ids, du, au, parCle, ct);

        var lignes = membres
            .OrderByDescending(m => m.Id == viewerUserId)
            .ThenBy(m => m.Nom, StringComparer.CurrentCultureIgnoreCase)
            .Select(m => new PlanningItMembreDto(
                m.Id,
                m.Nom,
                m.Role,
                m.Id == viewerUserId,
                droits.ModifierTout || (droits.SaisirSoi && m.Id == viewerUserId),
                Enumerable.Range(0, 7).Select(i =>
                {
                    var d = du.AddDays(i);
                    // v31 : jours fériés français affichés d'office (une saisie reste possible).
                    var ferie = JoursFeries.Nom(d);
                    var absence = absences.GetValueOrDefault((m.Id, d));
                    return parCle.TryGetValue((m.Id, d), out var h)
                        ? new PlanningItJourDto(d, h.Statut, h.Arrivee?.ToString("HH:mm", CultureInfo.InvariantCulture), h.UpdatedAt,
                            h.UpdatedBy is int by ? auteurs.GetValueOrDefault(by) : null, ferie, absence)
                        : new PlanningItJourDto(d, null, null, null, null, ferie, absence);
                }).ToList(),
                commentaires.GetValueOrDefault(m.Id)))
            .ToList();

        return new PlanningItSemaineDto(du, au, droits.ModifierTout, DateTime.UtcNow, lignes);
    }

    /// <summary>
    /// v184 — Code d'absence par membre et par jour : motif saisi au tableau de présence (prioritaire), sinon congé
    /// validé. Un samedi ou un dimanche non travaillé et un férié n'en portent pas (règle v178).
    /// </summary>
    private async Task<Dictionary<(int UserId, DateOnly Jour), string>> AbsencesAsync(
        List<int> ids, DateOnly du, DateOnly au, IReadOnlyDictionary<(int, DateOnly), PlanningItHoraire> saisies, CancellationToken ct)
    {
        var res = new Dictionary<(int, DateOnly), string>();
        var saisis = await db.PresenceJours.AsNoTracking()
            .Where(p => ids.Contains(p.UserId) && p.Jour >= du && p.Jour <= au && p.Code != null && !p.AbsencePartielle)
            .Select(p => new { p.UserId, p.Jour, p.Code })
            .ToListAsync(ct);
        var valides = await db.Conges.AsNoTracking()
            .Where(c => ids.Contains(c.UserId) && c.Status == CongeStatus.Approved && c.StartDate <= au && c.EndDate >= du)
            .Select(c => new { c.UserId, c.StartDate, c.EndDate, c.AbsenceType })
            .ToListAsync(ct);
        bool Compte(int userId, DateOnly jour, AbsenceType type) =>
            CongeJours.Compte(type, jour,
                saisies.TryGetValue((userId, jour), out var h) && h.Statut == PlanningItStatuts.Travail,
                JoursFeries.Nom(jour) is not null);
        foreach (var c in valides)
            for (var d = c.StartDate < du ? du : c.StartDate; d <= c.EndDate && d <= au; d = d.AddDays(1))
                if (Compte(c.UserId, d, c.AbsenceType))
                    res[(c.UserId, d)] = PresenceCodes.DepuisConge(c.AbsenceType);
        foreach (var p in saisis)
            if (PresenceCodes.VersAbsenceType(p.Code) is AbsenceType type && Compte(p.UserId, p.Jour, type))
                res[(p.UserId, p.Jour)] = p.Code!.Trim().ToUpperInvariant();
        return res;
    }

    public async Task SaisirAsync(int? viewerUserId, PlanningItDroits droits, PlanningItCaseRequest request, CancellationToken ct = default)
    {
        var erreur = PlanningItRegles.Controler(viewerUserId, droits, request);
        if (erreur is not null)
            throw new InvalidOperationException(erreur);
        await VerifierMembreAsync(request.UserId, ct);

        var ligne = await db.PlanningItHoraires.FirstOrDefaultAsync(h => h.UserId == request.UserId && h.Jour == request.Jour, ct);
        if (request.Statut is null)
        {
            if (ligne is not null)
                db.PlanningItHoraires.Remove(ligne);
        }
        else
        {
            if (ligne is null)
            {
                ligne = new PlanningItHoraire { UserId = request.UserId, Jour = request.Jour };
                db.PlanningItHoraires.Add(ligne);
            }
            ligne.Statut = request.Statut;
            ligne.Arrivee = request.Statut == PlanningItStatuts.Travail ? PlanningItRegles.LireHeure(request.Arrivee) : null;
            ligne.UpdatedAt = DateTime.UtcNow;
            ligne.UpdatedBy = viewerUserId;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task CommenterAsync(int? viewerUserId, PlanningItDroits droits, PlanningItCommentaireRequest request, CancellationToken ct = default)
    {
        if (!droits.ModifierTout && !(droits.SaisirSoi && viewerUserId == request.UserId))
            throw new InvalidOperationException("Vous ne pouvez modifier que votre propre commentaire.");
        await VerifierMembreAsync(request.UserId, ct);

        var semaine = PlanningItRegles.Lundi(request.Semaine);
        var texte = (request.Texte ?? string.Empty).Trim();
        if (texte.Length > 500)
            texte = texte[..500];
        var ligne = await db.PlanningItCommentaires.FirstOrDefaultAsync(c => c.UserId == request.UserId && c.Semaine == semaine, ct);
        if (texte.Length == 0)
        {
            if (ligne is not null)
                db.PlanningItCommentaires.Remove(ligne);
        }
        else
        {
            if (ligne is null)
            {
                ligne = new PlanningItCommentaire { UserId = request.UserId, Semaine = semaine };
                db.PlanningItCommentaires.Add(ligne);
            }
            ligne.Texte = texte;
            ligne.UpdatedAt = DateTime.UtcNow;
            ligne.UpdatedBy = viewerUserId;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Membres actifs de la cellule IT (rôles Ingénieur et Support IT).</summary>
    private async Task<List<(int Id, string Nom, string? Role)>> MembresAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Role != null)
            .Select(u => new { u.Id, u.LastName, u.FirstName, Role = u.Role.Name })
            .ToListAsync(ct);
        return users
            .Where(u => KyntusRoleNames.IsEquipeIt(u.Role))
            .Select(u => (u.Id, $"{u.LastName} {u.FirstName}".Trim(), (string?)u.Role))
            .ToList();
    }

    private async Task VerifierMembreAsync(int userId, CancellationToken ct)
    {
        var role = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => u.Role != null ? u.Role.Name : null)
            .FirstOrDefaultAsync(ct);
        if (!KyntusRoleNames.IsEquipeIt(role))
            throw new InvalidOperationException("Ce collaborateur ne fait pas partie de la cellule IT.");
    }
}
