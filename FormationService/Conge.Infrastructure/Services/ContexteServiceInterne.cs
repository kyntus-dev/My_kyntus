namespace Conge.Infrastructure.Services;

/// <summary>
/// v121 — Portée (scope) d'une tâche de fond sans utilisateur connecté : l'annuaire est alors lu par les points
/// d'accès réservés au service Congés. Faux par défaut (requêtes HTTP ordinaires, jeton de l'utilisateur).
/// </summary>
public sealed class ContexteServiceInterne
{
    public bool Actif { get; set; }
}
