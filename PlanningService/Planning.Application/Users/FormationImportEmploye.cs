using Planning.Application.DTOs;
using Planning.Application.Presence;

namespace Planning.Application.Users;

/// <summary>
/// v114 — Formation d'une ligne du fichier RH (import « agents en formation »).
/// <para>
/// Ce que dit la ligne l'emporte ; à défaut, les réglages du lot (« Tous en formation » et son type).
/// La date de fin prévue, absente du fichier, vaut la date de début + 1 mois.
/// </para>
/// </summary>
public static class FormationImportEmploye
{
    public readonly record struct Formation(bool EnFormation, string? Type, DateOnly? Debut, DateOnly? FinPrevue);

    public static Formation Resoudre(LigneImportEmployeDto ligne, ImportEmployesRequest lot)
    {
        var enFormation = ligne.EnFormation ?? lot.EnFormation;
        if (!enFormation)
            return new Formation(false, null, null, null);

        var type = TypesFormation.Normaliser(ligne.TypeFormation) ?? TypesFormation.Normaliser(lot.TypeFormation);
        var debut = ligne.DateDebutFormation ?? DateOnly.FromDateTime(lot.HireDate.Date);
        var fin = ligne.DateFinFormationPrevue ?? FinPrevue(debut);
        return new Formation(true, type, debut, fin);
    }

    /// <summary>Fin de formation prévue : un mois après le début (31/01 → 28 ou 29/02).</summary>
    public static DateOnly FinPrevue(DateOnly debut) => debut.AddMonths(1);
}
