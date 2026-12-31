namespace Planning.Application.DTOs.Planning;

/// <summary>v219 — Horaire fixe d'un agent (heures « HH:mm »). Samedi vide = rotation habituelle.</summary>
public class HoraireFixeAgentDto
{
    public int UserId { get; set; }
    public string HeureDebut { get; set; } = string.Empty;
    public string HeureFin { get; set; } = string.Empty;
    public string? SamediDebut { get; set; }
    public string? SamediFin { get; set; }
}

public sealed record HoraireFixeAgentOptionDto(int UserId, string Nom);

/// <summary>Horaire du modèle de la cellule, proposé dans la liste.</summary>
public sealed record HoraireFixeCreneauDto(string Label, string Debut, string Fin, bool Samedi);

/// <summary>v219 — Horaires fixes d'une cellule, avec ses agents et ses horaires pour la saisie.</summary>
public sealed record HorairesFixesCelluleDto(
    int SubServiceId,
    IReadOnlyList<HoraireFixeAgentOptionDto> Agents,
    IReadOnlyList<HoraireFixeCreneauDto> Creneaux,
    IReadOnlyList<HoraireFixeAgentDto> Horaires);

/// <summary>Liste complète de la cellule : un agent absent de la liste reprend la rotation.</summary>
public class SaveHorairesFixesDto
{
    public List<HoraireFixeAgentDto> Horaires { get; set; } = new();
}
