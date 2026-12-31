using Kyntus.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;
using Planning.Application.PlanningManuel;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Persistence;
using R = Planning.Application.PlanningManuel.PlanningManuelRegles;

namespace Planning.Infrastructure.Services.PlanningManuel;

/// <summary>
/// v131 — Équipes dont le planning est saisi à la main (Facturation) : cellules nommées dans
/// <c>PlanningManuel__Cellules</c> (séparées par des virgules), « Facturation » par défaut. Leur planning n'est
/// jamais généré ni complété automatiquement ; congés et absences y sont posés comme partout.
/// v137 — Toutes les unités dont la cellule ou le nom commence par ce nom (Facturation, Facturation Bytel,
/// Facturation Orange…) forment UNE seule équipe, comme le planning Excel partagé.
/// </summary>
public static class PlanningManuelEquipes
{
    public static IReadOnlyList<string> Noms()
    {
        var brut = Environment.GetEnvironmentVariable("PlanningManuel__Cellules");
        var noms = (string.IsNullOrWhiteSpace(brut) ? "Facturation" : brut)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(R.Simplifier)
            .Where(n => n.Length > 0)
            .Distinct()
            .ToList();
        return noms;
    }

    /// <summary>
    /// Unités des équipes à planning manuel : une équipe par nom configuré, regroupant toutes les unités actives
    /// dont la cellule ou le nom commence par ce nom. Clé = plus petit identifiant de cellule concerné (stable).
    /// </summary>
    public static async Task<Dictionary<int, (string Nom, HashSet<int> SousServices)>> EquipesAsync(AppDbContext db, CancellationToken ct = default)
    {
        var lignes = await db.SubServices.AsNoTracking()
            .Where(s => !s.IsArchived && !s.Service.IsArchived)
            .Select(s => new { s.Id, s.Name, s.ServiceId, Cellule = s.Service.Name })
            .ToListAsync(ct);
        var res = new Dictionary<int, (string Nom, HashSet<int> SousServices)>();
        foreach (var nom in Noms())
        {
            var unites = lignes
                .Where(s => Concerne(nom, s.Cellule) || Concerne(nom, s.Name))
                .ToList();
            if (unites.Count == 0) continue;
            var cle = unites.Min(s => s.ServiceId);
            var libelle = unites.Select(s => s.Cellule.Trim()).OrderBy(c => c.Length).ThenBy(c => c, StringComparer.Ordinal).First();
            res[cle] = (libelle, unites.Select(s => s.Id).ToHashSet());
        }
        return res;
    }

    /// <summary>« Facturation », « Facturation Bytel », « Facturation  Orange » → équipe « FACTURATION ».</summary>
    public static bool Concerne(string nomEquipe, string? nom)
    {
        var n = R.Simplifier(nom);
        return n == nomEquipe || n.StartsWith(nomEquipe + " ", StringComparison.Ordinal);
    }

    public static async Task<HashSet<int>> SousServicesAsync(AppDbContext db, CancellationToken ct = default) =>
        (await EquipesAsync(db, ct)).Values.SelectMany(e => e.SousServices).ToHashSet();

    public static async Task<bool> EstManuelAsync(AppDbContext db, int subServiceId, CancellationToken ct = default) =>
        (await SousServicesAsync(db, ct)).Contains(subServiceId);

    public const string MessageGeneration =
        "Planning saisi à la main (Facturation) : il n'est pas généré automatiquement. Modifiez-le dans « Planning Facturation ».";
}

public sealed class PlanningManuelService(AppDbContext db, IPlanningPerimeterResolver perimeter) : IPlanningManuelService
{
    private sealed record Equipe(int Id, string Nom, HashSet<int> SousServices);

