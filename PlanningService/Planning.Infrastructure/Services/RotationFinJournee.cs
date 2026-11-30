using Planning.Domain.Entities;
using Planning.Domain.Enums;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v64 — Rotation équitable des heures de fin de journée.
/// <para>
/// Après la génération (quotas, niveaux, alternance), les horaires sont échangés deux à deux entre
/// agents du même jour, du même mode et du même niveau, pour que les fins tardives tournent : celui qui
/// a déjà cumulé le plus de fins tardives (8 semaines d'historique + semaine en cours) cède son horaire
/// tardif à celui qui en a eu le moins. Un échange ne change ni les quotas par créneau, ni l'équilibre
/// des niveaux ; il est refusé s'il crée deux jours de suite sur le même horaire, s'il dépasse le
/// maximum d'un même horaire dans la semaine, ou s'il touche une journée figée, corrigée à la main,
/// une demande exceptionnelle, un renfort, un switch de mode ou un agent en formation plateau
/// (jamais ouverture / fermeture).
/// </para>
/// <para>
/// Charge d'un agent = somme des écarts (en heures) entre son heure de fin et l'heure de fin moyenne
/// des horaires de la semaine. Un échange n'est fait que s'il réduit strictement l'écart entre les deux
/// agents (L_x − L_y &gt; δ), ce qui garantit l'arrêt et évite de favoriser toujours les mêmes.
/// </para>
/// </summary>
public static class RotationFinJournee
{
    private const int PassesMax = 12;

    /// <summary>Heure de fin d'un horaire, en minutes depuis minuit (pause comprise).</summary>
    public static double FinMinutes(SubServiceShiftConfig c) =>
        c.StartTime.Hour * 60 + c.StartTime.Minute + c.WorkHours * 60 + Math.Max(0, c.BreakDurationMinutes);

    /// <summary>Poids d'un horaire : écart (heures) entre sa fin et la fin moyenne des horaires donnés.</summary>
    public static Dictionary<int, double> Poids(IEnumerable<SubServiceShiftConfig> configs)
    {
        var liste = configs.ToList();
        if (liste.Count == 0) return new Dictionary<int, double>();
        var moyenne = liste.Average(FinMinutes);
        return liste.ToDictionary(c => c.Id, c => (FinMinutes(c) - moyenne) / 60.0);
    }

    /// <summary>Journée qu'aucun échange ne doit toucher.</summary>
    public static bool Figee(ShiftAssignment a) =>
        a.IsManagerOverride || a.IsExceptionalRequest || a.IsModeOverride || a.IsReinforcement
        || a.IsHalfDaySaturday || a.IsSaturday || a.IsOnLeave || a.IsHoliday || a.SubServiceShiftConfigId is null;

