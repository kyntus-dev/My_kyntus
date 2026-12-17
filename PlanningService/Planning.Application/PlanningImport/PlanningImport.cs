using System.Globalization;
using Planning.Application.Pointage;

namespace Planning.Application.PlanningImport;

/// <summary>
/// v167 — Import d'un planning fait hors de l'application (fichier Excel de l'équipe : une ligne « arrivée » et une
/// ligne « pause » par agent, du lundi au samedi). Il remplace, jour par jour, le planning enregistré dans
/// l'application ; ces journées comptent comme communiquées à l'agent (le fichier lui avait été diffusé), donc
/// retards, présences et paie se calculent contre elles. Réservé aux semaines passées ou en cours.
/// </summary>
public static class PlanningImportRegles
{
    public const int MaxCasesParEnvoi = 5000;

    public const string Travail = "Travail";
    public const string Repos = "Repos";
    public const string Ferie = "Ferie";
    /// <summary>Case vide : la journée n'est pas touchée.</summary>
    public const string Vide = "Vide";
    /// <summary>Congé, arrêt, absence : géré par les congés et la présence, la journée n'est pas touchée.</summary>
    public const string Absence = "Absence";

    public sealed record Valeur(string Type, TimeOnly? Heure = null, string? Code = null);

    private static readonly HashSet<string> CodesAbsence = new(StringComparer.Ordinal)
    {
        "CP", "CONGE", "CONGES", "CONGE PAYE", "AM", "ARRET", "ARRET MALADIE", "MALADIE", "MAL", "ABS", "ABSENT", "ABSENCE",
        "RTT", "CSS", "SANS SOLDE", "MAT", "MATERNITE", "PAT", "PATERNITE", "AT", "ACCIDENT DE TRAVAIL", "FORMATION",
        "EXCEPTIONNEL", "CE", "RECUP", "RECUPERATION", "DEMISSION", "SORTIE",
    };

    /// <summary>
    /// Lit une case d'arrivée : « 10h00 », « 10h », « 10:00 », « 10:00:00 » ; « F » / « Férié » ; « OFF » / « Repos » / « R » /
    /// « - » ; code d'absence (CP, AM, ABS N…) ; vide. Null : illisible.
    /// </summary>
    public static Valeur? Lire(string? brut)
    {
        var v = Simplifier(brut);
        if (v.Length == 0) return new Valeur(Vide);
        if (v is "F" or "FERIE" or "JOUR FERIE") return new Valeur(Ferie);
        if (v is "OFF" or "REPOS" or "R" or "-" or "JOUR OFF") return new Valeur(Repos);
        // « ABS 2 », « AM 3 », « CP. » : le code d'absence d'abord.
        var mot = v.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0].TrimEnd('.');
        if (CodesAbsence.Contains(v) || CodesAbsence.Contains(mot)) return new Valeur(Absence, Code: brut!.Trim());
        return LireHeure(v) is { } h ? new Valeur(Travail, h) : null;
    }

    /// <summary>« 10h00 », « 9H », « 9h30 », « 10:00 », « 10:00:00 », « 10.30 » → heure entre 05:00 et 22:00.</summary>
    public static TimeOnly? LireHeure(string? brut)
    {
        var v = Simplifier(brut).Replace(" ", "");
        if (v.Length == 0) return null;
        var parts = v.Split(new[] { 'H', ':', '.' }, StringSplitOptions.None);
        if (parts.Length is < 1 or > 3) return null;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var heures)) return null;
        var minutes = 0;
        if (parts.Length >= 2 && parts[1].Length > 0
            && (parts[1].Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minutes)))
            return null;
        if (parts.Length == 3 && parts[2].Length > 0 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return null;
        if (heures is < 5 or > 22 || minutes is < 0 or > 59) return null;
        return new TimeOnly(heures, minutes);
    }

    /// <summary>Contrôle d'une case ; message d'erreur ou null.</summary>
    public static string? Controler(DateOnly jour, DateOnly aujourdhui, Valeur? valeur)
    {
        if (valeur is null) return "valeur illisible (ex. 10h00, 10:00, OFF, F, CP)";
        if (valeur.Type is Vide or Absence) return null;
        if (jour > aujourdhui) return "journée à venir : l'import ne touche que les jours passés et aujourd'hui";
        if (jour.DayOfWeek == DayOfWeek.Sunday && valeur.Type == Travail) return "le dimanche n'est pas planifiable";
        return null;
    }

    /// <summary>
    /// Clés de rapprochement d'un nom du fichier (« BENSAAD Amal », « Amal Bensaad », « BENSAAD AMAL ») avec un compte :
    /// sans accents, sans ponctuation, ordre des mots libre.
    /// </summary>
    public static string Cle(string? nom) =>
        string.Join(' ', PointageNameMatcher.Normaliser(nom).Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderBy(t => t, StringComparer.Ordinal));

    public static DateOnly Lundi(DateOnly jour) => jour.AddDays(-(((int)jour.DayOfWeek + 6) % 7));

    public static string CodeSemaine(DateOnly lundi)
    {
        var dt = lundi.ToDateTime(TimeOnly.MinValue);
        return $"{ISOWeek.GetYear(dt)}-W{ISOWeek.GetWeekOfYear(dt):D2}";
    }

    /// <summary>« 10h00 » : libellé d'un horaire créé par l'import.</summary>
    public static string Libelle(TimeOnly t) => $"{t.Hour:D2}h{t.Minute:D2}";

    public static string Simplifier(string? s) => PlanningManuel.PlanningManuelRegles.Simplifier(s);
}

/// <summary>Une case du fichier : jour (aaaa-mm-jj), arrivée (ligne 1) et début de pause (ligne 2).</summary>
public sealed record PlanningImportCaseRequest(string Jour, string? Valeur, string? Pause);

/// <summary>Une personne du fichier : le nom tel qu'écrit, ses cases.</summary>
public sealed record PlanningImportLigneRequest(string Nom, IReadOnlyList<PlanningImportCaseRequest>? Jours);

/// <param name="Appliquer">Faux : aperçu seulement (rien n'est écrit). Vrai : les journées sont remplacées.</param>
public sealed record PlanningImportRequest(IReadOnlyList<PlanningImportLigneRequest>? Lignes, bool Appliquer);

/// <param name="Statut">« modifiee », « identique », « ignoree » ou « erreur ».</param>
public sealed record PlanningImportCaseDto(DateOnly Jour, string Fichier, string? Avant, string? Apres, string Statut, string? Motif);

/// <param name="UserId">Compte reconnu (null : personne introuvable, ambiguë ou hors périmètre).</param>
public sealed record PlanningImportLigneDto(string Nom, int? UserId, string? Personne, string? Equipe, string? Erreur,
    IReadOnlyList<PlanningImportCaseDto> Jours);

public sealed record PlanningImportResultDto(bool Applique, int Personnes, int Modifiees, int Identiques, int Ignorees, int Erreurs,
    IReadOnlyList<PlanningImportLigneDto> Lignes);

public interface IPlanningImportService
{
    /// <param name="moiId">Compte Planning de la personne qui importe.</param>
    /// <param name="toutVoir">Admin / RH : toute l'entreprise ; sinon, les équipes de son périmètre.</param>
    Task<PlanningImportResultDto> ImporterAsync(int? moiId, bool toutVoir, PlanningImportRequest request, CancellationToken ct = default);
}