    public async Task<IReadOnlyList<PlanningManuelEquipeDto>> EquipesAsync(int? viewerUserId, string? role, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false)
    {
        var res = new List<PlanningManuelEquipeDto>();
        foreach (var e in await ChargerEquipesAsync(ct))
        {
            var (voir, modifier) = await DroitsAsync(viewerUserId, role, e, ct, modifierAccorde, modifierRetire);
            if (!voir) continue;
            var agents = await MembresQuery(e).CountAsync(ct);
            res.Add(new PlanningManuelEquipeDto(e.Id, e.Nom, modifier, agents));
        }
        return res.OrderBy(e => e.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<PlanningManuelMoisDto> MoisAsync(int? viewerUserId, string? role, int equipeId, int annee, int mois, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false)
    {
        var e = await EquipeAsync(equipeId, ct);
        var (voir, modifier) = await DroitsAsync(viewerUserId, role, e, ct, modifierAccorde, modifierRetire);
        if (!voir) throw new UnauthorizedAccessException("Accès au planning de cette équipe non autorisé.");

        var du = new DateOnly(annee, mois, 1);
        var au = du.AddMonths(1).AddDays(-1);
        var membres = await MembresQuery(e)
            .Select(u => new { u.Id, u.LastName, u.FirstName, Role = u.Role != null ? u.Role.Name : null,
                Unite = u.SubService != null ? u.SubService.Name : null })
            .ToListAsync(ct);
        var ids = membres.Select(m => m.Id).ToList();

        var affectations = await db.ShiftAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.UserId) && a.AssignedDate >= du && a.AssignedDate <= au
                        && a.WeeklyPlanning.Status != PlanningStatus.Archived)
            .Select(a => new
            {
                a.UserId, a.AssignedDate, a.IsHoliday, a.IsOnLeave, a.HeureDebutManuelle,
                Debut = a.SubServiceShiftConfig != null ? (TimeOnly?)a.SubServiceShiftConfig.StartTime
                    : a.Shift != null ? (TimeOnly?)a.Shift.StartTime : null,
                a.WeeklyPlanning.SubServiceId,
                Declaree = a.Declarations.Any(),
            })
            .ToListAsync(ct);
        var parJour = affectations.GroupBy(a => (a.UserId, a.AssignedDate)).ToDictionary(g => g.Key, g => g.First());
        var absences = await AbsencesAsync(ids, du, au, ct);

        var lignes = membres
            .OrderByDescending(m => m.Id == viewerUserId)
            .ThenBy(m => $"{m.LastName} {m.FirstName}", StringComparer.CurrentCultureIgnoreCase)
            .Select(m => new PlanningManuelLigneDto(m.Id, $"{m.LastName} {m.FirstName}".Trim(), m.Role, m.Id == viewerUserId,
                Enumerable.Range(0, au.DayNumber - du.DayNumber + 1).Select(i =>
                {
                    var j = du.AddDays(i);
                    var absence = absences.GetValueOrDefault((m.Id, j));
                    if (!parJour.TryGetValue((m.Id, j), out var a))
                        return new PlanningManuelCaseDto(j, "OFF", absence, JoursFeries.Nom(j), false, null);
                    var autre = e.SousServices.Contains(a.SubServiceId) ? null : "Journée planifiée dans une autre équipe (renfort)";
                    var valeur = a.IsHoliday ? "Férié"
                        : (a.HeureDebutManuelle ?? a.Debut) is TimeOnly t ? R.Libelle(t) : "OFF";
                    return new PlanningManuelCaseDto(j, valeur, absence, JoursFeries.Nom(j), a.Declaree || autre is not null, autre);
                }).ToList(), m.Unite))
            .ToList();

        var exemple = new TimeOnly(9, 30);
        return new PlanningManuelMoisDto(e.Id, e.Nom, du, au, modifier,
            $"Journée : arrivée → +{R.Duree(R.MinutesProduction)} de production + {R.Duree(R.PauseMinutes)} de pause (ex. {R.Libelle(exemple)} → {R.Libelle(R.Fin(exemple))}).",
            lignes);
    }

