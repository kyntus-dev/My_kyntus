using System.Globalization;
using System.Text;

namespace Planning.Application.PlanningManuel;

/// <summary>
/// v131 — Planning saisi à la main (Facturation) : une grille du mois comme le modèle Excel (heure d'arrivée,
/// OFF, Férié). Il est enregistré comme les autres plannings (semaines publiées, journées par agent) : congés,
/// arrêts, présences, retards, heures et paie le prennent en compte comme partout.
/// Règles validées le 08/12/2026 : saisie par le référent technique, le superviseur et le chef de projet de
/// l'équipe (plus Admin / RH) ; l'équipe voit tout le planning en lecture ; « 9h30 » = 9h30 → 18h30, pause 1 h.
/// </summary>
public static class PlanningManuelRegles
{
    /// <summary>
    /// v144 (09/12/2026) : 8 h 40 de production et 1 h 20 de pause (9h30 → 19h30). L'horaire de la semaine garde
    /// des heures entières (WorkHours = 8) ; la journée exacte est portée par les horaires saisis de chaque case
    /// (début / fin, v120), que retards, heures, export et paie utilisent : 10 h d'amplitude − 1 h 20 = 8 h 40.
    /// </summary>
    public const int MinutesProduction = 8 * 60 + 40;
    public const int PauseMinutes = 80;
    /// <summary>Heures entières de l'horaire de la semaine (colonne entière) : 8.</summary>
    public const int HeuresProduction = MinutesProduction / 60;
    public const int MaxCasesParEnvoi = 3000;

    /// <summary>
    /// v196 — « Envoyer par e-mail » : semaines du mois affiché (y compris celles à cheval sur le mois voisin)
    /// qui ne sont pas encore terminées. Les semaines passées ne sont jamais renvoyées.
    /// </summary>
    public static bool SemaineAEnvoyer(DateOnly lundi, DateOnly du, DateOnly au, DateOnly aujourdhui) =>
        lundi <= au && lundi.AddDays(6) >= du && lundi.AddDays(6) >= aujourdhui;

    public const string Travail = "Travail";
    public const string Off = "Off";
    public const string Ferie = "Ferie";

    public sealed record Valeur(string Type, TimeOnly? Arrivee);

    /// <summary>
    /// Lit une case : « 9h30 », « 09:30 », « 9h », « OFF », « Repos », « Férié »… ; vide = OFF.
    /// Retourne null si la case est illisible.
    /// </summary>
    public static Valeur? Lire(string? brut)
    {
        var v = Simplifier(brut);
        if (v.Length == 0 || v is "OFF" or "REPOS" or "R" or "-") return new Valeur(Off, null);
        if (v is "FERIE" or "F" or "JOUR FERIE") return new Valeur(Ferie, null);
        var h = LireHeure(v);
        return h is null ? null : new Valeur(Travail, h);
    }

