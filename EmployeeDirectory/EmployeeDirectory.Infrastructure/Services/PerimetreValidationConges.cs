using Kyntus.Messaging.Contracts;

namespace EmployeeDirectory.Infrastructure.Services;

/// <summary>
/// v215 — Validation des congés : chacun son périmètre inscrit dans l'Organisation RH, et rien d'autre.
/// <list type="bullet">
/// <item><b>Chef de projet</b> : son ou ses contrats (celui dont il est responsable, ceux des pôles où il est inscrit).
/// Une fiche d'un autre contrat qui le désigne n'ouvre plus la demande.</item>
/// <item><b>Superviseur, référent technique</b> : leurs pôles, leurs cellules, et la cellule de leurs unités. Une fiche
/// d'une autre cellule qui les désigne n'ouvre plus la demande.</item>
/// <item>Qualiticien et formateur : le superviseur désigné sur la fiche garde la demande, où qu'elle soit (c'est à lui
/// qu'elle est adressée, v145).</item>
/// </list>
/// Fonctions pures, testées. Elles ne font que restreindre le périmètre habituel, jamais l'élargir.
/// </summary>
public static class PerimetreValidationConges
{
    public sealed record Agent(Guid Id, string? Role, string? PoleId, string? CelluleId, string? ServiceId, Guid? ContratId, Guid? SuperviseurId);

    /// <param name="ContratsParPole">Contrats de chaque pôle (lien direct et jonction).</param>
    public sealed record Organisation(
        IReadOnlyDictionary<string, string> CelluleParService,
        IReadOnlyDictionary<string, string> PoleParCellule,
        IReadOnlyDictionary<string, HashSet<Guid>> ContratsParPole);

    private static string? Cellule(Agent a, Organisation o) =>
        !string.IsNullOrWhiteSpace(a.CelluleId) ? a.CelluleId
        : !string.IsNullOrWhiteSpace(a.ServiceId) && o.CelluleParService.TryGetValue(a.ServiceId, out var c) ? c : null;

    private static string? Pole(Agent a, Organisation o) =>
        Cellule(a, o) is { } c && o.PoleParCellule.TryGetValue(c, out var p) ? p
        : !string.IsNullOrWhiteSpace(a.PoleId) ? a.PoleId : null;

    /// <summary>L'agent est-il dans l'un de ces contrats ? Son pôle décide ; sans pôle rattaché à un contrat, sa fiche.</summary>
    public static bool DansContrats(Agent a, IReadOnlySet<Guid> contrats, Organisation o)
    {
        if (Pole(a, o) is not { } pole || !o.ContratsParPole.TryGetValue(pole, out var duPole) || duPole.Count == 0)
            return a.ContratId is { } fiche && contrats.Contains(fiche);
        // Pôle partagé par plusieurs contrats : la fiche départage.
        if (duPole.Count > 1 && a.ContratId is { } c && duPole.Contains(c)) return contrats.Contains(c);
        return duPole.Overlaps(contrats);
    }

    /// <summary>Pôles, cellules et unités inscrits d'un superviseur ou d'un référent (une unité ouvre sa cellule).</summary>
    public static bool DansNoeuds(Agent a, IReadOnlySet<string> noeuds, Organisation o)
    {
        var cellules = noeuds.Select(n => o.CelluleParService.TryGetValue(n, out var c) ? c : n).ToHashSet(StringComparer.Ordinal);
        return Cellule(a, o) is { } cellule && cellules.Contains(cellule)
               || Pole(a, o) is { } pole && noeuds.Contains(pole);
    }

    /// <summary>Demande adressée au superviseur de la fiche, quelle que soit la cellule (LeaveRoutingService, v145).</summary>
    public static bool AdresseeParLaFiche(Agent a, Guid acteur) =>
        a.SuperviseurId == acteur
        && (KyntusRoleNames.IsQualiticien(a.Role)
            || string.Equals(a.Role?.Trim(), KyntusRoleNames.Formateur, StringComparison.OrdinalIgnoreCase));

    /// <summary>Périmètre habituel (<paramref name="geres"/>) réduit à ce qui est inscrit.</summary>
    /// <param name="contrats">Chef de projet : ses contrats ; null pour les autres rôles.</param>
    /// <param name="noeuds">Superviseur, référent : leurs pôles, cellules et unités.</param>
    public static List<Guid> Restreindre(
        IEnumerable<Agent> geres, Guid acteur, IReadOnlySet<Guid>? contrats, IReadOnlySet<string> noeuds, Organisation o)
    {
        var liste = geres.ToList();
        // Rien d'inscrit : le périmètre habituel (ses fiches), sinon ses demandes n'auraient plus personne pour les voir.
        if (contrats is null ? noeuds.Count == 0 : contrats.Count == 0) return liste.Select(a => a.Id).ToList();
        return liste
            .Where(a => AdresseeParLaFiche(a, acteur) || (contrats is null ? DansNoeuds(a, noeuds, o) : DansContrats(a, contrats, o)))
            .Select(a => a.Id)
            .ToList();
    }
}
