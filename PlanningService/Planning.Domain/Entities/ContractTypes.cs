using System.Globalization;
using System.Text;

namespace Planning.Domain.Entities;

/// <summary>
/// v104 — Règles communes aux types de contrat : libellé affiché, date de fin obligatoire ou non, et
/// lecture du type tel qu'il est écrit dans les fichiers RH (« CDI », « CDD-CDI », « CI-Anapec »,
/// « Contrat de service », « auto-entrepreneur »…).
/// </summary>
public static class ContractTypes
{
    public const string LibelleContratService = "Contrat de service (auto-entrepreneur)";

    /// <summary>Libellé affiché d'un type.</summary>
    public static string Libelle(ContractType type) =>
        type == ContractType.ContratService ? LibelleContratService : type.ToString();

    /// <summary>La date de fin n'est obligatoire que pour un CDD, un stage ou un contrat ANAPEC.</summary>
    public static bool FinObligatoire(ContractType type) =>
        type is ContractType.CDD or ContractType.Stage or ContractType.ANAPEC;

    /// <summary>
    /// Type lu dans un texte de fichier RH, ou null s'il n'est pas reconnu. Un contrat passé en CDI
    /// (« CDD-CDI », « CI-Anapec/CDI ») est un CDI ; « CI-Anapec » / « Anapec-CI » un contrat ANAPEC.
    /// </summary>
    public static ContractType? DepuisTexte(string? texte)
    {
        var n = Normaliser(texte);
        if (n.Length == 0) return null;
        var mots = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var colle = n.Replace(" ", string.Empty);
        if (colle.Contains("contratdeservice") || colle.Contains("contratservice") || colle.Contains("autoentrepreneur")
            || colle.Contains("soustraitant") || mots.Contains("service") || mots.Contains("ae"))
            return ContractType.ContratService;
        if (mots.Contains("cdi")) return ContractType.CDI;
        if (colle.Contains("anapec") || mots.Contains("ci") || mots.Contains("idmaj")) return ContractType.ANAPEC;
        if (mots.Contains("cdd")) return ContractType.CDD;
        if (colle.Contains("stage") || colle.Contains("stagiaire")) return ContractType.Stage;
        return null;
    }

    private static string Normaliser(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var d = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
