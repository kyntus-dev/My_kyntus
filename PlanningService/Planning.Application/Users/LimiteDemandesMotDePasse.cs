using System.Collections.Concurrent;

namespace Planning.Application.Users;

/// <summary>
/// Correctif du 10/12 — Limite des demandes « mot de passe oublié ».
/// <para>
/// Par adresse : une demande toutes les 5 minutes (évite de recevoir plusieurs mots de passe d'affilée).
/// Par poste (adresse IP réelle) : jusqu'à 10 demandes par quart d'heure. Avant ce correctif, la limite par
/// poste était d'une demande toutes les 5 minutes et lisait l'adresse de la passerelle, la même pour tout
/// le monde : une seule personne de l'entreprise pouvait faire la demande toutes les 5 minutes, les
/// autres recevaient le message « envoyé » sans rien recevoir.
/// </para>
/// </summary>
public sealed class LimiteDemandesMotDePasse
{
    public static readonly TimeSpan DelaiParAdresse = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan FenetreParPoste = TimeSpan.FromMinutes(15);
    public const int MaxParPoste = 10;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _parAdresse = new();
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _parPoste = new();
    private readonly object _verrou = new();

    /// <summary>Instance partagée par le service (la limite vaut pour tout le processus).</summary>
    public static LimiteDemandesMotDePasse Partagee { get; } = new();

    /// <summary>Vrai si la demande est acceptée (et alors comptée).</summary>
    public bool Autoriser(string email, string? ip, DateTimeOffset maintenant)
    {
        var cleAdresse = (email ?? string.Empty).Trim().ToLowerInvariant();
        var clePoste = string.IsNullOrWhiteSpace(ip) ? "?" : ip.Trim();

        lock (_verrou)
        {
            if (_parAdresse.Count > 5000) _parAdresse.Clear();
            if (_parPoste.Count > 5000) _parPoste.Clear();

            if (_parAdresse.TryGetValue(cleAdresse, out var derniere) && maintenant - derniere < DelaiParAdresse)
                return false;

            var file = _parPoste.GetOrAdd(clePoste, _ => new Queue<DateTimeOffset>());
            while (file.Count > 0 && maintenant - file.Peek() >= FenetreParPoste)
                file.Dequeue();
            if (file.Count >= MaxParPoste)
                return false;

            file.Enqueue(maintenant);
            _parAdresse[cleAdresse] = maintenant;
            return true;
        }
    }

    /// <summary>
    /// Adresse du poste : la première de X-Forwarded-For (ajoutée par l'écran de connexion et transmise
    /// par la passerelle), sinon l'adresse de la connexion.
    /// </summary>
    public static string? AdresseDuPoste(string? xForwardedFor, string? adresseConnexion)
    {
        var premiere = (xForwardedFor ?? string.Empty).Split(',')[0].Trim();
        return premiere.Length > 0 ? premiere : adresseConnexion;
    }
}
