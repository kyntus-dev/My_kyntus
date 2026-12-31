using Planning.Application.Pointage;
using Planning.Domain.Entities;

namespace Planning.Infrastructure.Services.Encadrement;

/// <summary>
/// v100 — Génération d'une semaine de planning managérial (lundi → samedi), avec les règles du
/// planning des agents (v103 : rotation au jour le jour, comme les agents — la rotation hebdomadaire
/// essayée en v101 / v102 est retirée) :
/// <list type="bullet">
/// <item><b>Jour férié</b> : personne ne travaille.</item>
/// <item><b>Congé validé</b> : la personne est en congé.</item>
/// <item><b>Samedi</b> : seuls les membres du groupe de la semaine travaillent (un samedi sur deux,
/// alternance continue G1 / G2 de la v92) ; les autres sont au repos.</item>
/// <item><b>Minimum par horaire</b> : chaque horaire reçoit d'abord son minimum (fin de service, puis
/// ouverture, puis les autres), le reste est réparti au plus égal.</item>
/// <item><b>Rotation</b> : la fin de service et l'ouverture vont à qui les a eues le moins (semaine en
/// cours et semaines précédentes) ; jamais deux jours de suite sur le même horaire quand c'est évitable ;
/// pas plus de N fois le même horaire dans la semaine. Une passe de réparation échange deux personnes
/// du même jour quand le remplissage glouton laisse quelqu'un sur l'horaire de la veille.</item>
/// <item><b>Cases corrigées à la main</b> : conservées telles quelles, et comptées dans les minimums.</item>
/// <item><b>Horaire fixe</b> (v116, superviseurs) : la personne tient son horaire chaque jour travaillé, hors
/// rotation ; elle compte dans les minimums. Fériés, congés et samedis de l'autre groupe s'appliquent.</item>
/// </list>
/// Fonction pure et déterministe : mêmes entrées, même planning.
/// </summary>
public static class GenerateurEncadrement
{
    public sealed record Horaire(int Id, TimeOnly Debut, TimeOnly Fin, int MinSemaine, int MinSamedi, int Ordre, string? Activite = null);

    /// <summary>v116 — <see cref="HoraireFixe"/> : horaire tenu chaque jour travaillé, sans rotation (superviseurs).</summary>
    public sealed record Membre(int UserId, int GroupeSamedi, int? HoraireFixe = null, string ModeSamedi = EncadrementSamedi.Groupe,
        // v204 : activité tenue dans le planning (vide : horaires communs).
        string? Activite = null);

    /// <summary>Case corrigée à la main, conservée par la génération.</summary>
    public sealed record CaseFigee(int UserId, DateOnly Jour, int? HoraireId, string Statut);

    /// <summary>
    /// Ouvertures et fins de service des semaines précédentes, pour équilibrer dans la durée.
    /// <see cref="HorairePrecedent"/> (v101) : horaire principal de la dernière semaine, affiché seulement.
    /// </summary>
    public sealed record Historique(int UserId, int Ouvertures, int FinsDeService, int? HorairePrecedent = null);

    public sealed record Case(int UserId, DateOnly Jour, int? HoraireId, string Statut, bool Manuel);

    /// <summary>Minimum non atteint (trop peu de personnes disponibles ce jour-là).</summary>
    public sealed record Alerte(DateOnly Jour, int HoraireId, int Minimum, int Effectif);

    public sealed record Resultat(IReadOnlyList<Case> Cases, IReadOnlyList<Alerte> Alertes, int? OuvertureId, int? FinDeServiceId);

    /// <summary>Les six jours planifiés : du lundi au samedi.</summary>
    public static IReadOnlyList<DateOnly> Jours(DateOnly lundi) => Enumerable.Range(0, 6).Select(lundi.AddDays).ToList();

    /// <summary>Horaire d'ouverture (début le plus tôt) et de fin de service (fin la plus tardive).</summary>
    public static (int? Ouverture, int? FinDeService) Extremes(IReadOnlyList<Horaire> horaires)
    {
        if (horaires.Count < 2) return (null, null);
        var tri = horaires.OrderBy(h => h.Ordre).ThenBy(h => h.Id).ToList();
        int? ouverture = tri.Select(h => h.Debut).Distinct().Count() > 1
            ? tri.OrderBy(h => h.Debut).First().Id
            : null;
        int? fin = tri.Select(h => h.Fin).Distinct().Count() > 1
            ? tri.OrderByDescending(h => h.Fin).First().Id
            : null;
        return (ouverture, fin);
    }

