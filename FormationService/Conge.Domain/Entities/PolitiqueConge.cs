using Conge.Domain.Enums;

namespace Conge.Domain.Entities;

/// <summary>
/// Politique de congés conforme au Code du travail marocain (loi 65-99, articles 231-250).
/// </summary>
public class PolitiqueConge
{
    // ── Congé annuel (art. 231-243) ──────────────────────────────────────────
    public const double JoursParMoisAdulte = 1.5;
    public const double JoursParMoisMineur = 2.0;
    public const int JoursMinimumConsecutifs = 12;
    public const int JoursMaximumAnnuel = 30;
    public const int MoisAncienneteMinimum = 6;
    public const double JoursBonusAnciennetePar5Ans = 1.5;
    public const int PreavisEmployeurJours = 30;

    // ── Congés exceptionnels ─────────────────────────────────────────────────
    public static readonly Dictionary<TypeCongeExceptionnel, int> DureesExceptionnelles = new()
    {
        { TypeCongeExceptionnel.Mariage,       4 },
        { TypeCongeExceptionnel.DecesConjoint, 3 },
        { TypeCongeExceptionnel.DecesParent,   2 },
        { TypeCongeExceptionnel.Naissance,     3 },  // Paternité
        { TypeCongeExceptionnel.Maternite,     98 }  // 14 semaines
    };

    /// <summary>
    /// Calcule le solde annuel selon l'ancienneté et l'âge (art. 231, 240).
    /// </summary>
    public static double CalculerSoldeAnnuel(int ancienneteAnnees, bool estMineur)
    {
        double joursBase = estMineur
            ? JoursParMoisMineur * 12
            : JoursParMoisAdulte * 12;

        // +1.5 jour tous les 5 ans d'ancienneté
        double bonusAnciennete = Math.Floor(ancienneteAnnees / 5.0) * JoursBonusAnciennetePar5Ans;

        // v187 : pas de plafond annuel.
        return joursBase + bonusAnciennete;
    }

    /// <summary>
    /// Retourne la durée d'un congé exceptionnel selon l'événement.
    /// </summary>
    public static int GetDureeExceptionnelle(TypeCongeExceptionnel type)
    {
        return DureesExceptionnelles.TryGetValue(type, out var duree) ? duree : 0;
    }

    /// <summary>
    /// Vérifie si une demande de congé annuel respecte les 12 jours consécutifs minimum.
    /// </summary>
    public static bool RespecteDureeMinimaleConsecutive(DateTime debut, DateTime fin)
    {
        var joursOuvrables = CompterJoursOuvrables(debut, fin);
        return joursOuvrables >= JoursMinimumConsecutifs;
    }

    /// <summary>
    /// v99 — Jours décomptés d'un congé annuel, bornes comprises :
    /// <list type="bullet">
    /// <item>le dimanche n'est jamais décompté ;</item>
    /// <item>le samedi ne l'est que si l'agent le travaille (selon son calendrier Planning) : 1 pour
    /// une journée, 0,5 pour une demi-journée ; un samedi « off » n'est pas décompté ;</item>
    /// <item>un jour férié (calendrier français) n'est jamais décompté ;</item>
    /// <item>du lundi au vendredi, chaque jour compte 1.</item>
    /// </list>
    /// Sans calendrier (<paramref name="samedis"/> null), aucun samedi n'est décompté, comme avant la v99.
    /// </summary>
    public static DecompteConge DecompterJours(DateTime debut, DateTime fin, CalendrierSamedis? samedis = null)
    {
        samedis ??= CalendrierSamedis.Aucun();
        double jours = 0, samedisDecomptes = 0;
        int calendaires = 0, dimanches = 0, samedisOff = 0;
        var feries = new List<(DateOnly, string)>();
        for (var d = DateOnly.FromDateTime(debut.Date); d <= DateOnly.FromDateTime(fin.Date); d = d.AddDays(1))
        {
            calendaires++;
            if (d.DayOfWeek == DayOfWeek.Sunday) { dimanches++; continue; }
            if (JoursFeriesFrance.Nom(d) is { } nom) { feries.Add((d, nom)); continue; }
            if (d.DayOfWeek == DayOfWeek.Saturday)
            {
                var part = samedis.Fraction(d);
                if (part <= 0) { samedisOff++; continue; }
                jours += part;
                samedisDecomptes += part;
                continue;
            }
            jours++;
        }
        return new DecompteConge(jours, calendaires, dimanches, samedisOff, samedisDecomptes, feries,
            samedis.Verifie, samedis.Regle);
    }

    /// <summary>
    /// Ancien décompte : jours du lundi au vendredi, fériés compris. Conservé pour compatibilité ;
    /// depuis la v99, les congés annuels sont décomptés par <see cref="DecompterJours"/>.
    /// </summary>
    public static int CompterJoursOuvrables(DateTime debut, DateTime fin)
    {
        int jours = 0;
        for (var d = debut.Date; d <= fin.Date; d = d.AddDays(1))
        {
            if (d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday)
                jours++;
        }
        return jours;
    }
}