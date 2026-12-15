using Kyntus.Messaging.Contracts;
using Planning.Infrastructure.Services;
using Xunit;

namespace Planning.UnitTests;

/// <summary>
/// Lot 3 (v161) — Noms de rôles et hiérarchie, socle de tous les périmètres (présences, pointage, réclamations…).
/// </summary>
public class RolesKyntusV161Tests
{
    /// <summary>
    /// Les constantes remplacent les rôles écrits à la main (lot 2, v160) : leurs valeurs doivent rester exactement
    /// celles enregistrées en base et dans les jetons de connexion.
    /// </summary>
    [Theory]
    [InlineData(KyntusRoleNames.Admin, "Admin")]
    [InlineData(KyntusRoleNames.Rh, "RH")]
    [InlineData(KyntusRoleNames.Audit, "Audit")]
    [InlineData(KyntusRoleNames.Rp, "RP")]
    [InlineData(KyntusRoleNames.ChefDeProjet, "Chef de projet")]
    [InlineData(KyntusRoleNames.Superviseur, "Superviseur")]
    [InlineData(KyntusRoleNames.Manager, "Manager")]
    [InlineData(KyntusRoleNames.ReferentTechnique, "Référent technique")]
    [InlineData(KyntusRoleNames.Coach, "Coach")]
    [InlineData(KyntusRoleNames.Pilote, "Pilote")]
    [InlineData(KyntusRoleNames.Employee, "Employee")]
    [InlineData(KyntusRoleNames.Qualiticien, "Qualiticien")]
    [InlineData(KyntusRoleNames.Formateur, "Formateur")]
    [InlineData(KyntusRoleNames.EquipeFormation, "EquipeFormation")]
    [InlineData(KyntusRoleNames.Ingenieur, "Ingénieur")]
    [InlineData(KyntusRoleNames.SupportIt, "Support IT")]
    public void Valeur_des_constantes_de_role(string constante, string attendu)
        => Assert.Equal(attendu, constante);

    [Theory]
    [InlineData("Admin", 4)]
    [InlineData("rh", 4)]
    [InlineData("SuperAdmin", 4)]
    [InlineData("Directeur des opérations", 4)]
    [InlineData("RP", 3)]
    [InlineData("Chef de projet", 3)]
    [InlineData("Superviseur", 2)]
    [InlineData("Manager", 2)]
    [InlineData("Référent technique", 1)]
    [InlineData("Coach", 1)]
    [InlineData("Pilote", 0)]
    [InlineData("Qualiticien", 0)]
    [InlineData(" ", 0)]
    [InlineData(null, 0)]
    public void Rang_hierarchique(string? role, int rang)
        => Assert.Equal(rang, KyntusRoleNames.RangHierarchique(role));

    [Theory]
    [InlineData(null, "Employee")]
    [InlineData("", "Employee")]
    [InlineData("pilote", "Pilote")]
    [InlineData("coach", "Référent technique")]
    [InlineData("rp", "Chef de projet")]
    [InlineData("manager", "Manager")]
    [InlineData("superviseur", "Superviseur")]
    [InlineData("Ingenieur", "Ingénieur")]
    [InlineData("SupportIT", "Support IT")]
    [InlineData("Qualiticien", "Qualiticien")]   // inconnu du planning : inchangé
    public void Normalisation_des_roles_du_planning(string? role, string attendu)
        => Assert.Equal(attendu, KyntusRoleNames.NormalizePlanningRole(role));

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("rh", true)]
    [InlineData("Audit", true)]
    [InlineData("RP", false)]
    [InlineData("Superviseur", false)]
    [InlineData(null, false)]
    public void Reclamations_vues_en_totalite(string? role, bool attendu)
        => Assert.Equal(attendu, ReclamationPerimetre.VoitTout(role));
}