    /// <summary>« 9h30 » → 09:30 ; « 9H » → 09:00 ; « 09:30 » → 09:30. Entre 05:00 et 14:00.</summary>
    public static TimeOnly? LireHeure(string? brut)
    {
        var v = Simplifier(brut).Replace(" ", "");
        int heures, minutes = 0;
        var sep = v.IndexOfAny(['H', ':']);
        if (sep < 0)
        {
            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out heures)) return null;
        }
        else
        {
            if (!int.TryParse(v[..sep], NumberStyles.None, CultureInfo.InvariantCulture, out heures)) return null;
            var reste = v[(sep + 1)..];
            if (reste.Length > 0 && !int.TryParse(reste, NumberStyles.None, CultureInfo.InvariantCulture, out minutes)) return null;
        }
        if (heures is < 5 or > 14 || minutes is < 0 or > 59) return null;
        return new TimeOnly(heures, minutes);
    }

    /// <summary>Écriture du modèle Excel : 09:30 → « 9h30 », 10:00 → « 10h00 ».</summary>
    public static string Libelle(TimeOnly t) => $"{t.Hour}h{t.Minute:D2}";

    public static TimeOnly Fin(TimeOnly arrivee) => arrivee.AddMinutes(MinutesProduction + PauseMinutes);

    /// <summary>« 8 h 40 », « 1 h 20 », « 60 min ».</summary>
    public static string Duree(int minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60:D2}";

    /// <summary>Début de pause proposé : milieu de journée (9h30 → 13h00).</summary>
    public static TimeOnly Pause(TimeOnly arrivee) => arrivee.AddMinutes(210);

    /// <summary>Contrôle d'une case ; message d'erreur ou null.</summary>
    public static string? Controler(DateOnly jour, Valeur? valeur)
    {
        if (valeur is null) return "Valeur illisible (ex. 9h30, OFF, Férié).";
        if (jour.DayOfWeek == DayOfWeek.Sunday && valeur.Type != Off)
            return "Le dimanche n'est pas planifiable : seul OFF est possible.";
        return null;
    }

    public static DateOnly Lundi(DateOnly jour) => jour.AddDays(-(((int)jour.DayOfWeek + 6) % 7));

    public static string CodeSemaine(DateOnly lundi)
    {
        var dt = lundi.ToDateTime(TimeOnly.MinValue);
        return $"{ISOWeek.GetYear(dt)}-W{ISOWeek.GetWeekOfYear(dt):D2}";
    }

    /// <summary>Majuscules sans accents ni espaces en trop (« Férié » → « FERIE »).</summary>
    public static string Simplifier(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var d = s.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToUpperInvariant(ch));
        return string.Join(" ", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>Équipe à planning manuel visible par le lecteur.</summary>
public sealed record PlanningManuelEquipeDto(int Id, string Nom, bool PeutModifier, int Agents);

/// <summary>
/// Case d'un jour. <see cref="Valeur"/> : « 9h30 », « OFF » ou « Férié ». <see cref="Absence"/> : congé validé ou
/// motif de Présence ce jour-là (l'agent n'est pas attendu, sa journée prévue est gardée).
/// </summary>
public sealed record PlanningManuelCaseDto(DateOnly Jour, string Valeur, string? Absence, string? FerieNom, bool Verrouillee, string? Autre);

/// <param name="Unite">v141 : unité de l'agent (ex. « Facturation Bytel ») : la grille regroupe les lignes comme le modèle Excel.</param>
public sealed record PlanningManuelLigneDto(int UserId, string Nom, string? Role, bool EstMoi, IReadOnlyList<PlanningManuelCaseDto> Jours, string? Unite = null);

public sealed record PlanningManuelMoisDto(
    int EquipeId, string Equipe, DateOnly Du, DateOnly Au, bool PeutModifier, string Journee,
    IReadOnlyList<PlanningManuelLigneDto> Lignes);

public sealed record PlanningManuelCaseRequest(int UserId, DateOnly Jour, string? Valeur);

public sealed record PlanningManuelSaisieRequest(int EquipeId, IReadOnlyList<PlanningManuelCaseRequest>? Cases);

/// <summary>v196 — Envoi par e-mail du planning du mois affiché.</summary>
public sealed record PlanningManuelEnvoiRequest(int EquipeId, int Annee, int Mois);
/// <summary>v196 — Une semaine envoyée : planning, semaine, agents affectés.</summary>
public sealed record PlanningManuelSemaineEnvoyeeDto(int PlanningId, string WeekCode, DateOnly Lundi, int Agents);

public sealed record PlanningManuelSaisieResultDto(int Appliquees, int Inchangees, IReadOnlyList<string> Erreurs);

public interface IPlanningManuelService
{
    // v152 : modifierAccorde = « Planning Facturation › Modifier » accordé au rôle ou au compte (hors encadrement).
    Task<IReadOnlyList<PlanningManuelEquipeDto>> EquipesAsync(int? viewerUserId, string? role, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false);
    Task<PlanningManuelMoisDto> MoisAsync(int? viewerUserId, string? role, int equipeId, int annee, int mois, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false);
    Task<PlanningManuelSaisieResultDto> SaisirAsync(int? viewerUserId, string? role, PlanningManuelSaisieRequest request, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false);
    // v196 : semaines publiées et non terminées du mois, à envoyer par e-mail (mêmes droits que la saisie).
    Task<IReadOnlyList<PlanningManuelSemaineEnvoyeeDto>> SemainesAEnvoyerAsync(int? viewerUserId, string? role, int equipeId, int annee, int mois, DateOnly aujourdhui, CancellationToken ct = default, bool modifierAccorde = false, bool modifierRetire = false);
}