    public async Task<PlanningManuelSaisieResultDto> SaisirAsync(int? viewerUserId, string? role, PlanningManuelSaisieRequest request, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false)
    {
        var e = await EquipeAsync(request.EquipeId, ct);
        var (_, modifier) = await DroitsAsync(viewerUserId, role, e, ct, modifierAccorde, modifierRetire);
        if (!modifier) throw new UnauthorizedAccessException("Seuls le référent technique, le superviseur et le chef de projet de l'équipe (ou Admin / RH) modifient ce planning.");
        var cases = (request.Cases ?? Array.Empty<PlanningManuelCaseRequest>()).ToList();
        if (cases.Count == 0) return new PlanningManuelSaisieResultDto(0, 0, []);
        if (cases.Count > R.MaxCasesParEnvoi) throw new InvalidOperationException($"Trop de cases en une fois (maximum {R.MaxCasesParEnvoi}).");

        var membres = await MembresQuery(e).Select(u => new { u.Id, u.SubServiceId, u.LastName, u.FirstName }).ToListAsync(ct);
        var parId = membres.ToDictionary(m => m.Id);
        var erreurs = new List<string>();
        int appliquees = 0, inchangees = 0;

        // Dernière valeur par case (un import peut répéter une case).
        var voulues = cases.GroupBy(c => (c.UserId, c.Jour)).Select(g => g.Last()).OrderBy(c => c.Jour).ToList();
        var du = voulues.Min(c => c.Jour);
        var au = voulues.Max(c => c.Jour);
        var ids = voulues.Select(c => c.UserId).Distinct().ToList();
        var absences = await AbsencesAsync(ids, du, au, ct);
        var existantes = await db.ShiftAssignments
            .Include(a => a.WeeklyPlanning)
            .Include(a => a.SubServiceShiftConfig)
            .Where(a => ids.Contains(a.UserId) && a.AssignedDate >= du && a.AssignedDate <= au)
            .ToListAsync(ct);
        var idsExistantes = existantes.Select(x => x.Id).ToList();
        var declarees = (await db.Declarations.AsNoTracking()
                .Where(d => idsExistantes.Contains(d.ShiftAssignmentId))
                .Select(d => d.ShiftAssignmentId).ToListAsync(ct))
            .ToHashSet();
        var plannings = new Dictionary<(int SubServiceId, string Semaine), WeeklyPlanning>();
        var horaires = new Dictionary<(int SubServiceId, string Semaine, TimeOnly Debut), SubServiceShiftConfig>();

        foreach (var c in voulues)
        {
            if (!parId.TryGetValue(c.UserId, out var m) || m.SubServiceId is not int sousService)
            {
                erreurs.Add($"{c.Jour:dd/MM} : agent {c.UserId} hors de l'équipe {e.Nom}.");
                continue;
            }
            var nom = $"{m.LastName} {m.FirstName}".Trim();
            var valeur = R.Lire(c.Valeur);
            if (R.Controler(c.Jour, valeur) is { } erreur)
            {
                erreurs.Add($"{nom} {c.Jour:dd/MM} : {erreur}");
                continue;
            }
            var actuelle = existantes.FirstOrDefault(x => x.UserId == c.UserId && x.AssignedDate == c.Jour);
            if (actuelle is not null && !e.SousServices.Contains(actuelle.WeeklyPlanning.SubServiceId))
            {
                erreurs.Add($"{nom} {c.Jour:dd/MM} : journée planifiée dans une autre équipe (renfort), non modifiée.");
                continue;
            }
            if (actuelle is not null && declarees.Contains(actuelle.Id))
            {
                erreurs.Add($"{nom} {c.Jour:dd/MM} : journée déjà déclarée, non modifiée.");
                continue;
            }

            if (valeur!.Type == R.Off)
            {
                if (actuelle is null) { inchangees++; continue; }
                db.ShiftAssignments.Remove(actuelle);
                existantes.Remove(actuelle);
                appliquees++;
                continue;
            }

            var planning = actuelle?.WeeklyPlanning ?? await PlanningAsync(sousService, c.Jour, plannings, ct);
            if (planning.Status == PlanningStatus.Archived)
            {
                erreurs.Add($"{nom} {c.Jour:dd/MM} : semaine archivée, non modifiée.");
                continue;
            }
            if (valeur.Type == R.Ferie)
            {
                if (actuelle is { IsHoliday: true }) { inchangees++; continue; }
                var f = actuelle ?? Nouvelle(planning, c.UserId, c.Jour, existantes);
                f.IsHoliday = true;
                f.IsOnLeave = false;
                f.SubServiceShiftConfigId = null;
                f.SubServiceShiftConfig = null;
                f.ShiftId = null;
                f.BreakTime = null;
                f.HeureDebutManuelle = null;
                f.HeureFinManuelle = null;
                f.IsManagerOverride = true;
                appliquees++;
                continue;
            }

            var debut = valeur.Arrivee!.Value;
            var absent = absences.ContainsKey((c.UserId, c.Jour));
            // v144 : journée exacte (8 h 40 + 1 h 20) portée par les horaires saisis de la case.
            var fin = R.Fin(debut);
            if (actuelle is { IsHoliday: false } && actuelle.HeureDebutManuelle == debut && actuelle.HeureFinManuelle == fin
                && actuelle.SubServiceShiftConfig?.StartTime == debut
                && actuelle.SubServiceShiftConfig.BreakDurationMinutes == R.PauseMinutes && actuelle.IsOnLeave == absent)
            {
                inchangees++;
                continue;
            }
            var horaire = await HoraireAsync(planning, debut, horaires, ct);
            var b = actuelle ?? Nouvelle(planning, c.UserId, c.Jour, existantes);
            b.IsHoliday = false;
            b.SubServiceShiftConfig = horaire;
            if (horaire.Id > 0) b.SubServiceShiftConfigId = horaire.Id;
            b.ShiftId = null;
            b.HeureDebutManuelle = debut;
            b.HeureFinManuelle = fin;
            b.BreakTime = R.Pause(debut);
            // Congé validé ou motif d'absence ce jour-là : la journée prévue est gardée, l'agent n'est pas attendu.
            b.IsOnLeave = absent;
            b.IsManagerOverride = true;
            appliquees++;
        }

        // Semaines touchées : publiées (le planning saisi est celui qui s'applique).
        foreach (var p in existantes.Select(x => x.WeeklyPlanning).Concat(plannings.Values).Distinct())
        {
            if (p.Status == PlanningStatus.Draft)
                p.Status = PlanningStatus.Published;
            p.GenerationErreur = null;
            if (viewerUserId is int v && p.ValidatedBy is null) p.ValidatedBy = v;
        }
        await db.SaveChangesAsync(ct);
        return new PlanningManuelSaisieResultDto(appliquees, inchangees, erreurs);
    }

