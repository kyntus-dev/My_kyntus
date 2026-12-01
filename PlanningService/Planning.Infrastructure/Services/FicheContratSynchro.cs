using System.Globalization;
using Planning.Application.Employes;
using Planning.Domain.Entities;

namespace Planning.Infrastructure.Services;

/// <summary>
/// v104 — Le fichier RH de référence met aussi à jour le contrat de chaque employé (écran Contrats) :
/// <list type="bullet">
/// <item><b>type</b> : le « Type Contrat » du fichier des salariés (CDI, CDD, CI-Anapec, CDD-CDI…) ;
/// toute personne du fichier des entrepreneurs (sous-traitant) passe en « Contrat de service
/// (auto-entrepreneur) » ;</item>
/// <item><b>date de début</b> : la date d'embauche du fichier (salariés) ou la date d'entrée
/// (entrepreneurs), à défaut la date d'ancienneté ;</item>
/// <item>sans contrat dans l'application, un contrat est créé (date de fin = date de sortie du fichier).</item>
/// </list>
/// Le contrat concerné est le plus récent de la personne. Chaque changement est journalisé avec l'import
/// (annulable) ; la date de début reste modifiable à la main dans la fiche, le prochain import la remet à
/// la valeur du fichier.
/// </summary>
public static class FicheContratSynchro
{
    public const string ChampType = "contrat.type";
    public const string ChampDebut = "contrat.debut";
    public const string ChampCreation = "contrat.creation";
    public const int AlerteParDefaut = 15;

    /// <summary>Contrat attendu d'après une ligne du fichier.</summary>
    public sealed record Cible(ContractType Type, DateOnly Debut, DateOnly? Fin);

    public static bool EstChampContrat(string champ) => champ is ChampType or ChampDebut or ChampCreation;

    public static string? Libelle(string champ) => champ switch
    {
        ChampType => "Contrat — type",
        ChampDebut => "Contrat — date de début",
        ChampCreation => "Contrat créé",
        _ => null,
    };

    /// <summary>Contrat attendu, ou null si le fichier ne permet pas de le connaître (type ou date absents).</summary>
    public static Cible? CibleDepuis(FicheReference.Valeurs v)
    {
        var sousTraitant = TypesEmploye.Normaliser(v.TypeEmploye) == TypesEmploye.SousTraitant;
        var type = sousTraitant ? ContractType.ContratService : ContractTypes.DepuisTexte(v.TypeContrat);
        var debut = sousTraitant
            ? v.DateEntree ?? v.DateAnciennete ?? v.DateEmbauche
            : v.DateEmbauche ?? v.DateAnciennete ?? v.DateEntree;
        return type is { } t && debut is { } d ? new Cible(t, d, v.DateSortie) : null;
    }

    /// <summary>Ce qui changerait sur le contrat le plus récent (aperçu de l'analyse ; rien n'est écrit).</summary>
    public static List<FicheReference.Modification> Comparer(Contract? actuel, Cible cible)
    {
        var res = new List<FicheReference.Modification>();
        if (actuel is null)
        {
            res.Add(new(ChampCreation, Libelle(ChampCreation)!, null, Resume(cible)));
            return res;
        }
        if (actuel.Type != cible.Type)
            res.Add(new(ChampType, Libelle(ChampType)!, ContractTypes.Libelle(actuel.Type), ContractTypes.Libelle(cible.Type)));
        if (DateOnly.FromDateTime(actuel.StartDate) != cible.Debut)
            res.Add(new(ChampDebut, Libelle(ChampDebut)!, D(DateOnly.FromDateTime(actuel.StartDate)), D(cible.Debut)));
        return res;
    }

