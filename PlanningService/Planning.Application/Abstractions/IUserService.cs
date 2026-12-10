namespace Planning.Application.Abstractions;

using Planning.Application.DTOs;

public interface IUserService
{
    Task<List<UserDto>> GetAllUsersAsync();
    Task<List<UserDto>> GetUsersForSupervisorAsync(
        int authUserId,
        CancellationToken ct = default);
    Task<bool> CanSupervisorAccessUserAsync(
        int authUserId,
        int targetUserId,
        CancellationToken ct = default);
    /// <summary>
    /// v130 — Vrai si la fiche de l'agent désigne ce responsable comme chef de projet, superviseur ou référent ajouté
    /// (v126) : il voit la fiche (lecture). L'implémentation par défaut refuse.
    /// </summary>
    Task<bool> EstResponsableAjouteAsync(int authUserId, int targetUserId, CancellationToken ct = default) =>
        Task.FromResult(false);
    Task<bool> CanSupervisorAccessSubServiceAsync(
        int authUserId,
        int subServiceId,
        CancellationToken ct = default);
    Task<List<UserDto>> GetUsersBySubServiceAsync(int subServiceId);
    Task<UserDto?> GetUserByIdAsync(int id);
    Task<UserDto?> GetUserByGuidAsync(Guid employeeGuid);
    Task<UserDto> CreateUserAsync(CreateUserDto dto);
    Task<UserDto> CreateUserFromImportAsync(CreateUserFromImportDto dto);
    Task<ResetPasswordResultDto?> ResetPasswordAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// v135 — « Mot de passe oublié » : nouveau mot de passe (renvoyé pour l'e-mail) à changer dès la connexion.
    /// L'implémentation par défaut garde le comportement d'avant (changement conseillé, pas imposé).
    /// </summary>
    Task<ResetPasswordResultDto?> ReinitialiserAvecChangementImposeAsync(int userId, CancellationToken ct = default) =>
        ResetPasswordAsync(userId, ct);
    Task<ResetPasswordsByGroupResultDto> ResetPasswordsByGroupAsync(
        ResetPasswordsByGroupRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Insert Planning + Auth batch pour un chunk déjà créé dans Directory (sans check-email Directory).
    /// </summary>
    Task<IReadOnlyList<ImportChunkCreateResultDto>> CreateUsersFromImportChunkAsync(
        IReadOnlyList<ImportChunkCreateItemDto> items,
        CancellationToken ct = default);

    Task<UserDto?> UpdateUserAsync(int id, UpdateUserDto dto);
    /// <summary>
    /// Désactive (sortie) ou réactive un collaborateur. Aucune suppression : le compte ne peut plus
    /// se connecter, il disparaît des listes de travail, et tout son historique reste en base.
    /// </summary>
    Task<bool> SetUserActiveAsync(int id, bool isActive, DateOnly? dateSortie = null, CancellationToken ct = default);

    /// <summary>
    /// Annule une création qui a échoué à mi-parcours (seul cas de suppression réelle) :
    /// refusé si le compte a été créé il y a plus de 30 minutes.
    /// </summary>
    Task<bool> RollbackFailedCreationAsync(int id, CancellationToken ct = default);
    Task SyncMissingAuthUsersAsync();

    /// <summary>
    /// Pousse le rôle Planning courant vers Auth (JWT).
    /// À appeler après une projection d'affectation structurelle Directory → Planning.
    /// </summary>
    Task SyncUserRoleToAuthAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// Change le rôle d'un compte et le propage partout (connexion sans mot de passe, annuaire).
    /// Utilisé pour réaffecter les comptes d'un rôle supprimé.
    /// </summary>
    Task<bool> ChangerRoleAsync(int userId, int roleId, CancellationToken ct = default);

    Task<UserDto?> GetUserByAuthIdAsync(int authUserId);
    Task<UserDto?> GetUserByEmailAsync(string email);
    Task<UserDto?> GetOrLinkUserForAuthAsync(int authUserId, string? email);
    /// <summary>
    /// Résout l'employé Planning lié au JWT Auth ; crée une fiche minimale si absente
    /// (ex. compte RH seed Auth sans seed Planning).
    /// </summary>
    Task<UserDto?> GetOrEnsureUserForAuthAsync(
        int authUserId,
        string? email,
        string? authRole,
        Guid? subjectId,
        CancellationToken ct = default);
    Task<bool> IsEmailUniqueAsync(string email, int? excludeId = null);

    /// <summary>v47 — Collaborateurs créés sans mail interne (adresse provisoire).</summary>
    Task<List<AgentSansMailDto>> ListerAgentsSansMailAsync(CancellationToken ct = default);

    /// <summary>v47 — Adresses réelles déjà prises (clé minuscule → nom du titulaire).</summary>
    Task<Dictionary<string, string>> ListerMailsUtilisesAsync(CancellationToken ct = default);

    /// <summary>
    /// v47 — Attribue son mail interne à un collaborateur créé sans adresse : annuaire et
    /// compte de connexion suivent. Renvoie le mot de passe provisoire si un compte est créé.
    /// </summary>
    Task<AttributionMailResultDto> AttribuerMailInterneAsync(
        int userId,
        string email,
        bool creerCompte,
        CancellationToken ct = default);

    /// <summary>v49 — Création en lot depuis le fichier RH (écran « Liaisons HTEL »).</summary>
    Task<ImportEmployesResultDto> ImporterEmployesAsync(
        ImportEmployesRequest request,
        CancellationToken ct = default);

    Task SyncAllEmployesToCongeAsync();
    Task<List<UserDto>> GetManagersBySubServiceAsync(int subServiceId, CancellationToken ct = default);
    Task<SetNewEmployeeStatusResultDto?> SetNewEmployeeStatusAsync(
        int id,
        SetNewEmployeeDto dto,
        CancellationToken ct = default);

    Task RollbackImportCreatedUserAsync(int planningUserId, CancellationToken ct = default);

    Task RollbackImportUpdatedUserAsync(
        int planningUserId,
        UpdateUserDto previousState,
        Dictionary<string, string?> previousCustomFields,
        CancellationToken ct = default);

    /// <summary>Change uniquement le rattachement cellule/service (sans toucher groupes samedi ni périmètres managés).</summary>
    Task RestoreSubServicePlacementAsync(int planningUserId, int subServiceId, CancellationToken ct = default);

    Task<UserDto?> UpdateContractualLevelAsync(
        int targetUserId,
        int level,
        Guid actorSubjectId,
        string actorRole,
        CancellationToken ct = default);

    /// <summary>
    /// Sortie complète après rejet de formation initiale : désactivation, date de sortie, sync Directory / Auth.
    /// </summary>
    Task<bool> ExitAfterInitialTrainingRejectionAsync(
        Guid employeeGuid,
        string reason,
        CancellationToken ct = default);

    /// <summary>
    /// Passage en production après validation RH Formation : clear EnFormation, expertise, sync Directory.
    /// </summary>
    Task<bool> CompleteInitialTrainingAsync(
        Guid employeeGuid,
        int niveauExpertiseMetier,
        DateOnly productionStartDate,
        CancellationToken ct = default);
}
