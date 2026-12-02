using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Glpi.API.Donnees;

/// <summary>
/// Règles de détection des alertes mail (v93d), sans accès à GLPI : texte du ticket remis à plat
/// (HTML retiré, accents et majuscules ignorés) puis recherche des mots-clés en mots entiers.
/// </summary>
public static partial class DetectionAlertes
{
    public static readonly string[] MotsClesParDefaut =
        ["entrée collaborateur", "arrivée", "nouveau collaborateur", "sortie", "départ", "formation"];

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Balise();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espaces();

    /// <summary>Texte lisible d'une description GLPI (HTML, éventuellement enregistré avec des entités).</summary>
    public static string TexteBrut(string? contenu)
    {
        if (string.IsNullOrWhiteSpace(contenu)) return string.Empty;
        // GLPI enregistre souvent le HTML encodé (&lt;p&gt;…) : décodage, retrait des balises, décodage final.
        var s = WebUtility.HtmlDecode(WebUtility.HtmlDecode(contenu));
        s = s.Replace("<br", " <br", StringComparison.OrdinalIgnoreCase).Replace("</p>", " </p>", StringComparison.OrdinalIgnoreCase);
        s = WebUtility.HtmlDecode(Balise().Replace(s, " "));
        return Espaces().Replace(s, " ").Trim();
    }

    /// <summary>Minuscules, sans accents, tout ce qui n'est ni lettre ni chiffre devient une espace simple.</summary>
    public static string Normaliser(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var d = s.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return Espaces().Replace(b.ToString(), " ").Trim();
    }

    /// <summary>
    /// Mots-clés présents en mots entiers (« sortie » trouve « Sortie », « sorties », pas « sortieRH ») ;
    /// rendus tels qu'ils sont réglés, dans l'ordre du réglage, sans doublon.
    /// </summary>
    public static IReadOnlyList<string> MotsTrouves(string texteNormalise, IEnumerable<string> motsCles)
    {
        var texte = " " + texteNormalise + " ";
        var trouves = new List<string>();
        var vus = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mot in motsCles)
        {
            var n = Normaliser(mot);
            if (n.Length == 0 || !vus.Add(n)) continue;
            if (texte.Contains(" " + n + " ", StringComparison.Ordinal) || texte.Contains(" " + n + "s ", StringComparison.Ordinal))
                trouves.Add(mot.Trim());
        }
        return trouves;
    }

    /// <summary>Extrait court de la description pour le mail.</summary>
    public static string Extrait(string texte, int max = 600) =>
        texte.Length <= max ? texte : texte[..max].TrimEnd() + "…";
}
