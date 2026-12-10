using Kyntus.Messaging.Contracts;

namespace Planning.Infrastructure.Services.Presence;

/// <summary>
/// v146 — Vue commune du tableau des présences (chef de projet / RP, superviseur) : tous les pilotes de
/// l'entreprise ; hors pilotes, seulement les personnes de son périmètre et de rang inférieur — un superviseur
/// voit ses référents techniques (et l'équipe formation / qualité qu'il encadre), un RP ses superviseurs et
/// référents. Jamais un égal ni un supérieur, même dans son périmètre. L'Admin et la vue globale : inchangés.
/// </summary>
public static class VueCommunePresences
{
    public static bool Garder(string? roleLecteur, string? roleLigne, bool dansPerimetre)
    {
        if (string.IsNullOrWhiteSpace(roleLigne) || KyntusRoleNames.IsPilote(roleLigne)) return true;
        if (!dansPerimetre) return false;
        if (KyntusRoleNames.IsSuperviseur(roleLecteur) || KyntusRoleNames.IsChefDeProjet(roleLecteur))
            return KyntusRoleNames.RangHierarchique(roleLigne) < KyntusRoleNames.RangHierarchique(roleLecteur);
        return true;
    }
}
