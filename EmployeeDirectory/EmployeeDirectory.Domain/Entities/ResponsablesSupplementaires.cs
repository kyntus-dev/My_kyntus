using System.Text.Json;
using System.Text.Json.Serialization;

namespace EmployeeDirectory.Domain.Entities;

/// <summary>
/// v126 — Responsables ajoutés en plus du chef de projet, du superviseur et du référent technique principaux.
/// Le principal reste seul N+1 et rattachement des primes ; les ajoutés voient l'agent et peuvent agir sur lui
/// (congés, présences). Stocké en JSON dans une seule colonne (même format dans l'annuaire et le Planning) :
/// {"chefsDeProjet":[…],"superviseurs":[…],"referentsTechniques":[…]}.
/// </summary>
public sealed record ResponsablesSupplementaires
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public IReadOnlyList<Guid> ChefsDeProjet { get; init; } = Array.Empty<Guid>();
    public IReadOnlyList<Guid> Superviseurs { get; init; } = Array.Empty<Guid>();
    public IReadOnlyList<Guid> ReferentsTechniques { get; init; } = Array.Empty<Guid>();

    [JsonIgnore]
    public bool EstVide => ChefsDeProjet.Count == 0 && Superviseurs.Count == 0 && ReferentsTechniques.Count == 0;

    public bool Contient(Guid responsableId) =>
        responsableId != Guid.Empty
        && (ChefsDeProjet.Contains(responsableId) || Superviseurs.Contains(responsableId) || ReferentsTechniques.Contains(responsableId));

    /// <summary>Listes nettoyées : sans vide, sans doublon, sans le responsable principal du même rôle.</summary>
    public static ResponsablesSupplementaires Depuis(
        IEnumerable<Guid>? chefsDeProjet, IEnumerable<Guid>? superviseurs, IEnumerable<Guid>? referentsTechniques,
        Guid? chefDeProjetPrincipal = null, Guid? superviseurPrincipal = null, Guid? referentPrincipal = null)
    {
        static IReadOnlyList<Guid> Nettoyer(IEnumerable<Guid>? ids, Guid? principal) =>
            (ids ?? Enumerable.Empty<Guid>()).Where(id => id != Guid.Empty && id != principal).Distinct().ToList();
        return new ResponsablesSupplementaires
        {
            ChefsDeProjet = Nettoyer(chefsDeProjet, chefDeProjetPrincipal),
            Superviseurs = Nettoyer(superviseurs, superviseurPrincipal),
            ReferentsTechniques = Nettoyer(referentsTechniques, referentPrincipal),
        };
    }

    /// <summary>Lecture tolérante : colonne vide ou illisible → aucun responsable ajouté.</summary>
    public static ResponsablesSupplementaires Lire(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ResponsablesSupplementaires();
        try
        {
            var r = JsonSerializer.Deserialize<ResponsablesSupplementaires>(json, Json);
            return r is null ? new ResponsablesSupplementaires() : Depuis(r.ChefsDeProjet, r.Superviseurs, r.ReferentsTechniques);
        }
        catch (JsonException)
        {
            return new ResponsablesSupplementaires();
        }
    }

    /// <summary>Valeur de la colonne (null quand il n'y a personne).</summary>
    public string? EnJson() => EstVide ? null : JsonSerializer.Serialize(this, Json);
}