    /// <summary>
    /// Équilibre les fins de journée des <paramref name="aTraiter"/> (journées régénérées, lundi-vendredi).
    /// <paramref name="semaine"/> : toutes les journées de la semaine (régénérées et figées) pour les règles
    /// d'alternance ; <paramref name="historique"/> : charge passée par agent ;
    /// <paramref name="chargeSamedi"/> (v92) : fin tardive du samedi de cette même semaine, ajoutée à la
    /// charge, pour qu'un agent qui ferme le samedi ne cumule pas en plus les fins tardives de la semaine.
    /// Retourne le nombre d'échanges.
    /// </summary>
    public static int Equilibrer(
        IReadOnlyList<ShiftAssignment> aTraiter,
        IReadOnlyList<ShiftAssignment> semaine,
        IReadOnlyDictionary<int, SubServiceShiftConfig> configs,
        IReadOnlyDictionary<int, User> agents,
        IReadOnlyDictionary<int, double> historique,
        IReadOnlyDictionary<int, double>? chargeSamedi = null)
    {
        var poids = Poids(configs.Values.Where(c => !c.AppliesToSaturday));
        if (poids.Count < 2) return 0;

        double W(ShiftAssignment a) =>
            a.SubServiceShiftConfigId is int id && poids.TryGetValue(id, out var w) ? w : 0;

        // Charge : historique + semaine en cours (jours ouvrés travaillés).
        var charge = new Dictionary<int, double>();
        foreach (var a in semaine.Where(x => !x.IsSaturday && !x.IsOnLeave && !x.IsHoliday && x.SubServiceShiftConfigId != null))
            charge[a.UserId] = charge.GetValueOrDefault(a.UserId) + W(a);
        foreach (var (uid, h) in historique)
            charge[uid] = charge.GetValueOrDefault(uid) + h;
        if (chargeSamedi != null)
            foreach (var (uid, h) in chargeSamedi)
                charge[uid] = charge.GetValueOrDefault(uid) + h;

        // v92 : le samedi compte comme voisin du vendredi. Sans effet quand le samedi a ses propres
        // horaires ; quand il reprend ceux de la semaine, un échange ne met plus le vendredi sur le même
        // horaire que le samedi (même règle qu'à la génération du samedi).
        var parAgentJour = semaine
            .GroupBy(x => (x.UserId, x.AssignedDate))
            .ToDictionary(g => g.Key, g => g.First());
        var shiftsParMode = configs.Values
            .Where(c => !c.AppliesToSaturday)
            .GroupBy(c => c.ShiftModeProfileId ?? 0)
            .ToDictionary(g => g.Key, g => g.Count());

        int MaxMeme(int? modeId, int joursTravailles) =>
            ShiftDispersionSelector.EffectiveMaxSame(shiftsParMode.GetValueOrDefault(modeId ?? 0, configs.Count), joursTravailles);

        bool Respecte(int userId, DateOnly jour, int nouveauConfig, int? modeId)
        {
            // Pas deux jours de suite sur le même horaire.
            foreach (var voisin in new[] { jour.AddDays(-1), jour.AddDays(1) })
            {
                if (parAgentJour.TryGetValue((userId, voisin), out var v) && v.SubServiceShiftConfigId == nouveauConfig
                    && !v.IsOnLeave && !v.IsHoliday)
                    return false;
            }
            // Maximum d'un même horaire dans la semaine.
            var siens = semaine.Where(x => x.UserId == userId && !x.IsSaturday && !x.IsOnLeave && !x.IsHoliday
                                           && x.SubServiceShiftConfigId != null).ToList();
            var meme = siens.Count(x => x.AssignedDate != jour && x.SubServiceShiftConfigId == nouveauConfig) + 1;
            return meme <= MaxMeme(modeId, siens.Count);
        }

        bool PlateauOk(int userId, int configId) =>
            !(agents.TryGetValue(userId, out var u) && u.IsPlateauTraining
              && configs.TryGetValue(configId, out var c) && c.ShiftKind is ShiftKind.Opening or ShiftKind.Closing);

        var echanges = 0;
        var jours = aTraiter.Where(a => !Figee(a)).GroupBy(a => a.AssignedDate).OrderBy(g => g.Key).ToList();
        for (var passe = 0; passe < PassesMax; passe++)
        {
            var avant = echanges;
            foreach (var jour in jours)
            {
                var groupes = jour
                    .Where(a => !Figee(a))
                    .GroupBy(a => (Mode: a.ShiftModeProfileId ?? 0, Niveau: agents.TryGetValue(a.UserId, out var u) ? u.Level : 0));
                foreach (var groupe in groupes)
                {
                    // Le plus chargé sur l'horaire le plus tardif ↔ le moins chargé sur un horaire plus tôt.
                    var membres = groupe.OrderByDescending(a => charge.GetValueOrDefault(a.UserId)).ThenBy(a => a.UserId).ToList();
                    for (var i = 0; i < membres.Count; i++)
                    {
                        var x = membres[i];
                        ShiftAssignment? meilleur = null;
                        var meilleurGain = 0.0;
                        for (var j = membres.Count - 1; j > i; j--)
                        {
                            var y = membres[j];
                            var delta = W(x) - W(y);
                            if (delta <= 1e-9 || x.SubServiceShiftConfigId == y.SubServiceShiftConfigId) continue;
                            var ecart = charge.GetValueOrDefault(x.UserId) - charge.GetValueOrDefault(y.UserId);
                            if (ecart - delta <= 1e-9) continue; // l'échange doit réduire l'écart
                            var cx = x.SubServiceShiftConfigId!.Value;
                            var cy = y.SubServiceShiftConfigId!.Value;
                            if (!PlateauOk(y.UserId, cx) || !PlateauOk(x.UserId, cy)) continue;
                            if (!Respecte(x.UserId, x.AssignedDate, cy, x.ShiftModeProfileId)
                                || !Respecte(y.UserId, y.AssignedDate, cx, y.ShiftModeProfileId)) continue;
                            var gain = delta * (ecart - delta);
                            if (gain > meilleurGain)
                            {
                                meilleurGain = gain;
                                meilleur = y;
                            }
                        }
                        if (meilleur is null) continue;
                        var dx = W(x) - W(meilleur);
                        (x.SubServiceShiftConfigId, meilleur.SubServiceShiftConfigId) = (meilleur.SubServiceShiftConfigId, x.SubServiceShiftConfigId);
                        charge[x.UserId] = charge.GetValueOrDefault(x.UserId) - dx;
                        charge[meilleur.UserId] = charge.GetValueOrDefault(meilleur.UserId) + dx;
                        echanges++;
                    }
                }
            }
            if (echanges == avant) break;
        }
        return echanges;
    }

