using System.Globalization;
using System.Text;

namespace Planning.Infrastructure.Services.Encadrement;

/// <summary>
/// v116 — Qui voit et qui modifie quoi dans le planning managérial. Règles pures (testables) :
/// <list type="bullet">
/// <item><b>Trois plannings</b> : Encadrement (n° 0 : chefs de projet, superviseurs, référents techniques),
/// Formation (n° -1 : formateurs, équipe formation) et Qualité (n° -2 : qualiticiens).</item>
/// <item><b>Vue globale</b> (tous les plannings, toutes les lignes) : Admin, RH, Audit, et les comptes
/// qui ont « Voir les périmètres des autres encadrants ». Sinon, dans le planning Encadrement, chacun ne
/// voit que sa ligne et celles des personnes de son périmètre (cellules et services en commun).</item>
/// <item><b>Lignes des chefs de projet et des superviseurs</b> : l'Admin seul les modifie.</item>
/// <item><b>Lignes des référents techniques</b> : l'Admin, et les chefs de projet et superviseurs de leur
/// périmètre (rotation automatique à la génération).</item>
/// <item><b>Formation et Qualité</b> : l'Admin et les superviseurs que l'Admin désigne responsables du
/// planning ; les membres le consultent.</item>
/// <item><b>RH</b> : consultation seulement. Générer, publier, configurer le planning Encadrement :
/// l'Admin.</item>
/// <item><b>v177 — Équipes</b> : l'Admin voit et modifie tout ; un chef de projet (RP) consulte les équipes de
/// tous les contrats, en entier ; il modifie ses équipes et, ailleurs, les lignes de rang inférieur de son
/// périmètre (celui du tableau de présence). Il ajoute à son équipe les superviseurs et référents de ce même
/// périmètre.</item>
/// </list>
/// </summary>
public static class DroitsManagerial
{
    public const int Encadrement = 0;
    public const int Formation = -1;
    public const int Qualite = -2;

    public static readonly int[] Plannings = [Encadrement, Formation, Qualite];

    public static bool EstPlanning(int numero) => numero is Encadrement or Formation or Qualite || EstEquipe(numero);

    /// <summary>v147 — Numéros des équipes managériales (créées par l'Admin) : -10, -11…</summary>
    public const int PremiereEquipe = -10;

    /// <summary>v147 — Planning d'une équipe managériale (RP et superviseur responsables).</summary>
    public static bool EstEquipe(int numero) => numero <= PremiereEquipe;

    /// <summary>
    /// v149 — Plannings automatiques (Encadrement, Formation, Qualité) retirés : chaque responsable crée son
    /// équipe. Leurs données restent en base ; ils ne sont plus proposés ni ouverts.
    /// </summary>
    public static bool EstRetire(int numero) => numero is Encadrement or Formation or Qualite;

    /// <summary>v149 — Créer une équipe : l'Admin, un chef de projet (RP) ou un superviseur.</summary>
    public static bool CreeEquipe(Lecteur l) =>
        EstAdmin(l) || CategorieDe(l.Role) is Categorie.ChefDeProjet or Categorie.Superviseur;

    /// <summary>v149 — Renommer, supprimer une équipe, désigner ses responsables : l'Admin ou ses responsables.</summary>
    public static bool GereEquipe(Lecteur l, int equipe) =>
        EstEquipe(equipe) && (EstAdmin(l) || l.Responsable.Contains(equipe));

    /// <summary>
    /// v149 — Personne qu'un responsable peut mettre dans son équipe : rang inférieur au sien (RP : superviseurs,
    /// référents, formateurs, qualiticiens ; superviseur : référents, formateurs, qualiticiens). L'Admin : tous.
    /// Le périmètre est vérifié à part (données).
    /// </summary>
    public static bool PeutAjouter(Lecteur l, Categorie membre) =>
        membre != Categorie.Autre && (EstAdmin(l) || Rang(membre) < Rang(CategorieDe(l.Role)));

