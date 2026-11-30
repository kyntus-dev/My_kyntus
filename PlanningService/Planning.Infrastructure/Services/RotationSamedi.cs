using Planning.Domain.Entities;
using Planning.Domain.Enums;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v92 — Rotation équitable des horaires du samedi.
/// <para>
/// Avant, l'horaire du samedi d'un agent venait de « (rang de l'agent + numéro de semaine) modulo le
/// nombre d'horaires du samedi ». Or un agent à temps plein travaille un samedi sur deux : le numéro de
/// semaine avance de 2 entre deux de ses samedis. Avec deux horaires le samedi (ouverture / fermeture),
/// le résultat ne changeait donc jamais : le même agent avait la fin de service du samedi à chaque fois
/// (plainte « j'ai une fin de service le samedi chaque mois »).
/// </para>
/// <para>
/// Après la génération, les horaires du samedi sont échangés deux à deux entre agents qui travaillent
/// ce samedi, dans le même mode et au même niveau : celui qui a cumulé le plus de fins tardives le
/// samedi (26 semaines d'historique) cède son horaire tardif à celui qui en a eu le moins ; à égalité,
/// celui qui avait l'horaire tardif la dernière fois passe sur l'horaire plus tôt. Un échange ne change
/// ni les quotas par horaire, ni l'équilibre des niveaux. Il ne touche jamais une journée corrigée à la
/// main, une demande exceptionnelle, un renfort, un switch de mode, une demi-journée débutant, un congé
/// ou un férié, ni un agent en formation plateau sur une ouverture / fermeture.
/// </para>
/// </summary>
public static class RotationSamedi
{
    private const int PassesMax = 12;

    /// <summary>Poids du dernier samedi travaillé : départage deux agents à égalité d'historique.</summary>
    public const double PoidsDernierSamedi = 0.01;

    /// <summary>Samedi qu'aucun échange ne doit toucher.</summary>
    public static bool Figee(ShiftAssignment a) =>
        !a.IsSaturday || a.IsManagerOverride || a.IsExceptionalRequest || a.IsModeOverride || a.IsReinforcement
        || a.IsHalfDaySaturday || a.IsOnLeave || a.IsHoliday || a.SubServiceShiftConfigId is null;

    /// <summary>
    /// Équilibre les horaires des samedis <paramref name="aTraiter"/> (samedi régénéré).
    /// <paramref name="semaine"/> : toutes les journées de la semaine, pour les règles qui concernent le
    /// vendredi quand le samedi reprend les horaires de la semaine ;
    /// <paramref name="historique"/> : charge passée de chaque agent le samedi (heures de fin tardive) ;
    /// <paramref name="dernier"/> : poids de son dernier samedi travaillé. Retourne le nombre d'échanges.
    /// </summary>
    public static int Equilibrer(
        IReadOnlyList<ShiftAssignment> aTraiter,
        IReadOnlyList<ShiftAssignment> semaine,
        IReadOnlyDictionary<int, SubServiceShiftConfig> configsSamedi,
        IReadOnlyDictionary<int, User> agents,
        IReadOnlyDictionary<int, double> historique,
        IReadOnlyDictionary<int, double>? dernier = null)
    {
        var poids = RotationFinJournee.Poids(configsSamedi.Values);
        if (poids.Count < 2) return 0;

        double W(ShiftAssignment a) =>
            a.SubServiceShiftConfigId is int id && poids.TryGetValue(id, out var w) ? w : 0;

        var charge = new Dictionary<int, double>();
        foreach (var a in aTraiter.Where(x => !Figee(x)))
            charge[a.UserId] = historique.GetValueOrDefault(a.UserId)
                               + PoidsDernierSamedi * (dernier?.GetValueOrDefault(a.UserId) ?? 0)
                               + W(a);

        // Quand le samedi reprend les horaires de la semaine (pas d'horaire dédié au samedi), les mêmes
        // règles qu'à la génération s'appliquent : pas le même horaire que le vendredi, et pas plus que
        // le maximum d'un même horaire dans la semaine.
        var vendrediParAgent = semaine
            .Where(x => x.AssignedDate.DayOfWeek == System.DayOfWeek.Friday && !x.IsSaturday && !x.IsOnLeave && !x.IsHoliday && x.SubServiceShiftConfigId != null)
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.First().SubServiceShiftConfigId!.Value);
        var maxMeme = ShiftDispersionSelector.EffectiveMaxSame(configsSamedi.Count, 0);

        bool Respecte(int userId, int nouveauConfig)
        {
            if (!configsSamedi.TryGetValue(nouveauConfig, out var c) || c.AppliesToSaturday)
                return true; // horaires propres au samedi : aucune règle avec la semaine
            if (vendrediParAgent.TryGetValue(userId, out var vendredi) && vendredi == nouveauConfig)
                return false;
            var dejaCetteSemaine = semaine.Count(x => x.UserId == userId && !x.IsSaturday && !x.IsOnLeave
                                                      && !x.IsHoliday && x.SubServiceShiftConfigId == nouveauConfig);
            return dejaCetteSemaine + 1 <= maxMeme;
        }

        bool PlateauOk(int userId, int configId) =>
            !(agents.TryGetValue(userId, out var u) && u.IsPlateauTraining
              && configsSamedi.TryGetValue(configId, out var c) && c.ShiftKind is ShiftKind.Opening or ShiftKind.Closing);

        var echanges = 0;
        var groupes = aTraiter
            .Where(a => !Figee(a) && a.SubServiceShiftConfigId is int id && configsSamedi.ContainsKey(id))
            .GroupBy(a => (Mode: a.ShiftModeProfileId ?? 0, Niveau: agents.TryGetValue(a.UserId, out var u) ? u.Level : 0))
            .Select(g => g.ToList())
            .ToList();
        for (var passe = 0; passe < PassesMax; passe++)
        {
            var avant = echanges;
            foreach (var groupe in groupes)
            {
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
                        if (!Respecte(x.UserId, cy) || !Respecte(y.UserId, cx)) continue;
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
            if (echanges == avant) break;
        }
        return echanges;
    }

    /// <summary>
    /// Charge passée le samedi à partir des samedis travaillés (plus anciens d'abord) : somme des écarts
    /// entre l'heure de fin de chaque samedi et l'heure de fin moyenne des horaires de ce samedi-là, et
    /// écart du dernier samedi (pour départager). Une demi-journée débutant n'est pas comptée.
    /// </summary>
    public static (Dictionary<int, double> Historique, Dictionary<int, double> Dernier) Charges(
        IEnumerable<SamediPasse> samedis)
    {
        var historique = new Dictionary<int, double>();
        var dernier = new Dictionary<int, double>();
        foreach (var samedi in samedis.GroupBy(s => (s.WeeklyPlanningId, s.Date)).OrderBy(g => g.Key.Date))
        {
            var fins = samedi.Select(s => s.FinMinutes).Distinct().ToList();
            if (fins.Count == 0) continue;
            var moyenne = fins.Average();
            foreach (var s in samedi)
            {
                var ecart = (s.FinMinutes - moyenne) / 60.0;
                historique[s.UserId] = historique.GetValueOrDefault(s.UserId) + ecart;
                dernier[s.UserId] = ecart;
            }
        }
        return (historique, dernier);
    }

    /// <summary>Un samedi travaillé, pour l'historique.</summary>
    public sealed record SamediPasse(int UserId, int WeeklyPlanningId, DateOnly Date, double FinMinutes);
}