    /// <summary>
    /// v196 — Semaines à envoyer par e-mail : plannings publiés des unités de l'équipe, du mois affiché, non
    /// terminés, avec au moins un agent. L'envoi lui-même est celui de « Envoyer les plannings ».
    /// </summary>
    public async Task<IReadOnlyList<PlanningManuelSemaineEnvoyeeDto>> SemainesAEnvoyerAsync(int? viewerUserId, string? role, int equipeId, int annee, int mois, DateOnly aujourdhui, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false)
    {
        var e = await EquipeAsync(equipeId, ct);
        var (_, modifier) = await DroitsAsync(viewerUserId, role, e, ct, modifierAccorde, modifierRetire);
        if (!modifier) throw new UnauthorizedAccessException("Seuls le référent technique, le superviseur et le chef de projet de l'équipe (ou Admin / RH) envoient ce planning.");

        var du = new DateOnly(annee, mois, 1);
        var au = du.AddMonths(1).AddDays(-1);
        var debutMin = du.AddDays(-6);
        var sousServices = e.SousServices.ToList();
        var plannings = await db.WeeklyPlannings.AsNoTracking()
            .Where(p => sousServices.Contains(p.SubServiceId) && p.Status == PlanningStatus.Published
                        && p.WeekStartDate >= debutMin && p.WeekStartDate <= au)
            .Select(p => new { p.Id, p.WeekCode, p.WeekStartDate, Agents = p.ShiftAssignments.Select(a => a.UserId).Distinct().Count() })
            .ToListAsync(ct);
        return plannings
            .Where(p => p.Agents > 0 && R.SemaineAEnvoyer(p.WeekStartDate, du, au, aujourdhui))
            .OrderBy(p => p.WeekStartDate).ThenBy(p => p.Id)
            .Select(p => new PlanningManuelSemaineEnvoyeeDto(p.Id, p.WeekCode, p.WeekStartDate, p.Agents))
            .ToList();
    }

