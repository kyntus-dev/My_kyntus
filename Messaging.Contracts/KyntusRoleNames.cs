namespace Kyntus.Messaging.Contracts;

/// <summary>
/// Helpers de compatibilité pendant et après le renommage des rôles (Phase 2A).
/// </summary>
public static class KyntusRoleNames
{
    public const string Pilote = "Pilote";
    public const string Employee = "Employee";
    public const string ReferentTechnique = "Référent technique";
    public const string Coach = "Coach";
    public const string ChefDeProjet = "Chef de projet";
    public const string Rp = "RP";
    public const string Superviseur = "Superviseur";
    public const string Manager = "Manager";
    public const string Qualiticien = "Qualiticien";
    /// <summary>Cellule IT : saisit ses horaires dans le planning IT.</summary>
    public const string Ingenieur = "Ingénieur";
    /// <summary>Cellule IT : saisit ses horaires dans le planning IT.</summary>
    public const string SupportIt = "Support IT";
    // Lot 2 (v160) : rôles d'administration et transverses, pour ne plus les écrire à la main.
    public const string Admin = "Admin";
    public const string Rh = "RH";
    public const string Audit = "Audit";
    public const string Formateur = "Formateur";
    public const string EquipeFormation = "EquipeFormation";

    /// <summary>Rôles de la cellule IT (planning IT partagé).</summary>
    public static bool IsEquipeIt(string? role) =>
        string.Equals(role, Ingenieur, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, "Ingenieur", StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, SupportIt, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, "SupportIT", StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, "Support_IT", StringComparison.OrdinalIgnoreCase);

    public static bool IsSupportManager(string? role) =>
        string.Equals(role, Manager, StringComparison.OrdinalIgnoreCase);

    public static bool IsSuperviseur(string? role) =>
        string.Equals(role, Superviseur, StringComparison.OrdinalIgnoreCase);

    public static bool IsQualiticien(string? role) =>
        string.Equals(role, Qualiticien, StringComparison.OrdinalIgnoreCase);

    public static bool IsPilote(string? role) =>
        string.Equals(role, Employee, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, Pilote, StringComparison.OrdinalIgnoreCase);

    public static bool IsReferentTechnique(string? role) =>
        string.Equals(role, Coach, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, ReferentTechnique, StringComparison.OrdinalIgnoreCase);

    public static bool IsChefDeProjet(string? role) =>
        string.Equals(role, Rp, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, ChefDeProjet, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// v139 — Rang hiérarchique, pour le périmètre tiré des fiches : 0 agent (pilote, qualiticien, autres),
    /// 1 référent technique, 2 superviseur / manager, 3 chef de projet, 4 direction / RH / admin.
    /// Une fiche n'élargit le périmètre d'un responsable que vers un rang inférieur au sien.
    /// </summary>
    public static int RangHierarchique(string? role)
    {
        var r = role?.Trim();
        if (string.IsNullOrEmpty(r)) return 0;
        if (string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "SuperAdmin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "RH", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "DRH", StringComparison.OrdinalIgnoreCase)
            || r.StartsWith("Administrateur", StringComparison.OrdinalIgnoreCase)
            || r.StartsWith("Direct", StringComparison.OrdinalIgnoreCase))
            return 4;
        if (IsChefDeProjet(r)) return 3;
        if (IsSuperviseur(r) || IsSupportManager(r)) return 2;
        if (IsReferentTechnique(r)) return 1;
        return 0;
    }

    public static string NormalizePlanningRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return Employee;
        if (IsPilote(role)) return Pilote;
        if (IsReferentTechnique(role)) return ReferentTechnique;
        if (IsChefDeProjet(role)) return ChefDeProjet;
        if (IsSupportManager(role)) return Manager;
        if (IsSuperviseur(role)) return Superviseur;
        if (string.Equals(role, Ingenieur, StringComparison.OrdinalIgnoreCase) || string.Equals(role, "Ingenieur", StringComparison.OrdinalIgnoreCase)) return Ingenieur;
        if (IsEquipeIt(role)) return SupportIt;
        return role;
    }
}