    /// <summary>
    /// Applique la cible : met à jour le contrat le plus récent ou en crée un (à ajouter au contexte par
    /// l'appelant). Les valeurs journalisées sont techniques (nom du type, date ISO) pour l'annulation.
    /// </summary>
    public static (List<FicheReference.Modification> Modifications, Contract? Cree) Appliquer(
        int userId, Contract? actuel, Cible cible, DateOnly aujourdhui)
    {
        var modifs = new List<FicheReference.Modification>();
        var maintenant = DateTime.UtcNow;
        if (actuel is null)
        {
            var essai = ProbationParDefaut(cible.Type);
            var finEssai = essai > 0 ? cible.Debut.AddDays(essai) : (DateOnly?)null;
            var statut = cible.Fin is { } f && f <= aujourdhui ? ContractStatus.Expire
                : finEssai is { } fe && fe > aujourdhui ? ContractStatus.EnPeriodeEssai
                : ContractStatus.Actif;
            var cree = new Contract
            {
                UserId = userId,
                Type = cible.Type,
                Status = statut,
                StartDate = Jour(cible.Debut),
                EndDate = cible.Fin is { } fin ? Jour(fin) : null,
                ProbationDays = essai,
                ProbationEndDate = finEssai is { } x ? Jour(x) : null,
                AlertThresholdDays = AlerteParDefaut,
                Notes = $"Créé par le fichier RH du {aujourdhui:dd/MM/yyyy}.",
                CreatedAt = maintenant,
                UpdatedAt = maintenant,
            };
            modifs.Add(new(ChampCreation, Libelle(ChampCreation)!, null, Resume(cible)));
            return (modifs, cree);
        }

        if (actuel.Type != cible.Type)
        {
            modifs.Add(new(ChampType, Libelle(ChampType)!, actuel.Type.ToString(), cible.Type.ToString()));
            actuel.Type = cible.Type;
            var essai = ProbationParDefaut(cible.Type);
            actuel.ProbationDays = essai;
            if (essai == 0)
            {
                actuel.ProbationEndDate = null;
                if (actuel.Status == ContractStatus.EnPeriodeEssai) actuel.Status = ContractStatus.Actif;
            }
        }
        var debut = DateOnly.FromDateTime(actuel.StartDate);
        if (debut != cible.Debut)
        {
            modifs.Add(new(ChampDebut, Libelle(ChampDebut)!, D(debut), D(cible.Debut)));
            actuel.StartDate = Jour(cible.Debut);
        }
        if (modifs.Count > 0)
        {
            if (actuel.ProbationDays is > 0)
                actuel.ProbationEndDate = Jour(DateOnly.FromDateTime(actuel.StartDate).AddDays(actuel.ProbationDays.Value));
            actuel.UpdatedAt = maintenant;
        }
        return (modifs, null);
    }

    /// <summary>Annulation d'un changement de type ou de date : seulement si personne ne l'a modifié depuis.</summary>
    public static bool Restaurer(Contract contrat, string champ, string? avant, string? apres)
    {
        switch (champ)
        {
            case ChampType when contrat.Type.ToString() == apres && Enum.TryParse<ContractType>(avant, out var t):
                contrat.Type = t;
                contrat.ProbationDays = ProbationParDefaut(t);
                contrat.UpdatedAt = DateTime.UtcNow;
                return true;
            case ChampDebut when D(DateOnly.FromDateTime(contrat.StartDate)) == apres
                                 && DateOnly.TryParseExact(avant, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
                contrat.StartDate = Jour(d);
                if (contrat.ProbationDays is > 0) contrat.ProbationEndDate = Jour(d.AddDays(contrat.ProbationDays.Value));
                contrat.UpdatedAt = DateTime.UtcNow;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Valeurs lisibles d'un changement journalisé (nom du type → libellé, date ISO → jj/mm/aaaa).</summary>
    public static FicheReference.Modification Lisible(FicheReference.Modification m)
    {
        string? L(string? v) => m.Cle switch
        {
            ChampType when Enum.TryParse<ContractType>(v, out var t) => ContractTypes.Libelle(t),
            ChampDebut when DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            _ => v,
        };
        return m with { Ancienne = L(m.Ancienne), Nouvelle = L(m.Nouvelle) };
    }

    /// <summary>Période d'essai par défaut (mêmes valeurs que l'écran Contrats).</summary>
    public static int ProbationParDefaut(ContractType type) => type switch
    {
        ContractType.CDI => 90,
        ContractType.CDD => 30,
        ContractType.Stage => 15,
        _ => 0,
    };

    private static string Resume(Cible c) =>
        $"{ContractTypes.Libelle(c.Type)} à partir du {c.Debut:dd/MM/yyyy}" + (c.Fin is { } f ? $" (fin {f:dd/MM/yyyy})" : string.Empty);

    private static DateTime Jour(DateOnly d) => DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