    // ── Droits ──────────────────────────────────────────────────────────────────────────────────
    private async Task<(bool Voir, bool Modifier)> DroitsAsync(int? viewerUserId, string? role, Equipe e, CancellationToken ct, bool modifierAccorde = false, bool modifierRetire = false)
    {
        var (voir, modifier) = await DroitsDuRoleAsync(viewerUserId, role, e, ct);
        // v152 — « Planning Facturation › Modifier » accordé (Accès par rôle / par compte) à un rôle qui ne modifie pas
        // par défaut : il modifie les équipes qu'il voit (membre, périmètre ou fiche). L'encadrement garde ses règles.
        if (modifierAccorde && voir && !modifier && !ModifieParDefaut(role))
            modifier = true;
        // « Modifier » retiré au rôle ou au compte : lecture seule (le serveur refuse aussi la saisie).
        if (modifierRetire)
            modifier = false;
        return (voir, modifier);
    }

    /// <summary>v152 — Rôles qui modifient le planning de leur équipe sans droit particulier (règles v131).</summary>
    public static bool ModifieParDefaut(string? role) =>
        EstAdminRh(role)
        || KyntusRoleNames.IsReferentTechnique(role)
        || KyntusRoleNames.IsSuperviseur(role)
        || KyntusRoleNames.IsSupportManager(role)
        || KyntusRoleNames.IsChefDeProjet(role);

    private async Task<(bool Voir, bool Modifier)> DroitsDuRoleAsync(int? viewerUserId, string? role, Equipe e, CancellationToken ct)
    {
        if (EstAdminRh(role)) return (true, true);
        if (viewerUserId is not int moi) return (false, false);
        var me = await db.Users.AsNoTracking().Where(u => u.Id == moi && u.IsActive)
            .Select(u => new { u.Id, u.Guid, u.SubServiceId, Role = u.Role != null ? u.Role.Name : null })
            .FirstOrDefaultAsync(ct);
        if (me is null) return (false, false);
        var r = me.Role ?? role;
        var encadrant = KyntusRoleNames.IsReferentTechnique(r) || KyntusRoleNames.IsSuperviseur(r) || KyntusRoleNames.IsChefDeProjet(r);
        var perimetre = (await perimeter.GetManagedSubServiceIdsAsync(me.Id, ct)).Overlaps(e.SousServices);
        var designe = encadrant && await DesigneSurUnAgentAsync(me.Guid, e, ct);
        if (encadrant && (perimetre || designe)) return (true, true);
        var membre = me.SubServiceId is int s && e.SousServices.Contains(s);
        return (membre || perimetre || designe, false);
    }