    /// <summary>v204 — Clé d'une activité (sans tenir compte des majuscules ni des espaces autour) ; vide : commun.</summary>
    public static string CleActivite(string? activite) => (activite ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>v204 — Ouvertures et fins de service, activité par activité (sans activité : comme avant).</summary>
    public static (HashSet<int> Ouvertures, HashSet<int> FinsDeService) ExtremesParActivite(IReadOnlyList<Horaire> horaires)
    {
        var ouvertures = new HashSet<int>();
        var fins = new HashSet<int>();
        foreach (var g in horaires.GroupBy(h => CleActivite(h.Activite)))
        {
            var (o, f) = Extremes(g.ToList());
            if (o is int ouv) ouvertures.Add(ouv);
            if (f is int fin) fins.Add(fin);
        }
        return (ouvertures, fins);
    }

    /// <summary>
    /// v204 — Génération par activité : chaque personne tourne sur les horaires de son activité, avec les minimums
    /// de cette activité. Un horaire fixe place la personne dans l'activité de cet horaire. Une case corrigée à la
    /// main sur l'horaire d'une autre activité y est comptée. Aucune activité : <see cref="Generer"/>, inchangé.
    /// v211 : une personne sans activité reconnue, quand tous les horaires en ont une, tourne sur toutes les heures du
    /// planning, en renfort (elle ne sert pas à tenir un minimum) : jamais « présent » sans horaire.
    /// </summary>
    public static Resultat GenererParActivite(
        DateOnly lundi,
        IReadOnlyList<Membre> membres,
        IReadOnlyList<Horaire> horaires,
        IReadOnlySet<(int UserId, DateOnly Jour)> conges,
        IReadOnlyList<CaseFigee> figees,
        IReadOnlyList<Historique> historique,
        int? tourSamediUserId = null)
    {
        if (horaires.All(h => CleActivite(h.Activite).Length == 0))
            return Generer(lundi, membres, horaires, conges, figees, historique, tourSamediUserId);

        var activiteDe = horaires.ToDictionary(h => h.Id, h => CleActivite(h.Activite));
        string Groupe(Membre m) => m.HoraireFixe is int f && activiteDe.TryGetValue(f, out var a) ? a : CleActivite(m.Activite);

        var cases = new List<Case>();
        var alertes = new List<Alerte>();
        foreach (var cle in activiteDe.Values.Concat(membres.Select(Groupe)).Distinct().ToList())
        {
            var gens = membres.Where(m => Groupe(m) == cle).ToList();
            var ids = gens.Select(m => m.UserId).ToHashSet();
            var siens = horaires.Where(h => CleActivite(h.Activite) == cle).ToList();
            // Personnes d'une autre activité placées à la main sur un horaire d'ici : comptées dans l'effectif.
            var renforts = figees
                .Where(f => !ids.Contains(f.UserId) && f.Statut == EncadrementStatuts.Travail && f.HoraireId is int h
                            && activiteDe.TryGetValue(h, out var a) && a == cle)
                .GroupBy(f => (f.Jour, f.HoraireId!.Value))
                .ToDictionary(g => g.Key, g => g.Select(x => x.UserId).Distinct().Count());
            var r = Generer(lundi, gens, siens, conges, figees.Where(f => ids.Contains(f.UserId)).ToList(), historique, tourSamediUserId, renforts);
            cases.AddRange(r.Cases);
            alertes.AddRange(r.Alertes);
        }

        // v211 — Personnes dont l'activité n'est pas reconnue : une heure différente chaque jour, décalée d'une personne et
        // d'une semaine à l'autre.
        var heures = horaires.OrderBy(h => h.Debut).ThenBy(h => h.Fin).ThenBy(h => h.Ordre).ThenBy(h => h.Id).DistinctBy(h => (h.Debut, h.Fin)).ToList();
        var renfort = membres.Where(m => !activiteDe.ContainsValue(Groupe(m))).Select(m => m.UserId).OrderBy(u => u).ToList();
        cases = cases.Select(c => c is { Manuel: false, HoraireId: null, Statut: EncadrementStatuts.Travail } && renfort.IndexOf(c.UserId) is >= 0 and var rang
            ? c with { HoraireId = heures[(rang + NumeroSemaine(lundi) + c.Jour.DayNumber - lundi.DayNumber) % heures.Count].Id }
            : c).ToList();

        // Une case manuelle garde son horaire, même s'il est d'une autre activité.
        var aLaMain = figees.Where(f => f.Statut == EncadrementStatuts.Travail && f.HoraireId is int h && activiteDe.ContainsKey(h))
            .GroupBy(f => (f.UserId, f.Jour)).ToDictionary(g => g.Key, g => g.Last().HoraireId);
        return new Resultat(
            cases.Select(c => c.Manuel && aLaMain.TryGetValue((c.UserId, c.Jour), out var h) ? c with { HoraireId = h } : c)
                .OrderBy(c => c.UserId).ThenBy(c => c.Jour).ToList(),
            alertes.OrderBy(a => a.Jour).ToList(),
            null,
            null);
    }

    public static Resultat Generer(
        DateOnly lundi,
        IReadOnlyList<Membre> membres,
        IReadOnlyList<Horaire> horaires,
        IReadOnlySet<(int UserId, DateOnly Jour)> conges,
        IReadOnlyList<CaseFigee> figees,
        IReadOnlyList<Historique> historique,
        int? tourSamediUserId = null,
        // v204 : personnes d'une autre activité déjà placées à la main (par jour et par horaire).
        IReadOnlyDictionary<(DateOnly Jour, int HoraireId), int>? renforts = null)
    {
        var jours = Jours(lundi);
        var tous = membres.OrderBy(m => m.UserId).ToList();
        var actifs = horaires.OrderBy(h => h.Ordre).ThenBy(h => h.Id).ToList();
        var (ouverture, finDeService) = Extremes(actifs);
        var figeesParCle = figees
            .Where(f => EncadrementStatuts.EstValide(f.Statut))
            .GroupBy(f => (f.UserId, f.Jour))
            .ToDictionary(g => g.Key, g => g.Last());
        var hist = historique.GroupBy(h => h.UserId).ToDictionary(g => g.Key, g => g.Last());

        // Plafond d'un même horaire dans la semaine (règle souple : on la dépasse plutôt que de laisser
        // un horaire sans personne).
        var maxMeme = actifs.Count == 0 ? int.MaxValue : Math.Max(2, (int)Math.Ceiling(6.0 / actifs.Count) + 1);

        var compte = new Dictionary<(int UserId, int HoraireId), int>();
        var ouvertures = new Dictionary<int, int>();
        var fins = new Dictionary<int, int>();
        var veille = new Dictionary<int, int?>();
        var cases = new List<Case>();
        var alertes = new List<Alerte>();

        foreach (var jour in jours)
        {
            var samedi = jour.DayOfWeek == DayOfWeek.Saturday;
            var groupeDuJour = samedi ? AlternanceSamedi.GroupePourSemaine(jour) : 0;
            var ferie = JoursFeries.Nom(jour) is not null;
            var aujourdhui = new Dictionary<int, int?>();
            var effectif = actifs.ToDictionary(h => h.Id, h => renforts?.GetValueOrDefault((jour, h.Id)) ?? 0);
            var disponibles = new List<int>();

            foreach (var m in tous)
            {
                if (figeesParCle.TryGetValue((m.UserId, jour), out var f))
                {
                    var horaire = f.Statut == EncadrementStatuts.Travail && f.HoraireId is { } hid && effectif.ContainsKey(hid) ? hid : (int?)null;
                    cases.Add(new Case(m.UserId, jour, horaire, f.Statut, true));
                    if (horaire is { } h) { effectif[h]++; Compter(m.UserId, h); }
                    aujourdhui[m.UserId] = horaire;
                    continue;
                }

                if (ferie)
                    cases.Add(new Case(m.UserId, jour, null, EncadrementStatuts.Ferie, false));
                // v179 : un samedi où le membre ne travaille pas reste « Repos », même en congé (le congé n'y est
                // pas compté) ; un samedi travaillé passe en congé.
                else if (conges.Contains((m.UserId, jour)) && !(samedi && !TravailleLeSamedi(m, groupeDuJour, tourSamediUserId)))
                    cases.Add(new Case(m.UserId, jour, null, EncadrementStatuts.Conge, false));
                else if (samedi && !TravailleLeSamedi(m, groupeDuJour, tourSamediUserId))
                    cases.Add(new Case(m.UserId, jour, null, EncadrementStatuts.Repos, false));
                else if (actifs.Count == 0)
                    cases.Add(new Case(m.UserId, jour, null, EncadrementStatuts.Travail, false));
                else if (m.HoraireFixe is { } fixe && effectif.ContainsKey(fixe))
                {
                    cases.Add(new Case(m.UserId, jour, fixe, EncadrementStatuts.Travail, false));
                    effectif[fixe]++;
                    Compter(m.UserId, fixe);
                    aujourdhui[m.UserId] = fixe;
                    continue;
                }
                else
                {
                    disponibles.Add(m.UserId);
                    continue;
                }
                aujourdhui[m.UserId] = null;
            }

            if (ferie || actifs.Count == 0)
            {
                foreach (var (k, v) in aujourdhui) veille[k] = v;
                continue;
            }

            // 1. Places à pourvoir par horaire : minimums d'abord (fin de service, ouverture, puis les autres),
            //    puis répartition au plus égal.
            int Min(Horaire h) => samedi ? h.MinSamedi : h.MinSemaine;
            var priorite = actifs
                .OrderBy(h => h.Id == finDeService ? 0 : h.Id == ouverture ? 1 : 2)
                .ThenBy(h => h.Ordre).ThenBy(h => h.Id)
                .ToList();
            var places = actifs.ToDictionary(h => h.Id, _ => 0);
            var reste = disponibles.Count;
            var avance = true;
            while (reste > 0 && avance)
            {
                avance = false;
                foreach (var h in priorite)
                {
                    if (reste == 0) break;
                    if (effectif[h.Id] + places[h.Id] < Min(h)) { places[h.Id]++; reste--; avance = true; }
                }
            }
            while (reste > 0)
            {
                var cible = actifs.OrderBy(h => effectif[h.Id] + places[h.Id]).ThenBy(h => h.Ordre).ThenBy(h => h.Id).First();
                places[cible.Id]++;
                reste--;
            }

            // 2. Qui va où : fin de service, puis ouverture, puis les autres horaires.
            var libres = disponibles.ToList();
            var affecte = new Dictionary<int, int>();
            foreach (var h in priorite)
            {
                for (var n = 0; n < places[h.Id] && libres.Count > 0; n++)
                {
                    var choisi = libres
                        .OrderBy(u => veille.GetValueOrDefault(u) == h.Id ? 1 : 0)
                        .ThenBy(u => compte.GetValueOrDefault((u, h.Id)) >= maxMeme ? 1 : 0)
                        .ThenBy(u => h.Id == finDeService
                            ? fins.GetValueOrDefault(u) + (hist.TryGetValue(u, out var a) ? a.FinsDeService : 0)
                            : h.Id == ouverture
                                ? ouvertures.GetValueOrDefault(u) + (hist.TryGetValue(u, out var b) ? b.Ouvertures : 0)
                                : compte.GetValueOrDefault((u, h.Id)))
                        .ThenBy(u => compte.GetValueOrDefault((u, h.Id)))
                        .ThenBy(u => u)
                        .First();
                    libres.Remove(choisi);
                    affecte[choisi] = h.Id;
                }
            }

            // 3. Réparation : les derniers horaires remplis n'offrent plus de choix ; si quelqu'un retrouve
            //    l'horaire de la veille, on l'échange avec une personne du même jour quand l'échange ne crée
            //    de répétition pour aucun des deux. Un échange ne change aucun effectif : minimums tenus.
            foreach (var u in affecte.Keys.OrderBy(x => x).ToList())
            {
                var h = affecte[u];
                if (veille.GetValueOrDefault(u) != h) continue;
                var partenaire = affecte.Keys
                    .Where(v => v != u
                        && affecte[v] != h
                        && veille.GetValueOrDefault(v) != h
                        && veille.GetValueOrDefault(u) != affecte[v])
                    .OrderBy(v => v)
                    .Select(v => (int?)v)
                    .FirstOrDefault();
                if (partenaire is not { } p) continue;
                (affecte[u], affecte[p]) = (affecte[p], affecte[u]);
            }

            foreach (var (u, h) in affecte.OrderBy(x => x.Key))
            {
                cases.Add(new Case(u, jour, h, EncadrementStatuts.Travail, false));
                effectif[h]++;
                Compter(u, h);
                aujourdhui[u] = h;
            }

            foreach (var h in actifs.Where(h => effectif[h.Id] < Min(h)))
                alertes.Add(new Alerte(jour, h.Id, Min(h), effectif[h.Id]));
            foreach (var (k, v) in aujourdhui) veille[k] = v;
        }

        return new Resultat(
            cases.OrderBy(c => c.UserId).ThenBy(c => c.Jour).ToList(),
            alertes,
            ouverture,
            finDeService);

        void Compter(int userId, int horaireId)
        {
            compte[(userId, horaireId)] = compte.GetValueOrDefault((userId, horaireId)) + 1;
            if (horaireId == finDeService) fins[userId] = fins.GetValueOrDefault(userId) + 1;
            if (horaireId == ouverture) ouvertures[userId] = ouvertures.GetValueOrDefault(userId) + 1;
        }
    }

    /// <summary>
    /// v147 — Le membre travaille-t-il ce samedi ? Groupe : un samedi sur deux (G1 / G2) ; Tous ; Jamais ;
    /// À tour de rôle : seulement si c'est son tour (<paramref name="tourSamediUserId"/>).
    /// </summary>
    public static bool TravailleLeSamedi(Membre m, int groupeDuJour, int? tourSamediUserId) =>
        EncadrementSamedi.Normaliser(m.ModeSamedi) switch
        {
            EncadrementSamedi.Tous => true,
            EncadrementSamedi.Jamais => false,
            EncadrementSamedi.TourDeRole => tourSamediUserId == m.UserId,
            _ => m.GroupeSamedi == groupeDuJour,
        };

    /// <summary>Numéro de la semaine (continu, lundi à lundi) : sert aux tours de rôle et à l'alternance.</summary>
    public static int NumeroSemaine(DateOnly lundi) => (int)Math.Floor(lundi.DayNumber / 7.0);

    /// <summary>
    /// v147 — Personne de garde ce samedi parmi les membres « à tour de rôle » (tous plannings confondus) :
    /// une par samedi, chacun son tour dans l'ordre des identifiants ; la liste vide donne null.
    /// </summary>
    public static int? TourDuSamedi(IEnumerable<int> candidats, DateOnly lundi)
    {
        var liste = candidats.Distinct().OrderBy(x => x).ToList();
        if (liste.Count == 0) return null;
        var n = NumeroSemaine(lundi) % liste.Count;
        return liste[n < 0 ? n + liste.Count : n];
    }

    /// <summary>
    /// v147 — Horaires fixes de la semaine avec l'alternance : deux membres liés (« alterne avec ») qui ont chacun
    /// un horaire fixe échangent leurs horaires une semaine sur deux. Un lien vers une personne absente du
    /// planning, ou sans horaire fixe, est ignoré.
    /// </summary>
    public static Dictionary<int, int?> HorairesFixesDeLaSemaine(
        IReadOnlyList<(int UserId, int? HoraireFixe, int? AlterneAvec)> membres, DateOnly lundi)
    {
        var res = membres.ToDictionary(m => m.UserId, m => m.HoraireFixe);
        if (NumeroSemaine(lundi) % 2 == 0) return res;
        var faits = new HashSet<int>();
        foreach (var m in membres.OrderBy(x => x.UserId))
        {
            if (m.AlterneAvec is not int p || p == m.UserId || faits.Contains(m.UserId) || faits.Contains(p)) continue;
            if (!res.TryGetValue(p, out var hp) || hp is null || m.HoraireFixe is null) continue;
            res[m.UserId] = hp;
            res[p] = m.HoraireFixe;
            faits.Add(m.UserId);
            faits.Add(p);
        }
        return res;
    }

    /// <summary>
    /// Groupe du samedi à donner à un nouveau membre : celui qui compte le moins de membres
    /// (à égalité, G1), pour garder les deux samedis équilibrés.
    /// </summary>
    public static int GroupePourNouveau(IEnumerable<int> groupesExistants)
    {
        var g = groupesExistants.ToList();
        return g.Count(x => x == 2) < g.Count(x => x == 1) ? 2 : 1;
    }
}