    /// <summary>
    /// v92 — Horaires de « fin de service » d'un ensemble d'horaires (un mode, ou le samedi) : ceux
    /// typés « Fermeture » s'il y en a ; sinon le ou les horaires qui finissent le plus tard, à condition
    /// qu'ils finissent après les autres. Ensemble vide si tous les horaires finissent à la même heure.
    /// </summary>
    public static HashSet<int> HorairesDeFin(IEnumerable<SubServiceShiftConfig> configs)
    {
        var liste = configs.ToList();
        var fermetures = liste.Where(c => c.ShiftKind == ShiftKind.Closing).Select(c => c.Id).ToHashSet();
        if (fermetures.Count > 0 || liste.Count < 2) return fermetures;
        var finMax = liste.Max(FinMinutes);
        var plusTard = liste.Where(c => Math.Abs(FinMinutes(c) - finMax) < 0.5).Select(c => c.Id).ToHashSet();
        return plusTard.Count < liste.Count ? plusTard : new HashSet<int>();
    }

    /// <summary>
    /// v92 — Répartit les fins de service de la semaine entre agents.
    /// <para>
    /// L'équilibrage par heures (ci-dessus) compense une fin tardive par une arrivée matinale : un agent
    /// avec deux fermetures et deux ouvertures paraît « équilibré », alors qu'il vit trois fins de service
    /// s'il ferme aussi le samedi. Ici on compte les fins de service de la semaine, samedi compris : tant
    /// qu'un agent en a au moins deux de plus qu'un collègue du même mode et du même niveau, ils échangent
    /// leurs horaires d'un jour (ou, si la règle des jours qui se suivent l'empêche, de deux jours qui se
    /// suivent) pour qu'il lui cède une fermeture. Mêmes garde-fous que l'équilibrage : quotas et niveaux
    /// de chaque jour inchangés, pas deux jours de suite sur le même horaire, pas plus que le maximum d'un
    /// même horaire, aucune journée figée, jamais d'ouverture / fermeture pour un agent en formation
    /// plateau. Chaque échange réduit l'écart (somme des carrés), ce qui garantit l'arrêt.
    /// </para>
    /// <paramref name="finsSamedi"/> : nombre de fins de service du samedi de la semaine, par agent.
    /// Retourne le nombre d'échanges.
    /// </summary>
    public static int LisserFinsDeService(
        IReadOnlyList<ShiftAssignment> aTraiter,
        IReadOnlyList<ShiftAssignment> semaine,
        IReadOnlyDictionary<int, SubServiceShiftConfig> configs,
        IReadOnlyDictionary<int, User> agents,
        IReadOnlyDictionary<int, int>? finsSamedi = null)
    {
        var jourOuvre = configs.Values.Where(c => !c.AppliesToSaturday).ToList();
        var fins = HorairesDeFin(jourOuvre);
        if (fins.Count == 0 || fins.Count == jourOuvre.Count) return 0;
        var poids = Poids(jourOuvre);
        double W(int? id) => id is int i && poids.TryGetValue(i, out var w) ? w : 0;
        bool EstFin(ShiftAssignment a) => a.SubServiceShiftConfigId is int id && fins.Contains(id);

        bool Travaille(ShiftAssignment x) =>
            !x.IsSaturday && !x.IsOnLeave && !x.IsHoliday && x.SubServiceShiftConfigId != null;

        var nbFins = new Dictionary<int, int>();
        foreach (var a in semaine.Where(x => Travaille(x) && EstFin(x)))
            nbFins[a.UserId] = nbFins.GetValueOrDefault(a.UserId) + 1;
        if (finsSamedi != null)
            foreach (var (uid, n) in finsSamedi)
                nbFins[uid] = nbFins.GetValueOrDefault(uid) + n;
        double Tardif(int userId) => semaine.Where(x => x.UserId == userId && Travaille(x)).Sum(x => W(x.SubServiceShiftConfigId));

        var parAgentJour = semaine
            .GroupBy(x => (x.UserId, x.AssignedDate))
            .ToDictionary(g => g.Key, g => g.First());
        var shiftsParMode = jourOuvre
            .GroupBy(c => c.ShiftModeProfileId ?? 0)
            .ToDictionary(g => g.Key, g => g.Count());

        // Règles vérifiées sur une journée modifiée (après l'échange) : voisins et maximum d'un horaire.
        bool Valide(ShiftAssignment a)
        {
            var cfg = a.SubServiceShiftConfigId!.Value;
            foreach (var voisin in new[] { a.AssignedDate.AddDays(-1), a.AssignedDate.AddDays(1) })
            {
                if (parAgentJour.TryGetValue((a.UserId, voisin), out var v) && v.SubServiceShiftConfigId == cfg
                    && !v.IsOnLeave && !v.IsHoliday)
                    return false;
            }
            var siens = semaine.Where(x => x.UserId == a.UserId && Travaille(x)).ToList();
            var meme = siens.Count(x => x.SubServiceShiftConfigId == cfg);
            var horairesDuMode = shiftsParMode.TryGetValue(a.ShiftModeProfileId ?? 0, out var n) ? n : jourOuvre.Count;
            if (meme > ShiftDispersionSelector.EffectiveMaxSame(horairesDuMode, siens.Count))
                return false;
            return !(agents.TryGetValue(a.UserId, out var u) && u.IsPlateauTraining
                     && configs.TryGetValue(cfg, out var c) && c.ShiftKind is ShiftKind.Opening or ShiftKind.Closing);
        }

        bool Modifiable(ShiftAssignment? a) =>
            a is not null && !Figee(a) && a.SubServiceShiftConfigId is int id && configs.ContainsKey(id);
        var modifiables = aTraiter.Where(Modifiable).ToHashSet();

        // Échange les horaires de x et y sur les journées données ; annule si une règle n'est plus tenue.
        bool Echanger(IReadOnlyList<(ShiftAssignment X, ShiftAssignment Y)> paires)
        {
            foreach (var (x, y) in paires)
                (x.SubServiceShiftConfigId, y.SubServiceShiftConfigId) = (y.SubServiceShiftConfigId, x.SubServiceShiftConfigId);
            if (paires.All(p => Valide(p.X) && Valide(p.Y))) return true;
            foreach (var (x, y) in paires)
                (x.SubServiceShiftConfigId, y.SubServiceShiftConfigId) = (y.SubServiceShiftConfigId, x.SubServiceShiftConfigId);
            return false;
        }

        int Cedees(IEnumerable<(ShiftAssignment X, ShiftAssignment Y)> paires) =>
            paires.Sum(p => (EstFin(p.X) ? 1 : 0) - (EstFin(p.Y) ? 1 : 0));

        var echanges = 0;
        for (var passe = 0; passe < PassesMax; passe++)
        {
            var avant = echanges;
            var candidats = modifiables.Where(EstFin)
                .OrderByDescending(a => nbFins.GetValueOrDefault(a.UserId))
                .ThenByDescending(a => Tardif(a.UserId))
                .ThenBy(a => a.AssignedDate).ThenBy(a => a.UserId)
                .ToList();
            foreach (var x in candidats)
            {
                if (!EstFin(x)) continue;
                var nx = nbFins.GetValueOrDefault(x.UserId);
                var niveau = agents.TryGetValue(x.UserId, out var ux) ? ux.Level : 0;
                var partenaires = modifiables
                    .Where(y => y.AssignedDate == x.AssignedDate && y.UserId != x.UserId && !EstFin(y)
                                && (y.ShiftModeProfileId ?? 0) == (x.ShiftModeProfileId ?? 0)
                                && (agents.TryGetValue(y.UserId, out var uy) ? uy.Level : 0) == niveau
                                && nx - nbFins.GetValueOrDefault(y.UserId) >= 2)
                    .OrderBy(y => nbFins.GetValueOrDefault(y.UserId))
                    .ThenBy(y => Tardif(y.UserId))
                    .ThenBy(y => y.UserId)
                    .ToList();
                foreach (var y in partenaires)
                {
                    var ecart = nx - nbFins.GetValueOrDefault(y.UserId);
                    List<(ShiftAssignment, ShiftAssignment)>? retenu = null;
                    if (Echanger([(x, y)]))
                        retenu = [(x, y)];
                    else
                    {
                        // La règle des jours qui se suivent bloque : échanger aussi la veille ou le lendemain.
                        foreach (var autre in new[] { x.AssignedDate.AddDays(-1), x.AssignedDate.AddDays(1) })
                        {
                            parAgentJour.TryGetValue((x.UserId, autre), out var x2);
                            parAgentJour.TryGetValue((y.UserId, autre), out var y2);
                            if (x2 is null || y2 is null || !modifiables.Contains(x2) || !modifiables.Contains(y2)) continue;
                            if (x2.SubServiceShiftConfigId == y2.SubServiceShiftConfigId) continue;
                            var paires = new List<(ShiftAssignment, ShiftAssignment)> { (x, y), (x2, y2) };
                            var t = Cedees(paires);
                            if (t < 1 || t >= ecart) continue; // doit réduire l'écart
                            if (Echanger(paires)) { retenu = paires; break; }
                        }
                    }
                    if (retenu is null) continue;
                    var cedees = retenu.Sum(p => (EstFin(p.Item2) ? 1 : 0) - (EstFin(p.Item1) ? 1 : 0));
                    nbFins[x.UserId] = nx - cedees;
                    nbFins[y.UserId] = nbFins.GetValueOrDefault(y.UserId) + cedees;
                    echanges++;
                    break;
                }
            }
            if (echanges == avant) break;
        }
        return echanges;
    }
}