    /// <summary>Désigné référent, superviseur ou chef de projet (principal ou ajouté) sur la fiche d'un agent de l'équipe.</summary>
    private async Task<bool> DesigneSurUnAgentAsync(Guid moi, Equipe e, CancellationToken ct)
    {
        if (moi == Guid.Empty) return false;
        var cle = moi.ToString();
        var fiches = await db.UserHrProfiles.AsNoTracking()
            .Where(p => p.User.IsActive && p.User.SubServiceId != null && e.SousServices.Contains(p.User.SubServiceId.Value)
                        && (p.ReferentTechniqueId == moi || p.SuperviseurId == moi || p.ChefDeProjetId == moi
                            || (p.ResponsablesSupplementaires != null && p.ResponsablesSupplementaires.Contains(cle))))
            .Select(p => new { p.ReferentTechniqueId, p.SuperviseurId, p.ChefDeProjetId, p.ResponsablesSupplementaires })
            .ToListAsync(ct);
        return fiches.Any(p => p.ReferentTechniqueId == moi || p.SuperviseurId == moi || p.ChefDeProjetId == moi
                               || ResponsablesSupplementaires.Lire(p.ResponsablesSupplementaires).Contient(moi));
    }

    private static bool EstAdminRh(string? role) =>
        string.Equals(role, KyntusRoleNames.Admin, StringComparison.OrdinalIgnoreCase) || string.Equals(role, KyntusRoleNames.Rh, StringComparison.OrdinalIgnoreCase);

    // ── Données ─────────────────────────────────────────────────────────────────────────────────
    private async Task<List<Equipe>> ChargerEquipesAsync(CancellationToken ct) =>
        (await PlanningManuelEquipes.EquipesAsync(db, ct)).Select(kv => new Equipe(kv.Key, kv.Value.Nom, kv.Value.SousServices)).ToList();

    private async Task<Equipe> EquipeAsync(int id, CancellationToken ct) =>
        (await ChargerEquipesAsync(ct)).FirstOrDefault(e => e.Id == id)
        ?? throw new KeyNotFoundException("Équipe à planning manuel introuvable.");

