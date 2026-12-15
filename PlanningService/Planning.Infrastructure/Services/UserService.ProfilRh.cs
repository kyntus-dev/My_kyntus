using System.Security.Claims;
using Kyntus.Iam;
using Kyntus.Identity.Jwt;
using Kyntus.Messaging.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Messaging.Publishers;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Security;
using Planning.Application.DTOs;
using Planning.Application.Abstractions;
using Planning.Application.Users;
using Planning.Domain.Entities;

using Planning.Application.Abstractions.EmployeeImport;

namespace Planning.Infrastructure.Services;

// Lot 4 (v165) : partie « ProfilRh » de UserService, déplacée telle quelle depuis UserService.cs.
public partial class UserService
{
    private async Task UpsertLocalHrProfileAsync(
        int userId,
        Guid? chefDeProjetId,
        Guid? superviseurId,
        Guid? referentTechniqueId,
        UserHrProfileDto? dto,
        int? niveauExpertiseMetier,
        ResponsablesSupplementairesDto? supplementaires = null)
    {
        if (dto is null
            && !chefDeProjetId.HasValue
            && !superviseurId.HasValue
            && !referentTechniqueId.HasValue
            && !niveauExpertiseMetier.HasValue
            && supplementaires is null)
            return;

        var profile = _context.UserHrProfiles.Local.FirstOrDefault(p => p.UserId == userId)
            ?? await _context.UserHrProfiles.FirstOrDefaultAsync(p => p.UserId == userId);

        var inserted = false;
        if (profile is null)
        {
            profile = new UserHrProfile { UserId = userId };
            _context.UserHrProfiles.Add(profile);
            inserted = true;
        }

        ApplyHrProfileFields(
            profile,
            chefDeProjetId,
            superviseurId,
            referentTechniqueId,
            dto,
            niveauExpertiseMetier);

        // v126 : responsables ajoutés (null = inchangés) ; le principal de chaque rôle n'y figure jamais.
        if (supplementaires is not null)
            profile.ResponsablesSupplementaires = ResponsablesSupplementaires.Depuis(
                supplementaires.ChefsDeProjet, supplementaires.Superviseurs, supplementaires.ReferentsTechniques,
                profile.ChefDeProjetId, profile.SuperviseurId, profile.ReferentTechniqueId).EnJson();

        // SaveChanges est global au DbContext : un User encore en Added (course Directory)
        // ferait échouer tout le chunk avec « See the inner exception » / IX_Users_Email.
        foreach (var entry in _context.ChangeTracker.Entries<User>().ToList())
        {
            if (entry.State == EntityState.Added)
                entry.State = EntityState.Detached;
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (inserted && IsUniqueConstraintViolation(ex))
        {
            // Course avec DirectoryEmployee*ProjectionConsumer : le profil a été créé en parallèle.
            _context.Entry(profile).State = EntityState.Detached;
            profile = await _context.UserHrProfiles.FirstOrDefaultAsync(p => p.UserId == userId)
                ?? throw new InvalidOperationException(
                    $"Profil RH concurrent introuvable après conflit pour UserId={userId}.");
            ApplyHrProfileFields(
                profile,
                chefDeProjetId,
                superviseurId,
                referentTechniqueId,
                dto,
                niveauExpertiseMetier);
            await _context.SaveChangesAsync();
            _logger.LogInformation(
                "Profil RH {UserId} récupéré après conflit de clé (projection Directory concurrente).",
                userId);
        }
    }

    private static void ApplyHrProfileFields(
        UserHrProfile profile,
        Guid? chefDeProjetId,
        Guid? superviseurId,
        Guid? referentTechniqueId,
        UserHrProfileDto? dto,
        int? niveauExpertiseMetier)
    {
        if (chefDeProjetId.HasValue) profile.ChefDeProjetId = chefDeProjetId;
        if (superviseurId.HasValue) profile.SuperviseurId = superviseurId;
        if (referentTechniqueId.HasValue) profile.ReferentTechniqueId = referentTechniqueId;
        if (niveauExpertiseMetier.HasValue) profile.NiveauExpertiseMetier = niveauExpertiseMetier;

        if (dto is not null)
        {
            profile.DateNaissance = dto.DateNaissance;
            profile.VilleNaissance = dto.VilleNaissance;
            profile.Nationalite = dto.Nationalite;
            profile.NumeroCarteAutoentrepreneur = dto.NumeroCarteAutoentrepreneur;
            profile.Sexe = dto.Sexe;
            profile.SituationFamiliale = dto.SituationFamiliale;
            profile.NombreEnfants = dto.NombreEnfants;
            profile.Cin = dto.Cin;
            profile.Adresse = dto.Adresse;
            profile.EmailPersonnel = dto.EmailPersonnel;
            profile.Telephone1 = dto.Telephone1;
            profile.TelephoneUrgence = dto.TelephoneUrgence;
            profile.RelationUrgence = dto.RelationUrgence;
            profile.Rib = dto.Rib;
            profile.ImmatriculationInterne = dto.ImmatriculationInterne;
            profile.ImmatriculationCnss = dto.ImmatriculationCnss;
            profile.DateEntree = dto.DateEntree;
            profile.DateEmbauche = dto.DateEmbauche;
            profile.DateAnciennete = dto.DateAnciennete;
            profile.DateSortie = dto.DateSortie;
            profile.DateEvolutionPoste = dto.DateEvolutionPoste;
            profile.AncienPoste = dto.AncienPoste;
            profile.AncienService = dto.AncienService;
            profile.NiveauScolaire = dto.NiveauScolaire;
            profile.IntitulesEtudes = dto.IntitulesEtudes;
            profile.ChangerEnFormation(dto.EnFormation, DateOnly.FromDateTime(DateTime.UtcNow));
            // v48 : type de formation (contractuel / non contractuel) — vidé dès la fin de formation.
            profile.TypeFormation = dto.EnFormation ? Planning.Application.Presence.TypesFormation.Normaliser(dto.TypeFormation) : null;
            profile.DateDebutFormation = dto.DateDebutFormation;
            profile.DateFinFormationPrevue = dto.DateFinFormationPrevue;
            // v63 : champs du fichier RH — null = non transmis (anciens écrans, imports) : inchangés.
            if (dto.Poste is not null) profile.Poste = Nettoye(dto.Poste, 160);
            if (dto.TypeContrat is not null) profile.TypeContrat = Nettoye(dto.TypeContrat, 60);
            if (dto.NumeroBox is not null) profile.NumeroBox = Nettoye(dto.NumeroBox, 40);
            // v64 : type d'employé explicite ; une valeur non reconnue ne remplace pas la valeur connue.
            if (dto.TypeEmploye is not null)
                profile.TypeEmploye = TypesEmploye.Normaliser(dto.TypeEmploye) ?? profile.TypeEmploye ?? TypesEmploye.Code(profile);
            if (dto.CarteImmatriculation is not null) profile.CarteImmatriculation = Nettoye(dto.CarteImmatriculation, 32);
            if (dto.NumeroPasseport is not null) profile.NumeroPasseport = Nettoye(dto.NumeroPasseport, 32);
        }

        profile.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static string? Nettoye(string valeur, int max)
    {
        var t = valeur.Trim();
        return t.Length == 0 ? null : t.Length <= max ? t : t[..max];
    }
}
