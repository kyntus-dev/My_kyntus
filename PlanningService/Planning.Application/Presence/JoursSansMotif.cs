namespace Planning.Application.Presence;

/// <summary>
/// v213 — Jours passés restés vides alors que la personne devait travailler : ni pointage, ni motif. Ils sont signalés
/// aux responsables, aux RH et aux Admin, qui saisissent le motif ; rien n'est jamais rempli à leur place.
/// <list type="bullet">
/// <item>Lundi au vendredi : tout jour vide, sauf repos rendu (samedi ou dimanche travaillé la même semaine).</item>
/// <item>Samedi, pilotes seulement : samedi de son groupe (un sur deux, ou tous selon son réglage) quand la semaine n'a
/// pas de planning publié. Avec un planning publié, c'est lui qui décide : samedi non prévu = repos, samedi prévu sans
/// pointage = « ABS N » (déjà signalé).</item>
/// <item>Jamais un dimanche, un férié, un jour à venir ou le jour même, hors contrat, en formation, ni sans pointeuse
/// reliée (déjà signalé à part).</item>
/// </list>
/// </summary>
public static class JoursSansMotif
{
    /// <param name="Prevu">Un planning publié existe pour ce jour.</param>
    /// <param name="Ignore">Hors contrat ou en formation.</param>
    public sealed record Jour(DateOnly Date, string? Code, bool Pointe, bool Prevu, bool Ignore);

    public static HashSet<DateOnly> Trouver(
        IEnumerable<Jour> jours, bool pilote, IReadOnlySet<DateOnly> samedisAttendus, DateOnly aujourdhui)
    {
        var res = new HashSet<DateOnly>();
        foreach (var semaine in jours.GroupBy(j => j.Date.AddDays(-(((int)j.Date.DayOfWeek + 6) % 7))))
        {
            var liste = semaine.OrderBy(j => j.Date).ToList();
            var planningPublie = liste.Any(j => j.Prevu);
            var repos = liste.Count(j => EstWeekEnd(j.Date) && (j.Pointe || j.Code == PresenceCodes.Present));
            foreach (var j in liste)
            {
                if (j.Code is not null || j.Pointe || j.Ignore || j.Date >= aujourdhui || j.Date.DayOfWeek == DayOfWeek.Sunday)
                    continue;
                if (j.Date.DayOfWeek == DayOfWeek.Saturday)
                {
                    if (pilote && !planningPublie && samedisAttendus.Contains(j.Date)) res.Add(j.Date);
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