    private IQueryable<User> MembresQuery(Equipe e) =>
        db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.SubServiceId != null && e.SousServices.Contains(u.SubServiceId.Value))
            .Where(PostesProduction.Planifiable);

    /// <summary>Congés validés et motifs d'absence de Présence (journée entière), par agent et par jour.</summary>
    private async Task<Dictionary<(int UserId, DateOnly Jour), string>> AbsencesAsync(List<int> ids, DateOnly du, DateOnly au, CancellationToken ct)
    {
        var res = new Dictionary<(int, DateOnly), string>();
        if (ids.Count == 0) return res;
        var conges = await db.Conges.AsNoTracking()
            .Where(c => ids.Contains(c.UserId) && c.Status == CongeStatus.Approved && c.StartDate <= au && c.EndDate >= du)
            .Select(c => new { c.UserId, c.StartDate, c.EndDate, c.AbsenceType })
            .ToListAsync(ct);
        var virtuels = await PresenceAbsencesPlanning.CongesVirtuelsAsync(db, ids, du, au, ct);
        foreach (var c in conges.Select(c => (c.UserId, c.StartDate, c.EndDate, c.AbsenceType))
                     .Concat(virtuels.Select(v => (v.UserId, v.StartDate, v.EndDate, v.AbsenceType))))
            for (var j = c.StartDate < du ? du : c.StartDate; j <= (c.EndDate > au ? au : c.EndDate); j = j.AddDays(1))
                res.TryAdd((c.UserId, j), LibelleAbsence(c.AbsenceType));
        return res;
    }

    private static string LibelleAbsence(AbsenceType t) => t switch
    {
        AbsenceType.CongesPayes => "Congé payé",
        AbsenceType.CongesSansSolde => "Congé sans solde",
        AbsenceType.ArretMaladie => "Arrêt maladie",
        AbsenceType.AccidentDeTravail => "Accident de travail",
        AbsenceType.AbsenceAutorisee => "Absence autorisée",
        AbsenceType.AbsenceNonAutorisee => "Absence non autorisée",
        AbsenceType.DeuilFamilial => "Deuil familial",
        AbsenceType.EnfantMalade => "Enfant malade",
        AbsenceType.Maternite => "Maternité",
        AbsenceType.Paternite => "Paternité",
        AbsenceType.Recup => "Récupération",
        AbsenceType.NeTravaillePlus => "Ne travaille plus",
        _ => "Absence",
    };

    private async Task<WeeklyPlanning> PlanningAsync(int sousService, DateOnly jour, Dictionary<(int, string), WeeklyPlanning> cache, CancellationToken ct)
    {
        var lundi = R.Lundi(jour);
        var code = R.CodeSemaine(lundi);
        if (cache.TryGetValue((sousService, code), out var p)) return p;
        p = await db.WeeklyPlannings.FirstOrDefaultAsync(x => x.SubServiceId == sousService && x.WeekCode == code, ct);
        if (p is null)
        {
            p = new WeeklyPlanning
            {
                SubServiceId = sousService,
                WeekCode = code,
                WeekStartDate = lundi,
                Status = PlanningStatus.Published,
                CreatedAt = DateTime.UtcNow,
                ShiftAssignments = new List<ShiftAssignment>(),
                WeeklyShiftConfigs = new List<WeeklyShiftConfig>(),
            };
            db.WeeklyPlannings.Add(p);
        }
        cache[(sousService, code)] = p;
        return p;
    }

    /// <summary>Horaire de la semaine pour une heure d'arrivée (créé au besoin ; v144 : pause 1 h 20, journée exacte sur la case).</summary>
    private async Task<SubServiceShiftConfig> HoraireAsync(WeeklyPlanning planning, TimeOnly debut,
        Dictionary<(int, string, TimeOnly), SubServiceShiftConfig> cache, CancellationToken ct)
    {
        var cle = (planning.SubServiceId, planning.WeekCode, debut);
        if (cache.TryGetValue(cle, out var h)) return h;
        h = await db.SubServiceShiftConfigs.FirstOrDefaultAsync(c => c.SubServiceId == planning.SubServiceId
                && !c.IsTemplate && c.WeekCode == planning.WeekCode && c.StartTime == debut
                && c.WorkHours == R.HeuresProduction && c.BreakDurationMinutes == R.PauseMinutes, ct);
        if (h is null)
        {
            var libelle = R.Libelle(debut);
            var pris = await db.SubServiceShiftConfigs.AnyAsync(c => c.SubServiceId == planning.SubServiceId
                && !c.IsTemplate && c.WeekCode == planning.WeekCode && c.Label == libelle, ct);
            var pause = R.Pause(debut);
            h = new SubServiceShiftConfig
            {
                SubServiceId = planning.SubServiceId,
                WeekCode = planning.WeekCode,
                WeekStartDate = planning.WeekStartDate,
                IsTemplate = false,
                AppliesToSaturday = false,
                Label = pris ? $"{libelle} (manuel)" : libelle,
                StartTime = debut,
                WorkHours = R.HeuresProduction,
                BreakDurationMinutes = R.PauseMinutes,
                BreakRangeStart = pause,
                BreakRangeEnd = pause.AddMinutes(R.PauseMinutes),
                ShiftKind = ShiftKind.Standard,
                RequiredCount = 0,
                Percentage = 0,
                DisplayOrder = debut.Hour * 60 + debut.Minute,
                CreatedAt = DateTime.UtcNow,
            };
            db.SubServiceShiftConfigs.Add(h);
        }
        cache[cle] = h;
        return h;
    }

    private ShiftAssignment Nouvelle(WeeklyPlanning planning, int userId, DateOnly jour, List<ShiftAssignment> existantes)
    {
        var a = new ShiftAssignment
        {
            WeeklyPlanning = planning,
            UserId = userId,
            AssignedDate = jour,
            DayOfWeek = (DayOfWeekEnum)(((int)jour.DayOfWeek + 6) % 7),
            IsSaturday = jour.DayOfWeek == DayOfWeek.Saturday,
            IsManagerOverride = true,
        };
        if (planning.Id > 0) a.WeeklyPlanningId = planning.Id;
        db.ShiftAssignments.Add(a);
        existantes.Add(a);
        return a;
    }
}
