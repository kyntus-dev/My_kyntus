using Kyntus.Messaging.Contracts;

namespace Planning.Infrastructure.Services.Presence;

/// <summary>
/// v146 — Vue commune du tableau des présences (chef de projet / RP, superviseur) : tous les pilotes de
/// l'entreprise ; hors pilotes, seulement les personnes de son périmètre.
/// v148 — Règle stricte par rôle (et non plus par rang) : un superviseur ne voit, hors pilotes, que les
/// référents techniques de son périmètre ; un RP que les superviseurs et référents techniques de son périmètre.
/// Ni autre RP, ni RH. L'Admin (et les RH) : tout, inchangé.
/// v150 — Le superviseur voit aussi les qualiticiens et formateurs de son périmètre.
/// </summary>
public static class VueCommunePresences
{
    /// <summary>Lecteurs concernés : RP / chef de projet et superviseur, même dotés d'une portée globale.</summary>
    public static bool ConcerneVueCommune(string? roleLecteur) =>
        KyntusRoleNames.IsChefDeProjet(roleLecteur) || KyntusRoleNames.IsSuperviseur(roleLecteur);

    /// <summary>v150 — Qualiticien, formateur ou équipe formation.</summary>
    public static bool EstQualiteOuFormation(string? role)
    {
        if (KyntusRoleNames.IsQualiticien(role)) return true;
        var r = (role ?? string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty);
        return string.Equals(r, KyntusRoleNames.Formateur, StringComparison.OrdinalIgnoreCase)
               || string.Equals(r, KyntusRoleNames.EquipeFormation, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Garder(string? roleLecteur, string? roleLigne, bool dansPerimetre)
    {
        if (string.IsNullOrWhiteSpace(roleLigne) || KyntusRoleNames.IsPilote(roleLigne)) return true;
        if (!dansPerimetre) return false;
        // v150 : un superviseur voit aussi les qualiticiens et formateurs de son périmètre (ceux dont il est le
        // superviseur désigné, v145) — cas de Faycal.
        if (KyntusRoleNames.IsSuperviseur(roleLecteur))
            return KyntusRoleNames.IsReferentTechnique(roleLigne) || EstQualiteOuFormation(roleLigne);
        if (KyntusRoleNames.IsChefDeProjet(roleLecteur))
            return KyntusRoleNames.IsSuperviseur(roleLigne) || KyntusRoleNames.IsReferentTechnique(roleLigne);
        return true;
    }
}
