using System.Globalization;
using Planning.Domain.Entities;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v120 — Horaires saisis à la main sur une case du samedi (« en cas de besoin ») : contrôle de la saisie,
/// horaire du samedi le plus proche (effectifs, pause) et minutes travaillées prévues (pointage).
/// </summary>
public static class HorairesSamediManuels
{
    public const int DureeMinMinutes = 30;
    public const int DureeMaxMinutes = 12 * 60;

    private static readonly string[] Formats = ["HH:mm", "H:mm", "HH:mm:ss"];

    /// <summary>
    /// Lit début et fin (« HH:mm »). Rien de saisi = null (horaire prévu). Lève
    /// <see cref="InvalidOperationException"/> avec un message lisible si la saisie est incomplète ou incohérente.
    /// </summary>
    public static (TimeOnly Debut, TimeOnly Fin)? Lire(string? debut, string? fin)
    {
        var d = (debut ?? string.Empty).Trim();
        var f = (fin ?? string.Empty).Trim();
        if (d.Length == 0 && f.Length == 0) return null;
        if (d.Length == 0 || f.Length == 0)
            throw new InvalidOperationException("Saisissez l'heure de début et l'heure de fin.");
        if (!TimeOnly.TryParseExact(d, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var td)
            || !TimeOnly.TryParseExact(f, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var tf))
            throw new InvalidOperationException("Heure invalide : format attendu HH:mm (ex. 08:30).");
        td = new TimeOnly(td.Hour, td.Minute);
        tf = new TimeOnly(tf.Hour, tf.Minute);
        if (tf <= td)
            throw new InvalidOperationException("L'heure de fin doit être après l'heure de début.");
        var duree = (int)(tf - td).TotalMinutes;
        if (duree < DureeMinMinutes)
            throw new InvalidOperationException($"La journée doit durer au moins {DureeMinMinutes} minutes.");
        if (duree > DureeMaxMinutes)
            throw new InvalidOperationException("Pas plus de 12 heures sur une journée.");
        return (td, tf);
    }

    /// <summary>Horaire dont le début et la fin sont les plus proches des heures saisies.</summary>
    public static SubServiceShiftConfig? PlusProche(IEnumerable<SubServiceShiftConfig> configs, TimeOnly debut, TimeOnly fin)
    {
        static int Minutes(TimeOnly t) => t.Hour * 60 + t.Minute;
        return configs
            .OrderBy(c => Math.Abs(Minutes(c.StartTime) - Minutes(debut)) + Math.Abs(Minutes(c.EndTime) - Minutes(fin)))
            .ThenBy(c => c.DisplayOrder)
            .ThenBy(c => c.Id)
            .FirstOrDefault();
    }

    /// <summary>Minutes travaillées prévues : amplitude saisie moins la pause de l'horaire.</summary>
    public static int MinutesTravaillees(TimeOnly debut, TimeOnly fin, int pauseMinutes) =>
        Math.Max(0, (int)(fin - debut).TotalMinutes - Math.Max(0, pauseMinutes));

    /// <summary>La pause tombe-t-elle dans les heures saisies (au moins 15 minutes avant la fin) ?</summary>
    public static bool PauseDansLaJournee(TimeOnly? pause, TimeOnly debut, TimeOnly fin) =>
        pause is { } p && p >= debut && p.AddMinutes(15) <= fin;
}