    /// <summary>v147 — Rang d'une catégorie : chef de projet 3, superviseur 2, référent 1, autres 0.</summary>
    public static int Rang(Categorie c) => c switch
    {
        Categorie.ChefDeProjet => 3,
        Categorie.Superviseur => 2,
        Categorie.Referent => 1,
        _ => 0,
    };

    public static string Nom(int planning) => planning switch
    {
        Formation => "Formation",
        Qualite => "Qualité",
        _ => "Encadrement",
    };

    public enum Categorie { Autre, ChefDeProjet, Superviseur, Referent, Formation, Qualite }

    public static Categorie CategorieDe(string? role) => Cle(role) switch
    {
        "rp" or "chefdeprojet" => Categorie.ChefDeProjet,
        "superviseur" or "manager" => Categorie.Superviseur,
        "referenttechnique" or "coach" => Categorie.Referent,
        "formateur" or "equipeformation" => Categorie.Formation,
        "qualiticien" => Categorie.Qualite,
        _ => Categorie.Autre,
    };

    /// <summary>Planning où une personne de ce rôle a sa ligne (null : aucun).</summary>
    public static int? PlanningDe(string? role) => CategorieDe(role) switch
    {
        Categorie.ChefDeProjet or Categorie.Superviseur or Categorie.Referent => Encadrement,
        Categorie.Formation => Formation,
        Categorie.Qualite => Qualite,
        _ => null,
    };

    /// <summary>
    /// Lecteur : <see cref="Perimetre"/> = sous-services de sa cellule et de ses responsabilités ;
    /// <see cref="Responsable"/> = plannings Formation / Qualité dont l'Admin l'a désigné responsable ;
    /// <see cref="MembreDe"/> = plannings où il a sa ligne.
    /// </summary>
    public sealed record Lecteur(
        int? Id,
        string? Role,
        bool Global,
        IReadOnlySet<int> Perimetre,
        IReadOnlySet<int> Responsable,
        IReadOnlySet<int> MembreDe);

    public static bool EstAdmin(Lecteur l) => Cle(l.Role) == "admin";

    public static bool VoitPlanning(Lecteur l, int planning)
    {
        if (l.Global || EstAdmin(l) || l.MembreDe.Contains(planning) || l.Responsable.Contains(planning)) return true;
        // v177 : un chef de projet (RP) consulte les plannings managériaux de tous les contrats (lecture) ;
        // il ne modifie que ceux de son périmètre (voir ModifieLigne).
        if (EstEquipe(planning) && CategorieDe(l.Role) == Categorie.ChefDeProjet) return true;
        return PlanningDe(l.Role) == planning;
    }

    /// <summary>Planning Encadrement : sa ligne et celles de son périmètre. Formation / Qualité : toutes.</summary>
    public static bool VoitLigne(Lecteur l, int planning, int userId, IReadOnlySet<int> perimetreMembre) =>
        l.Global || EstAdmin(l) || planning != Encadrement || userId == l.Id || perimetreMembre.Overlaps(l.Perimetre);

    /// <summary>
    /// v146 — Planning Encadrement, selon le rang : un superviseur voit sa ligne et les référents de son
    /// périmètre ; un chef de projet (RP) sa ligne, les superviseurs et les référents de son périmètre ;
    /// l'Admin et la vue globale voient tout. Les autres rôles : règle v116 inchangée.
    /// </summary>
    public static bool VoitLigne(Lecteur l, int planning, int userId, IReadOnlySet<int> perimetreMembre, Categorie membre)
    {
        // v147 : équipe — un membre voit sa ligne et celles de rang inférieur.
        // v177 : l'Admin, la vue globale, les responsables de l'équipe et les chefs de projet (RP) la voient en
        // entier (ex. un RP voit tout le planning des RP, et les équipes des autres contrats). Ce qu'ils peuvent
        // modifier dépend de ModifieLigne.
        if (EstEquipe(planning))
            return l.Global || EstAdmin(l) || l.Responsable.Contains(planning) || userId == l.Id
                || CategorieDe(l.Role) == Categorie.ChefDeProjet
                || Rang(membre) < Rang(CategorieDe(l.Role));
        if (l.Global || EstAdmin(l) || planning != Encadrement || userId == l.Id) return true;
        if (!perimetreMembre.Overlaps(l.Perimetre)) return false;
        return CategorieDe(l.Role) switch
        {
            Categorie.Superviseur => membre == Categorie.Referent,
            Categorie.ChefDeProjet => membre is Categorie.Superviseur or Categorie.Referent,
            _ => true,
        };
    }

