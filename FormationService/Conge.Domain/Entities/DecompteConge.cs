namespace Conge.Domain.Entities;

/// <summary>
/// v99 — Jours fériés du calendrier français, ceux qu'utilisent déjà les plannings (FrenchHolidayHelper)
/// et le pointage (JoursFeries). Un jour férié n'est jamais décompté d'un congé.
/// </summary>
public static class JoursFeriesFrance
{
    /// <summary>Dimanche de Pâques (algorithme de Meeus / Jones / Butcher).</summary>
    public static DateOnly Paques(int annee)
    {
        int a = annee % 19, b = annee / 100, c = annee % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int mois = (h + l - 7 * m + 114) / 31, jour = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(annee, mois, jour);
    }

    public static IReadOnlyDictionary<DateOnly, string> DeLAnnee(int annee)
    {
        var paques = Paques(annee);
        return new Dictionary<DateOnly, string>
        {
            [new DateOnly(annee, 1, 1)] = "Jour de l'An",
            [paques.AddDays(1)] = "Lundi de Pâques",
            [new DateOnly(annee, 5, 1)] = "Fête du Travail",
            [new DateOnly(annee, 5, 8)] = "Victoire 1945",
            [paques.AddDays(39)] = "Ascension",
            [paques.AddDays(50)] = "Lundi de Pentecôte",
            [new DateOnly(annee, 7, 14)] = "Fête nationale",
            [new DateOnly(annee, 8, 15)] = "Assomption",
            [new DateOnly(annee, 11, 1)] = "Toussaint",
            [new DateOnly(annee, 11, 11)] = "Armistice 1918",
            [new DateOnly(annee, 12, 25)] = "Noël",
        };
    }

    /// <summary>Nom du jour férié, ou null.</summary>
    public static string? Nom(DateOnly jour) => DeLAnnee(jour.Year).GetValueOrDefault(jour);
}

/// <summary>
/// v99 — Les samedis qu'un agent travaille, pour décompter ses congés. Un samedi absent de la liste est
/// « off » : il n'est pas décompté. Journée complète = 1 ; demi-journée (mode « tous les samedis 4 h ») = 0,5.
/// </summary>
public sealed class CalendrierSamedis
{
    private readonly IReadOnlyDictionary<DateOnly, double> _fractions;

    private CalendrierSamedis(IReadOnlyDictionary<DateOnly, double> fractions, bool verifie, string regle)
    {
        _fractions = fractions;
        Verifie = verifie;
        Regle = regle;
    }

    /// <summary>Vrai si le calendrier vient du Planning ; faux si on retombe sur « aucun samedi travaillé ».</summary>
    public bool Verifie { get; }

    /// <summary>Règle appliquée, en clair (« un samedi sur deux, groupe G1 », « aucun samedi »…).</summary>
    public string Regle { get; }

    public static CalendrierSamedis Depuis(IEnumerable<(DateOnly Samedi, double Fraction)> samedis, string regle) =>
        new(samedis
                .Where(s => s.Samedi.DayOfWeek == DayOfWeek.Saturday && s.Fraction > 0)
                .GroupBy(s => s.Samedi)
                .ToDictionary(g => g.Key, g => Math.Min(1, g.Max(x => x.Fraction))),
            verifie: true,
            regle);

    /// <summary>Aucun samedi travaillé : c'était la règle de décompte avant la v99.</summary>
    public static CalendrierSamedis Aucun(string regle = "aucun samedi travaillé") =>
        new(new Dictionary<DateOnly, double>(), verifie: true, regle);

    /// <summary>Planning injoignable : aucun samedi décompté, et on le signale.</summary>
    public static CalendrierSamedis NonVerifie() =>
        new(new Dictionary<DateOnly, double>(), verifie: false, "samedis non vérifiés (Planning injoignable)");

    /// <summary>Part travaillée de ce samedi : 0 (off), 0,5 ou 1.</summary>
    public double Fraction(DateOnly samedi) => _fractions.GetValueOrDefault(samedi);
}

/// <summary>v99 — Résultat détaillé d'un décompte de congé, pour l'afficher tel que le serveur l'applique.</summary>
public sealed record DecompteConge(
    double Jours,
    int JoursCalendaires,
    int DimanchesExclus,
    int SamedisOffExclus,
    double SamedisDecomptes,
    IReadOnlyList<(DateOnly Jour, string Nom)> FeriesExclus,
    bool SamedisVerifies,
    string RegleSamedi);
