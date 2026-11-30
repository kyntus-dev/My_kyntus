namespace Glpi.API.Donnees;

/// <summary>Un ticket GLPI hors corbeille, tel que lu (aucune donnée sur le demandeur).</summary>
public sealed record TicketGlpi(
    int Id,
    string Titre,
    DateTime Creation,
    DateTime? Resolution,
    DateTime? Cloture,
    int Statut,
    int Type,
    int CategorieId,
    int LieuId);

/// <summary>Un passage d'un ticket au statut « résolu » (5) ou « clos » (6), d'après l'historique GLPI.</summary>
public sealed record PassageStatut(int TicketId, int NouveauStatut, int? AuteurId, DateTime Date);

/// <summary>
/// Photographie de GLPI, relue toutes les N minutes en lecture seule ; tous les calculs du tableau de bord
/// se font sur elle, en mémoire, sans solliciter GLPI à chaque affichage.
/// </summary>
public sealed class Instantane
{
    public required IReadOnlyList<TicketGlpi> Tickets { get; init; }
    public required IReadOnlyDictionary<int, string> Categories { get; init; }
    public required IReadOnlyDictionary<int, string> Lieux { get; init; }
    /// <summary>Membres du groupe Support IT : identifiant GLPI → nom affiché.</summary>
    public required IReadOnlyDictionary<int, string> MembresSupport { get; init; }
    public required IReadOnlyList<PassageStatut> Passages { get; init; }
    /// <summary>Techniciens attribués (acteur de type 2) par ticket : repli quand l'historique ne dit rien.</summary>
    public required IReadOnlyDictionary<int, int[]> Attribues { get; init; }
    public required DateTime LuLe { get; init; }
}
