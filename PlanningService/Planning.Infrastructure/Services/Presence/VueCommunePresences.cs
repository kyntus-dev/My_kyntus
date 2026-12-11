using Kyntus.Messaging.Contracts;

namespace Planning.Infrastructure.Services.Presence;

/// <summary>
/// v146 — Vue commune du tableau des présences (chef de projet / RP, superviseur) : tous les pilotes de
/// l'entreprise ; hors pilotes, seulement les personnes de son périmètre.
/// v148 — Règle stricte par rôle (et non plus par rang) : un superviseur ne voit, hors pilotes, que les
/// référents techniques de son périmètre ; un RP que les superviseurs et référents techniques de son périmètre.
/// Ni qualiticien, ni formateur, ni autre RP, ni RH. L'Admin (et les RH) : tout, inchangé.
/// </summary>
public static class VueCommunePresences
{
    /// <summary>Lecteurs concernés : RP / chef de projet et superviseur, même dotés d'une portée globale.</summary>
    public static bool ConcerneVueCommune(string? roleLecteur) =>
        KyntusRoleNames.IsChefDeProjet(roleLecteur) || KyntusRoleNames.IsSuperviseur(roleLecteur);

    public static bool Garder(string? roleLecteur, string? roleLigne, bool dansPerimetre)
    {
        if (string.IsNullOrWhiteSpace(roleLigne) || KyntusRoleNames.IsPilote(roleLigne)) return true;
        if (!dansPerimetre) return false;
        if (KyntusRoleNames.IsSuperviseur(roleLecteur))
            return KyntusRoleNames.IsReferentTechnique(roleLigne);
        if (KyntusRoleNames.IsChefDeProjet(roleLecteur))
            return KyntusRoleNames.IsSuperviseur(roleLigne) || KyntusRoleNames.IsReferentTechnique(roleLigne);
        return true;
    }
}
