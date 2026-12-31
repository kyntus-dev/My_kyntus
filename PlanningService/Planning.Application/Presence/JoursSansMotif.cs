namespace Planning.Application.Presence;

/// <summary>
/// v213 — Jours passés restés vides alors que la personne devait travailler : ni pointage, ni motif. Ils sont signalés
/// aux responsables, aux RH et aux Admin, qui saisissent le motif ; rien n'est jamais rempli à leur place.
/// <list type="bullet">
/// <item>Lundi au vendredi : tout jour vide, sauf repos rendu (samedi ou dimanche travaillé la même semaine).</item>
/// <item>Samedi, pilotes seulement : samedi à travailler d'après son planning (voir <see cref="SamedisATravailler"/>).
/// Un samedi off n'est jamais signalé.</item>
/// <item>Jamais un dimanche, un férié, un jour à venir ou le jour même, hors contrat, en formation, ni sans pointeuse
/// reliée (déjà signalé à part).</item>
/// </list>
/// </summary>
public static class JoursSansMotif
{
    /// <param name="Ignore">Hors contrat ou en formation.</param>
    public sealed record Jour(DateOnly Date, string? Code, bool Pointe, bool Ignore);

    /// <summary>
    /// v214 — Samedis à travailler : c'est le planning envoyé ou enregistré de l'agent qui décide, semaine par semaine
    /// (samedi inscrit = travaillé ; pas de ligne ce samedi = off). Le groupe G1 / G2 de l'agent, celui qui sert à générer
    /// le planning, n'est utilisé que pour une semaine sans planning, ou un samedi inscrit en congé sans horaire.
    /// </summary>
    /// <param name="planning">Lignes du planning de l'agent ; <c>Horaire</c> : un horaire est prévu ce jour-là.</param>
    public static HashSet<DateOnly> SamedisATravailler(
        DateOnly du, DateOnly au, IEnumerable<(DateOnly Jour, bool Horaire)> planning, IReadOnlySet<DateOnly> samedisDuGroupe)
    {
        var lignes = planning.GroupBy(p => p.Jour).ToDictionary(g => g.Key, g => g.Any(x => x.Horaire));
        var semaines = lignes.Keys.Select(Lundi).ToHashSet();
        var res = new HashSet<DateOnly>();
        for (var j = du; j <= au; j = j.AddDays(1))
        {
            if (j.DayOfWeek != DayOfWeek.Saturday) continue;
            var travaille = lignes.TryGetValue(j, out var horaire) ? horaire || samedisDuGroupe.Contains(j)
                : !semaines.Contains(Lundi(j)) && samedisDuGroupe.Contains(j);
            if (travaille) res.Add(j);
        }
        return res;
    }

    private static DateOnly Lundi(DateOnly j) => j.AddDays(-(((int)j.DayOfWeek + 6) % 7));

    public static HashSet<DateOnly> Trouver(
        IEnumerable<Jour> jours, bool pilote, IReadOnlySet<DateOnly> samedisAttendus, DateOnly aujourdhui)
    {
        var res = new HashSet<DateOnly>();
        foreach (var semaine in jours.GroupBy(j => Lundi(j.Date)))
        {
            var liste = semaine.OrderBy(j => j.Date).ToList();
            var repos = liste.Count(j => EstWeekEnd(j.Date) && (j.Pointe || j.Code == PresenceCodes.Present));
            foreach (var j in liste)
            {
                if (j.Code is not null || j.Pointe || j.Ignore || j.Date >= aujourdhui || j.Date.DayOfWeek == DayOfWeek.Sunday)
                    continue;
                if (j.Date.DayOfWeek == DayOfWeek.Saturday)
                {
                    if (pilote && samedisAttendus.Contains(j.Date)) res.Add(j.Date);
                    continue;
                }
                if (repos > 0) { repos--; continue; }
                res.Add(j.Date);
            }
        }
        return res;
    }

    private static bool EstWeekEnd(DateOnly d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    /// <summary>Texte de la cloche : 5 personnes au plus, puis « et N autre(s) ». Null si rien à signaler.</summary>
    public static string? Message(IReadOnlyList<(string Nom, IReadOnlyList<DateOnly> Jours)> personnes)
    {
        var avec = personnes.Where(p => p.Jours.Count > 0)
            .OrderByDescending(p => p.Jours.Count).ThenBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (avec.Count == 0) return null;
        var detail = avec.Take(5).Select(p =>
        {
            var dates = p.Jours.OrderBy(d => d).ToList();
            var texte = string.Join(", ", dates.Take(4).Select(d => $"{d.Day:00}/{d.Month:00}"));
            return $"{p.Nom} ({texte}{(dates.Count > 4 ? $" +{dates.Count - 4}" : "")})";
        });
        var reste = avec.Count - 5;
        return $"{avec.Sum(p => p.Jours.Count)} jour(s) vide(s) sans motif pour {avec.Count} personne(s) : {string.Join(" ; ", detail)}"
               + (reste > 0 ? $" ; et {reste} autre(s)" : "") + ". Saisissez le motif au tableau des présences.";
    }
}
