using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Glpi.API.Donnees;

/// <summary>Filtres communs à tout le tableau de bord (période incluse, bornes en jours entiers).</summary>
public sealed record FiltresGlpi(
    DateTime Debut,
    DateTime FinExclusive,
    string? Etage = null,
    int? Type = null,
    string? Statut = null,
    int? CategorieId = null,
    int? TechnicienId = null);

/// <summary>
/// Règles de calcul validées le 30/11/2026 (voir docs/reorg-2026/V93_DASHBOARD_GLPI.md). Fonctions pures, sans GLPI.
/// </summary>
public static partial class Calculs
{
    public const int Incident = 1;
    public const int Demande = 2;

    // ── Statuts réellement utilisés dans GLPI ─────────────────────────────────────────────────────
    public static readonly (string Cle, string Libelle, int[] Codes)[] GroupesStatut =
    [
        ("nouveau", "Nouveau", [1]),
        ("en-cours", "En cours", [2, 3]),
        ("en-attente", "En attente", [4, 10]),
        ("resolu", "Résolu", [5]),
        ("clos", "Clos", [6]),
    ];

    public static string GroupeStatut(int statut) =>
        GroupesStatut.FirstOrDefault(g => g.Codes.Contains(statut)).Cle ?? "autre";

    public static string LibelleStatut(int statut) => statut switch
    {
        1 => "Nouveau",
        2 => "En cours (attribué)",
        3 => "En cours (planifié)",
        4 => "En attente",
        5 => "Résolu",
        6 => "Clos",
        10 => "En attente d'approbation",
        _ => $"Statut {statut}",
    };

    public static bool EstNonResolu(int statut) => statut is 1 or 2 or 3 or 4 or 10;

    // ── Étages : « Etage N » et « KYNTUS MOROCCO > Premier étage » désignent le même étage ─────────
    public static readonly (string Cle, string Libelle)[] Etages =
    [
        ("1", "Étage 1"), ("2", "Étage 2"), ("3", "Étage 3"), ("4", "Étage 4"), ("5", "Étage 5"), ("6", "Étage 6"),
        ("non-precise", "Étage non précisé"), ("sans-lieu", "Sans lieu"),
    ];

    [GeneratedRegex(@"\betage\s*([1-6])\b")]
    private static partial Regex EtageChiffre();

    private static readonly (string Mot, string Cle)[] Ordinaux =
    [
        ("premier", "1"), ("premiere", "1"), ("1er", "1"), ("deuxieme", "2"), ("second", "2"), ("troisieme", "3"),
        ("quatrieme", "4"), ("cinquieme", "5"), ("sixieme", "6"),
    ];

    /// <summary>Clé d'étage d'un lieu GLPI : « 1 »…« 6 », « non-precise » (bâtiment sans étage) ou « sans-lieu ».</summary>
    public static string EtageDuLieu(int lieuId, IReadOnlyDictionary<int, string> lieux)
    {
        if (lieuId <= 0 || !lieux.TryGetValue(lieuId, out var nom) || string.IsNullOrWhiteSpace(nom))
            return "sans-lieu";
        var n = SansAccents(nom).ToLowerInvariant();
        var m = EtageChiffre().Match(n);
        if (m.Success) return m.Groups[1].Value;
        if (n.Contains("etage"))
            foreach (var (mot, cle) in Ordinaux)
                if (Regex.IsMatch(n, $@"\b{mot}\b")) return cle;
        return "non-precise";
    }

