using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Planning.Application.PlanningImport;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Persistence;
using R = Planning.Application.PlanningImport.PlanningImportRegles;

namespace Planning.Infrastructure.Services.PlanningImport;

/// <summary>
/// v167 — Import d'un planning fait hors de l'application (voir <see cref="PlanningImportRegles"/>). Chaque case lue
/// remplace la journée de l'agent : horaire de la semaine à la même heure (créé au besoin, avec la durée des autres
/// horaires de l'équipe), début de pause, férié ou repos. La journée est marquée « communiquée hors application » :
/// ses retards comptent même si le planning n'a jamais été envoyé depuis l'application.
/// </summary>
public sealed class PlanningImportService(
    AppDbContext db,
    IPlanningPerimeterResolver perimetre,
    IOptionsMonitor<PointageOptions> options,
    ILogger<PlanningImportService>? logger = null) : IPlanningImportService
{
    private const string Modifiee = "modifiee";
    private const string Identique = "identique";
    private const string Ignoree = "ignoree";
    private const string Erreur = "erreur";

    private sealed record Personne(int Id, string Nom, int? SubServiceId, string? Equipe, bool Actif);

    public async Task<PlanningImportResultDto> ImporterAsync(int? moiId, bool toutVoir, PlanningImportRequest request, CancellationToken ct = default)
    {
        if (moiId is null && !toutVoir)
            throw new UnauthorizedAccessException("Compte Planning introuvable : import impossible.");
        var lignes = (request.Lignes ?? []).Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Nom)).ToList();
        if (lignes.Count == 0) throw new InvalidOperationException("Aucune ligne à importer : le fichier ne contient aucun nom reconnu.");
        if (lignes.Sum(l => l.Jours?.Count ?? 0) > R.MaxCasesParEnvoi)
            throw new InvalidOperationException($"Trop de cases en une fois (maximum {R.MaxCasesParEnvoi}) : importez le fichier semaine par semaine.");

        var aujourdhui = Aujourdhui();
        var perimetreIds = toutVoir ? null : await perimetre.GetManagedSubServiceIdsAsync(moiId!.Value, ct);

        // Rapprochement des noms : « NOM Prénom » dans un ordre quelconque, ou nom d'export HTEL.
        var gens = await db.Users.AsNoTracking()
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.HtelTechnicienName, u.SubServiceId, u.IsActive,
                Equipe = u.SubService != null ? u.SubService.Name : null })
            .ToListAsync(ct);
        var index = new Dictionary<string, List<Personne>>();
        foreach (var g in gens)
        {
            var p = new Personne(g.Id, $"{g.LastName} {g.FirstName}".Trim(), g.SubServiceId, g.Equipe, g.IsActive);
            foreach (var cle in new[] { R.Cle($"{g.LastName} {g.FirstName}"), R.Cle(g.HtelTechnicienName) }.Where(c => c.Length > 0).Distinct())
            {
                if (!index.TryGetValue(cle, out var liste)) index[cle] = liste = [];
                liste.Add(p);
            }
        }

        var resolues = new List<(PlanningImportLigneRequest Ligne, Personne? Qui, string? Erreur)>();
        var dejaVues = new HashSet<int>();
        foreach (var l in lignes)
        {
            var trouves = index.GetValueOrDefault(R.Cle(l.Nom))?.DistinctBy(p => p.Id).ToList() ?? [];
            if (trouves.Count > 1 && trouves.Count(p => p.Actif) == 1) trouves = trouves.Where(p => p.Actif).ToList();
            string? erreur = trouves.Count switch
            {
                0 => "personne introuvable dans l'application (vérifiez l'orthographe du nom)",
                > 1 => "plusieurs comptes portent ce nom : corrigez la ligne à la main dans le planning",
                _ => null,
            };
            var qui = trouves.Count == 1 ? trouves[0] : null;
            if (qui is not null && !toutVoir && (qui.Id == moiId || qui.SubServiceId is not int ss || !perimetreIds!.Contains(ss)))
                (qui, erreur) = (null, qui.Id == moiId ? "votre propre planning ne s'importe pas ici" : "hors de votre périmètre");
            if (qui is not null && !dejaVues.Add(qui.Id))
                (qui, erreur) = (null, "personne déjà présente plus haut dans le fichier");
            resolues.Add((l, qui, erreur));
        }

        var ids = resolues.Where(r => r.Qui is not null).Select(r => r.Qui!.Id).ToList();
        var jours = resolues.Where(r => r.Qui is not null).SelectMany(r => r.Ligne.Jours ?? [])
            .Select(c => DateOnly.TryParseExact(c.Jour, "yyyy-MM-dd", out var d) ? d : (DateOnly?)null)
            .Where(d => d is not null).Select(d => d!.Value).ToList();
        var du = jours.Count > 0 ? jours.Min() : aujourdhui;
        var au = jours.Count > 0 ? jours.Max() : aujourdhui;

        var existantes = ids.Count == 0 ? [] : await db.ShiftAssignments
            .Include(a => a.WeeklyPlanning)
            .Include(a => a.SubServiceShiftConfig)
            .Include(a => a.Shift)
            .Where(a => ids.Contains(a.UserId) && a.AssignedDate >= du && a.AssignedDate <= au)
            .ToListAsync(ct);
        var parJour = existantes.GroupBy(a => (a.UserId, a.AssignedDate)).ToDictionary(g => g.Key, g => g.OrderBy(a => a.Id).First());
        var idsExistantes = existantes.Select(a => a.Id).ToList();
        var declarees = idsExistantes.Count == 0 ? [] : (await db.Declarations.AsNoTracking()
            .Where(d => idsExistantes.Contains(d.ShiftAssignmentId)).Select(d => d.ShiftAssignmentId).ToListAsync(ct)).ToHashSet();

        var plannings = new Dictionary<(int SubServiceId, string Semaine), WeeklyPlanning>();
        var horaires = new Dictionary<(int SubServiceId, string Semaine), List<SubServiceShiftConfig>>();
        var touches = new HashSet<WeeklyPlanning>();
        var resultat = new List<PlanningImportLigneDto>();
        int modifiees = 0, identiques = 0, ignorees = 0, erreurs = 0;

        foreach (var (ligne, qui, erreurLigne) in resolues)
        {
            var cases = new List<PlanningImportCaseDto>();
            foreach (var c in (ligne.Jours ?? []).Where(c => c is not null))
            {
                var dto = await CaseAsync(qui, c, erreurLigne);
                cases.Add(dto);
                switch (dto.Statut)
                {
                    case Modifiee: modifiees++; break;
                    case Identique: identiques++; break;
                    case Ignoree: ignorees++; break;
                    default: erreurs++; break;
                }
            }
            resultat.Add(new PlanningImportLigneDto(ligne.Nom.Trim(), qui?.Id, qui?.Nom, qui?.Equipe, erreurLigne, cases));
        }

        if (request.Appliquer && modifiees > 0)
        {
            var maintenant = DateTime.UtcNow;
            foreach (var p in touches.Where(p => p.Status != PlanningStatus.Archived))
            {
                // Le planning importé est celui qui s'applique : semaine validée, comptée dans le prévu.
                if (p.Status == PlanningStatus.Draft) p.Status = PlanningStatus.Published;
                p.EnregistreLe ??= maintenant;
                p.EnregistrePar ??= moiId;
                p.GenerationErreur = null;
            }
            await db.SaveChangesAsync(ct);
            logger?.LogInformation("Import de planning Excel par {Moi} : {N} journée(s) remplacée(s) pour {P} personne(s).",
                moiId, modifiees, resultat.Count(l => l.Jours.Any(j => j.Statut == Modifiee)));
        }

        return new PlanningImportResultDto(request.Appliquer && modifiees > 0, resultat.Count(l => l.UserId is not null),
            modifiees, identiques, ignorees, erreurs, resultat);

        async Task<PlanningImportCaseDto> CaseAsync(Personne? qui, PlanningImportCaseRequest c, string? erreurLigne)
        {
            var fichier = string.Join(" / ", new[] { c.Valeur?.Trim(), c.Pause?.Trim() }.Where(s => !string.IsNullOrEmpty(s)));
            if (!DateOnly.TryParseExact(c.Jour, "yyyy-MM-dd", out var jour))
                return new PlanningImportCaseDto(default, fichier, null, null, Erreur, "date illisible");
            if (qui is null)
                return new PlanningImportCaseDto(jour, fichier, null, null, Erreur, erreurLigne ?? "personne non reconnue");
            var valeur = R.Lire(c.Valeur);
            if (R.Controler(jour, aujourdhui, valeur) is { } motif)
                return new PlanningImportCaseDto(jour, fichier, null, null, Erreur, motif);
            var actuelle = parJour.GetValueOrDefault((qui.Id, jour));
            var avant = Decrire(actuelle);
            if (valeur!.Type == R.Vide)
                return new PlanningImportCaseDto(jour, fichier, avant, avant, Ignoree, "case vide : journée non modifiée");
            if (valeur.Type == R.Absence)
                return new PlanningImportCaseDto(jour, fichier, avant, avant, Ignoree,
                    $"« {valeur.Code} » : les absences viennent des congés et du tableau de présence, journée non modifiée");
            if (actuelle?.WeeklyPlanning?.Status == PlanningStatus.Archived)
                return new PlanningImportCaseDto(jour, fichier, avant, null, Erreur, "semaine archivée");

            TimeOnly? pause = null;
            if (!string.IsNullOrWhiteSpace(c.Pause))
            {
                pause = R.LireHeure(c.Pause);
                if (pause is null && valeur.Type == R.Travail)
                    return new PlanningImportCaseDto(jour, fichier, avant, null, Erreur, "début de pause illisible (ex. 13:00)");
            }

            if (valeur.Type == R.Repos)
            {
                if (actuelle is null) return new PlanningImportCaseDto(jour, fichier, avant, "OFF", Identique, null);
                if (declarees.Contains(actuelle.Id))
                    return new PlanningImportCaseDto(jour, fichier, avant, null, Erreur, "journée déjà déclarée : passez-la en repos à la main");
                if (request.Appliquer)
                {
                    db.ShiftAssignments.Remove(actuelle);
                    parJour.Remove((qui.Id, jour));
                    touches.Add(actuelle.WeeklyPlanning);
                }
                return new PlanningImportCaseDto(jour, fichier, avant, "OFF", Modifiee, null);
            }

            if (valeur.Type == R.Ferie)
            {
                if (actuelle is { IsHoliday: true })
                    return new PlanningImportCaseDto(jour, fichier, avant, avant, Identique, null);
                if (actuelle is null && qui.SubServiceId is null)
                    return new PlanningImportCaseDto(jour, fichier, avant, null, Erreur, "personne sans équipe dans l'application");
                if (request.Appliquer)
                {
                    var f = actuelle ?? Nouvelle(await PlanningDeAsync(qui.SubServiceId!.Value, jour), qui.Id, jour);
                    f.IsHoliday = true;
                    f.SubServiceShiftConfigId = null;
                    f.SubServiceShiftConfig = null;
                    f.ShiftId = null;
                    f.BreakTime = null;
                    f.HeureDebutManuelle = null;
                    f.HeureFinManuelle = null;
                    f.IsManagerOverride = true;
                    f.CommuniqueHorsApplication = true;
                    touches.Add(f.WeeklyPlanning);
                }
                return new PlanningImportCaseDto(jour, fichier, avant, "Férié", Modifiee, null);
            }

            // Journée travaillée.
            var heure = valeur.Heure!.Value;
            if (actuelle is null && qui.SubServiceId is null)
                return new PlanningImportCaseDto(jour, fichier, avant, null, Erreur, "personne sans équipe dans l'application");
            var apres = $"{heure:HH:mm}" + (pause is { } p0 ? $" · pause {p0:HH:mm}" : "");
            if (actuelle is { IsHoliday: false, HeureDebutManuelle: null, CommuniqueHorsApplication: true }
                && actuelle.SubServiceShiftConfig?.StartTime == heure
                && (pause is null || actuelle.BreakTime == pause))
                return new PlanningImportCaseDto(jour, fichier, avant, avant, Identique, null);
            // Même horaire déjà dans l'application, mais jamais envoyé à temps : seule la marque « diffusé » change.
            var memeHoraire = actuelle is { IsHoliday: false, HeureDebutManuelle: null }
                              && actuelle.SubServiceShiftConfig?.StartTime == heure
                              && (pause is null || actuelle.BreakTime == pause);
            if (request.Appliquer)
            {
                var planning = actuelle?.WeeklyPlanning ?? await PlanningDeAsync(qui.SubServiceId!.Value, jour);
                var horaire = await HoraireAsync(planning, heure, jour);
                var b = actuelle ?? Nouvelle(planning, qui.Id, jour);
                b.IsHoliday = false;
                b.SubServiceShiftConfig = horaire;
                if (horaire.Id > 0) b.SubServiceShiftConfigId = horaire.Id;
                b.ShiftId = null;
                b.HeureDebutManuelle = null;
                b.HeureFinManuelle = null;
                b.BreakTime = pause ?? (actuelle?.SubServiceShiftConfig?.StartTime == heure ? actuelle.BreakTime : horaire.BreakRangeStart);
                b.IsManagerOverride = true;
                b.CommuniqueHorsApplication = true;
                touches.Add(planning);
            }
            return new PlanningImportCaseDto(jour, fichier, avant, apres, Modifiee,
                memeHoraire ? "même horaire ; la journée compte désormais comme communiquée à l'agent" : null);
        }

        ShiftAssignment Nouvelle(WeeklyPlanning planning, int userId, DateOnly jour)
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
            parJour[(userId, jour)] = a;
            return a;
        }

        async Task<WeeklyPlanning> PlanningDeAsync(int sousService, DateOnly jour)
        {
            var lundi = R.Lundi(jour);
            var code = R.CodeSemaine(lundi);
            if (plannings.TryGetValue((sousService, code), out var p)) return p;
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
                    EnregistreLe = DateTime.UtcNow,
                    EnregistrePar = moiId,
                    ShiftAssignments = new List<ShiftAssignment>(),
                    WeeklyShiftConfigs = new List<WeeklyShiftConfig>(),
                };
                db.WeeklyPlannings.Add(p);
            }
            plannings[(sousService, code)] = p;
            return p;
        }

        // Horaire de la semaine qui commence à cette heure ; sinon créé, avec la durée et la pause de l'horaire de
        // l'équipe le plus proche (cette semaine, sinon ses horaires modèles ; à défaut 8 h et 1 h 20 de pause).
        async Task<SubServiceShiftConfig> HoraireAsync(WeeklyPlanning planning, TimeOnly debut, DateOnly jour)
        {
            var cle = (planning.SubServiceId, planning.WeekCode);
            if (!horaires.TryGetValue(cle, out var liste))
                horaires[cle] = liste = await db.SubServiceShiftConfigs
                    .Where(c => c.SubServiceId == planning.SubServiceId && !c.IsTemplate && c.WeekCode == planning.WeekCode)
                    .ToListAsync(ct);
            var samedi = jour.DayOfWeek == DayOfWeek.Saturday;
            var meme = liste.Where(c => c.StartTime == debut)
                .OrderByDescending(c => c.AppliesToSaturday == samedi).ThenBy(c => c.DisplayOrder).FirstOrDefault();
            if (meme is not null) return meme;

            static int Ecart(SubServiceShiftConfig c, TimeOnly t) => Math.Abs((int)(c.StartTime.ToTimeSpan() - t.ToTimeSpan()).TotalMinutes);
            var modele = liste.Where(c => c.AppliesToSaturday == samedi).OrderBy(c => Ecart(c, debut)).FirstOrDefault()
                         ?? liste.OrderBy(c => Ecart(c, debut)).FirstOrDefault()
                         ?? (await db.SubServiceShiftConfigs.AsNoTracking()
                                 .Where(c => c.SubServiceId == planning.SubServiceId && c.IsTemplate).ToListAsync(ct))
                             .OrderBy(c => Ecart(c, debut)).FirstOrDefault();
            var travail = modele?.WorkHours > 0 ? modele.WorkHours : 8;
            var pauseMinutes = modele?.BreakDurationMinutes > 0 ? modele.BreakDurationMinutes : 80;
            // Début de pause proposé : même place dans la journée que l'horaire modèle (sinon 3 h 30 après l'arrivée).
            var decalage = modele is null ? TimeSpan.FromMinutes(210) : modele.BreakRangeStart.ToTimeSpan() - modele.StartTime.ToTimeSpan();
            if (decalage <= TimeSpan.Zero || decalage > TimeSpan.FromHours(8)) decalage = TimeSpan.FromMinutes(210);
            var debutPause = debut.Add(decalage);
            var libelle = R.Libelle(debut);
            var pris = liste.Any(c => c.Label == libelle);
            var h = new SubServiceShiftConfig
            {
                SubServiceId = planning.SubServiceId,
                WeekCode = planning.WeekCode,
                WeekStartDate = planning.WeekStartDate,
                IsTemplate = false,
                AppliesToSaturday = samedi && (modele?.AppliesToSaturday ?? false),
                ShiftModeProfileId = modele?.ShiftModeProfileId,
                Label = pris ? $"{libelle} (import)" : libelle,
                StartTime = debut,
                WorkHours = travail,
                BreakDurationMinutes = pauseMinutes,
                BreakRangeStart = debutPause,
                BreakRangeEnd = debutPause.AddMinutes(pauseMinutes),
                ShiftKind = modele?.ShiftKind ?? ShiftKind.Standard,
                RequiredCount = 0,
                Percentage = 0,
                DisplayOrder = debut.Hour * 60 + debut.Minute,
                CreatedAt = DateTime.UtcNow,
            };
            db.SubServiceShiftConfigs.Add(h);
            liste.Add(h);
            return h;
        }
    }

    /// <summary>Journée telle qu'elle est dans l'application : « OFF », « Férié », « 09:00 · pause 14:00 ».</summary>
    private static string Decrire(ShiftAssignment? a)
    {
        if (a is null) return "OFF";
        if (a.IsHoliday) return "Férié";
        var debut = a.HeureDebutManuelle ?? a.SubServiceShiftConfig?.StartTime ?? a.Shift?.StartTime;
        if (debut is null) return a.IsOnLeave ? "Congé" : "OFF";
        return $"{debut:HH:mm}" + (a.BreakTime is { } p ? $" · pause {p:HH:mm}" : "");
    }

    private DateOnly Aujourdhui()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(options.CurrentValue.FuseauHoraire);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
        }
        catch (Exception)
        {
            return DateOnly.FromDateTime(DateTime.Now);
        }
    }
}
