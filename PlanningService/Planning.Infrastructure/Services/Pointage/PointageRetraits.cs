namespace Planning.Infrastructure.Services.Pointage;

/// <summary>Lecture d'une période de ZKBio Time.</summary>
/// <param name="Ids">Identifiants renvoyés, y compris ceux d'une ligne illisible.</param>
/// <param name="Complete">Toutes les lignes annoncées par ZKBio Time (« count ») ont été reçues.</param>
public sealed record BioTimeLecture(IReadOnlyList<BioTimeTransaction> Transactions, IReadOnlySet<long> Ids, bool Complete);

/// <summary>
/// v216 — Pointages supprimés dans ZKBio Time : règles de retrait, en fonctions pures. Dans le doute, on garde :
/// un pointage retiré à tort fausserait une journée et la paie.
/// </summary>
public static class PointageRetraits
{
    /// <summary>Marge aux bords de la période relue.</summary>
    public static readonly TimeSpan Marge = TimeSpan.FromMinutes(5);

    public sealed record Connu(long Id, string EmpCode, DateTime PunchTime, DateTime? UploadTime);

    /// <summary>
    /// La lecture permet-elle de conclure à une suppression ? Non si elle est vide, incomplète, ou si ZKBio Time a
    /// renvoyé des pointages hors de la période demandée.
    /// </summary>
    public static bool Fiable(BioTimeLecture lecture, DateTime debut, DateTime fin) =>
        lecture.Complete
        && lecture.Transactions.Count > 0
        && lecture.Transactions.All(t => t.PunchTime >= debut - Marge && t.PunchTime <= fin + Marge);

    /// <summary>
    /// Pointages connus de la période que ZKBio Time ne renvoie plus. Une personne absente de ZKBio Time (départ, fiche
    /// supprimée) garde ses pointages : c'est elle qui a été retirée, pas son passage.
    /// </summary>
    public static List<Connu> Absents(
        IEnumerable<Connu> connus, BioTimeLecture lecture, DateTime debut, DateTime fin, IReadOnlySet<string>? codesExistants = null) =>
        connus
            .Where(p => p.PunchTime >= debut + Marge && p.PunchTime <= fin - Marge && !lecture.Ids.Contains(p.Id))
            .Where(p => codesExistants is null || codesExistants.Contains(p.EmpCode.Trim()))
            .ToList();

    /// <summary>
    /// Périodes relues une seconde fois avant de retirer un pointage : autour de son heure, et autour de son arrivée
    /// dans ZKBio Time quand la pointeuse l'a envoyé plus tard.
    /// </summary>
    public static IEnumerable<(DateTime Debut, DateTime Fin)> Verifications(Connu p)
    {
        var marge = TimeSpan.FromMinutes(1);
        yield return (p.PunchTime - marge, p.PunchTime + marge);
        if (p.UploadTime is { } envoi && (envoi - p.PunchTime).Duration() > marge)
            yield return (envoi - marge, envoi + marge);
    }
}