    /// <summary>
    /// v177 — Équipe : l'Admin et les responsables de l'équipe modifient toutes ses lignes ; un chef de projet ou un
    /// superviseur modifie aussi les lignes de rang inférieur au sien des personnes de son périmètre
    /// (<paramref name="dansPerimetre"/> : même périmètre que le tableau de présence). Les autres plannings : règle v116.
    /// </summary>
    public static bool ModifieLigne(Lecteur l, int planning, Categorie membre, IReadOnlySet<int> perimetreMembre, bool dansPerimetre)
    {
        if (!EstEquipe(planning)) return ModifieLigne(l, planning, membre, perimetreMembre);
        if (EstAdmin(l) || l.Responsable.Contains(planning)) return true;
        return dansPerimetre
            && CategorieDe(l.Role) is Categorie.ChefDeProjet or Categorie.Superviseur
            && Rang(membre) < Rang(CategorieDe(l.Role));
    }

    public static bool ModifieLigne(Lecteur l, int planning, Categorie membre, IReadOnlySet<int> perimetreMembre)
    {
        if (EstAdmin(l)) return true;
        if (planning != Encadrement) return l.Responsable.Contains(planning);
        return CategorieDe(l.Role) is Categorie.ChefDeProjet or Categorie.Superviseur
            && membre == Categorie.Referent
            && perimetreMembre.Overlaps(l.Perimetre);
    }

    /// <summary>Générer, publier, dépublier.</summary>
    public static bool Genere(Lecteur l, int planning) =>
        EstAdmin(l) || (planning != Encadrement && l.Responsable.Contains(planning));

    /// <summary>Horaires, minimums, membres, horaires fixes.</summary>
    public static bool Configure(Lecteur l, int planning) => Genere(l, planning);

    /// <summary>Responsables des plannings Formation et Qualité : désignés par l'Admin.</summary>
    public static bool DesigneResponsables(Lecteur l, int planning) =>
        EstEquipe(planning) ? GereEquipe(l, planning) : EstAdmin(l) && planning != Encadrement;

    /// <summary>
    /// Brouillon visible : vue globale, gestion du planning, et chefs de projet / superviseurs (ils
    /// corrigent les référents avant publication).
    /// </summary>
    public static bool VoitBrouillon(Lecteur l, int planning) =>
        l.Global || Genere(l, planning)
        || (planning == Encadrement && CategorieDe(l.Role) is Categorie.ChefDeProjet or Categorie.Superviseur);

    /// <summary>
    /// Membre accepté dans ce planning (selon son rôle). v147 : une équipe reçoit l'encadrement (chefs de projet,
    /// superviseurs, référents techniques). v149 : et les formateurs et qualiticiens (équipe de leur superviseur).
    /// </summary>
    public static bool AccepteMembre(int planning, string? role) =>
        EstEquipe(planning) ? PlanningDe(role) is not null : PlanningDe(role) == planning;

    /// <summary>Responsable possible d'un planning Formation / Qualité : un superviseur.</summary>
    public static bool PeutEtreResponsable(string? role) => CategorieDe(role) == Categorie.Superviseur;

    /// <summary>v147 — Responsable possible : d'une équipe, un chef de projet (RP) ou un superviseur.</summary>
    public static bool PeutEtreResponsable(int planning, string? role) =>
        EstEquipe(planning)
            ? CategorieDe(role) is Categorie.ChefDeProjet or Categorie.Superviseur
            : PeutEtreResponsable(role);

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
}