    public static string SansAccents(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    // ── Technicien qui a traité le ticket (règle validée) ────────────────────────────────────────
    /// <summary>
    /// L'auteur du dernier passage en « résolu » ; à défaut, du dernier passage en « clos » ; à défaut, le
    /// premier technicien attribué. Null si rien ne le dit.
    /// </summary>
    public static Dictionary<int, int> TechniciensTraitants(Instantane i)
    {
        var res = new Dictionary<int, int>();
        foreach (var p in i.Passages.Where(p => p.AuteurId is > 0).OrderBy(p => p.NouveauStatut == 5 ? 1 : 0).ThenBy(p => p.Date))
            res[p.TicketId] = p.AuteurId!.Value; // les passages en résolu, triés en dernier, l'emportent
        foreach (var (ticket, techs) in i.Attribues)
            if (!res.ContainsKey(ticket) && techs.Length > 0) res[ticket] = techs[0];
        return res;
    }

    public static bool DansPeriode(DateTime? d, FiltresGlpi f) => d is { } v && v >= f.Debut && v < f.FinExclusive;

    /// <summary>Filtres hors période (étage, type, statut, catégorie, technicien).</summary>
    public static bool PasseFiltres(TicketGlpi t, FiltresGlpi f, Contexte c) =>
        (f.Etage is null || c.Etage(t) == f.Etage)
        && (f.Type is null || t.Type == f.Type)
        && (f.Statut is null || GroupeStatut(t.Statut) == f.Statut)
        && (f.CategorieId is null || (f.CategorieId == 0 ? c.SansCategorie(t) : t.CategorieId == f.CategorieId))
        && (f.TechnicienId is null || (c.Traitants.TryGetValue(t.Id, out var tech) && tech == f.TechnicienId));

    public static double? Mediane(IReadOnlyList<double> valeurs)
    {
        if (valeurs.Count == 0) return null;
        var v = valeurs.OrderBy(x => x).ToArray();
        var m = v.Length / 2;
        return v.Length % 2 == 1 ? v[m] : (v[m - 1] + v[m]) / 2;
    }

    /// <summary>Pas des courbes : heure (une seule journée), jour (≤ 31 j), semaine (≤ 183 j), sinon mois.</summary>
    public static string Pas(FiltresGlpi f)
    {
        var jours = (f.FinExclusive - f.Debut).TotalDays;
        return jours <= 1 ? "heure" : jours <= 31 ? "jour" : jours <= 183 ? "semaine" : "mois";
    }

    /// <summary>Libellé technique d'un pas (« 2026-12-02 » ou « 2026-12-02T09:00 » pour les heures).</summary>
    public static string CleDuPas(DateTime d, string pas) =>
        pas == "heure" ? d.ToString("yyyy-MM-dd'T'HH:00", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime DebutDuPas(DateTime d, string pas) => pas switch
    {
        "heure" => new DateTime(d.Year, d.Month, d.Day, d.Hour, 0, 0),
        "jour" => d.Date,
        "semaine" => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)),
        _ => new DateTime(d.Year, d.Month, 1),
    };

    public static DateTime PasSuivant(DateTime d, string pas) => pas switch
    {
        "heure" => d.AddHours(1),
        "jour" => d.AddDays(1),
        "semaine" => d.AddDays(7),
        _ => d.AddMonths(1),
    };
}

/// <summary>Données dérivées d'une photographie, calculées une fois par lecture de GLPI.</summary>
public sealed class Contexte
{
    public Instantane Source { get; }
    public IReadOnlyDictionary<int, int> Traitants { get; }
    private readonly Dictionary<int, string> _etages = new();

    public Contexte(Instantane source)
    {
        Source = source;
        Traitants = Calculs.TechniciensTraitants(source);
        foreach (var t in source.Tickets) _etages[t.Id] = Calculs.EtageDuLieu(t.LieuId, source.Lieux);
    }

    public string Etage(TicketGlpi t) => _etages.TryGetValue(t.Id, out var e) ? e : "sans-lieu";

    /// <summary>Aucune catégorie, ou une catégorie qui n'existe plus dans GLPI.</summary>
    public bool SansCategorie(TicketGlpi t) => !(t.CategorieId > 0 && Source.Categories.ContainsKey(t.CategorieId));

    public string Categorie(TicketGlpi t) =>
        t.CategorieId > 0 && Source.Categories.TryGetValue(t.CategorieId, out var c) && !string.IsNullOrWhiteSpace(c) ? c : "Sans catégorie";

    public string? NomTechnicien(int ticketId) =>
        Traitants.TryGetValue(ticketId, out var id) && Source.MembresSupport.TryGetValue(id, out var nom) ? nom : null;
}
