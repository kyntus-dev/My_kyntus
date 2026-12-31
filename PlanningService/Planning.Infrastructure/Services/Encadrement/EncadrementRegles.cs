using System.Globalization;
using System.Text;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.Infrastructure.Services.Encadrement;

/// <summary>v100 — Règles pures du planning managérial (encadrement) : qui en fait partie, contrôle d'une semaine.</summary>
public static class EncadrementRegles
{
    /// <summary>
    /// Rôles du planning d'encadrement : RP (« chef de projet »), superviseur (« manager »), référent
    /// technique (« coach »), formateur, équipe formation, qualiticien. Accents, espaces et tirets ignorés.
    /// </summary>
    private static readonly HashSet<string> Roles =
    [
        "rp", "chefdeprojet",
        "superviseur", "manager",
        "referenttechnique", "coach",
        "formateur", "equipeformation",
        "qualiticien",
    ];

    /// <summary>Profils qui voient le planning d'encadrement de tous les pôles.</summary>
    private static readonly HashSet<string> Globaux = ["admin", "rh", "audit"];

    public static bool EstEncadrement(string? role) => Roles.Contains(Cle(role));

    public static bool VoitTousLesPoles(string? role) => Globaux.Contains(Cle(role));

    /// <summary>
    /// v101 — Activité d'une personne qu'aucune cellule ne rattache au pôle : Formation (formateur,
    /// équipe formation), Qualité (qualiticien), Pilotage du pôle (RP), sinon Encadrement.
    /// </summary>
    public static string ActiviteParRole(string? role) => Cle(role) switch
    {
        "formateur" or "equipeformation" => "Formation",
        "qualiticien" => "Qualité",
        "rp" or "chefdeprojet" => "Pilotage du pôle",
        _ => "Encadrement",
    };

    /// <summary>
    /// v211 — Activité d'une personne quand aucune n'est choisie dans « Membres » : « Superviseurs » pour un superviseur
    /// si cette activité existe, sinon celle dont le nom, ou une partie (« Tickets qualité »), se retrouve dans sa
    /// cellule ; la correspondance la plus précise d'abord. Null si rien ne correspond. Rien n'est enregistré.
    /// </summary>
    public static string? ActiviteDeduite(string? role, string? cellule, IEnumerable<string> activites)
    {
        var liste = activites.ToList();
        if (Cle(role) is "superviseur" or "manager" && liste.FirstOrDefault(a => Mots(a).StartsWith("superviseur", StringComparison.Ordinal)) is { } sup)
            return sup;
        var c = Mots(cellule);
        if (c.Length < 5) return null;
        return liste
            .Select(a => (Activite: a, Score: Mots(a) == c ? int.MaxValue : a.Split('(', ')', '&', '+', '/').Select(Mots)
                .Where(p => p.Length >= 5 && (c.Contains(p, StringComparison.Ordinal) || p.Contains(c, StringComparison.Ordinal)))
                .Select(p => Math.Min(p.Length, c.Length)).DefaultIfEmpty(0).Max()))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Activite)
            .FirstOrDefault();
    }

    /// <summary>Texte sans accents ni ponctuation, en minuscules, mots séparés par une espace.</summary>
    private static string Mots(string? texte)
    {
        var sb = new StringBuilder();
        foreach (var c in (texte ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// v101 — Horaire principal d'une personne dans la semaine : celui qu'elle tient le plus souvent du
    /// lundi au vendredi (à égalité, le premier dans la semaine). Null si elle n'a travaillé sur aucun horaire.
    /// </summary>
    public static int? HoraireDeLaSemaine(IEnumerable<(DateOnly Jour, int? HoraireId, string Statut)> cases) =>
        cases.Where(c => c.Statut == EncadrementStatuts.Travail && c.HoraireId is not null && c.Jour.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            .OrderBy(c => c.Jour)
            .GroupBy(c => c.HoraireId!.Value)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.First().Jour)
            .Select(g => (int?)g.Key)
            .FirstOrDefault();

    private static string Cle(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var c in role.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is ' ' or '_' or '-' or '\'' or '’') continue;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    public sealed record Bilan(
        IReadOnlyList<G.Alerte> Alertes,
        IReadOnlyDictionary<int, int> Ouvertures,
        IReadOnlyDictionary<int, int> FinsDeService);

    /// <summary>
    /// Contrôle d'une semaine enregistrée (après corrections à la main) : minimums non atteints par jour
    /// et par horaire, ouvertures et fins de service de chacun.
    /// </summary>
    public static Bilan Controler(DateOnly lundi, IReadOnlyList<G.Horaire> horaires, IReadOnlyList<G.Case> cases)
    {
        // v204 : une ouverture et une fin de service par activité.
        var (ouvertures, fins) = G.ExtremesParActivite(horaires);
        var alertes = new List<G.Alerte>();
        foreach (var jour in G.Jours(lundi))
        {
            if (JoursFeries.Nom(jour) is not null) continue;
            var samedi = jour.DayOfWeek == DayOfWeek.Saturday;
            foreach (var h in horaires.OrderBy(h => h.Ordre).ThenBy(h => h.Id))
            {
                var min = samedi ? h.MinSamedi : h.MinSemaine;
                var effectif = cases.Count(c => c.Jour == jour && c.Statut == EncadrementStatuts.Travail && c.HoraireId == h.Id);
                if (effectif < min) alertes.Add(new G.Alerte(jour, h.Id, min, effectif));
            }
        }
        Dictionary<int, int> Compte(HashSet<int> ids) =>
            cases.Where(c => c.HoraireId is int h && ids.Contains(h) && c.Statut == EncadrementStatuts.Travail)
                .GroupBy(c => c.UserId).ToDictionary(g => g.Key, g => g.Count());
        return new Bilan(alertes, Compte(ouvertures), Compte(fins));
    }

    /// <summary>Lundi de la semaine d'un jour.</summary>
    public static DateOnly LundiDe(DateOnly jour) => jour.AddDays(-(((int)jour.DayOfWeek + 6) % 7));
}
