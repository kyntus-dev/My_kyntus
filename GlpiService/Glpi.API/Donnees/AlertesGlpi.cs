using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Glpi.API.Donnees;

/// <summary>Envoi de mails des alertes GLPI (serveur réglé par Glpi__Smtp__…, propre à ce service).</summary>
public sealed class SmtpGlpi
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string User { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public bool EnableSsl { get; set; } = true;
}

/// <summary>Réglages fixes des alertes ; les destinataires et mots-clés se règlent depuis l'écran.</summary>
public sealed class AlertesGlpiOptions
{
    /// <summary>Fichier où sont gardés les réglages faits à l'écran et les tickets déjà signalés.</summary>
    public string Fichier { get; set; } = "/data/alertes-glpi.json";
    /// <summary>Nom exact du profil GLPI dont les tickets déclenchent une alerte.</summary>
    public string ProfilRh { get; set; } = "RH";
    /// <summary>Destinataire proposé au premier démarrage (modifiable ensuite depuis l'écran).</summary>
    public string DestinataireParDefaut { get; set; } = string.Empty;
    /// <summary>Les tickets créés il y a plus longtemps (service arrêté, par exemple) ne déclenchent pas de mail.</summary>
    public int AgeMaxHeures { get; set; } = 24;
}

public sealed class TicketEnAttente
{
    public int Id { get; set; }
    public int Essais { get; set; }
}

public sealed class AlerteJournal
{
    public DateTime Le { get; set; }
    public int TicketId { get; set; }
    public string Titre { get; set; } = string.Empty;
    public string Motifs { get; set; } = string.Empty;
    public bool Envoye { get; set; }
    public string Statut { get; set; } = string.Empty;
}

/// <summary>Ce qui est gardé dans le fichier des alertes (jamais dans GLPI).</summary>
public sealed class EtatAlertes
{
    public bool Active { get; set; } = true;
    public List<string> Destinataires { get; set; } = [];
    public List<string> MotsCles { get; set; } = [.. DetectionAlertes.MotsClesParDefaut];
    /// <summary>Plus grand numéro de ticket déjà examiné ; 0 = pas encore démarré (aucun mail pour l'existant).</summary>
    public int DernierIdTraite { get; set; }
    public List<TicketEnAttente> EnAttente { get; set; } = [];
    public List<AlerteJournal> Journal { get; set; } = [];
    public string? ModifiePar { get; set; }
    public DateTime? ModifieLe { get; set; }
}

/// <summary>Détails d'un ticket utiles à l'alerte, lus dans GLPI en lecture seule.</summary>
public sealed record DetailTicketAlerte(int Id, string Contenu, IReadOnlyList<string> Demandeurs, bool AuteurOuDemandeurRh, bool DemandeursConnus);

public sealed class EnvoiMailGlpi(IOptions<GlpiOptions> options)
{
    private SmtpGlpi S => options.Value.Smtp;

    public bool EstConfigure => !string.IsNullOrWhiteSpace(S.Host) && !string.IsNullOrWhiteSpace(Expediteur);

    public string Expediteur => string.IsNullOrWhiteSpace(S.From) ? S.User : S.From;

    public async Task EnvoyerAsync(IReadOnlyList<string> destinataires, string sujet, string html, string texte, CancellationToken ct)
    {
        if (!EstConfigure) throw new InvalidOperationException("Serveur mail non configuré.");
        using var message = new MailMessage
        {
            From = new MailAddress(Expediteur, "My Kyntus — Alertes GLPI"),
            Subject = sujet,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            Body = texte,
            IsBodyHtml = false,
        };
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html"));
        foreach (var d in destinataires) message.To.Add(d);
        using var client = new SmtpClient(S.Host, S.Port <= 0 ? 587 : S.Port)
        {
            EnableSsl = S.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 20000,
        };
        if (!string.IsNullOrWhiteSpace(S.User))
            client.Credentials = new NetworkCredential(S.User, S.Password);
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(ct);
        delai.CancelAfter(TimeSpan.FromSeconds(30));
        await client.SendMailAsync(message, delai.Token);
    }
}

/// <summary>
/// Alertes mail « à chaud » (v93d) : à chaque relecture de GLPI, les NOUVEAUX tickets sont examinés ; ceux
/// créés par un utilisateur au profil GLPI « RH », ou dont le titre / la description contient un mot-clé,
/// déclenchent un mail (un seul par ticket). GLPI n'est jamais modifié ; une erreur ici ne touche pas le tableau.
/// </summary>
public sealed class AlertesGlpi(
    LecteurGlpi lecteur, EnvoiMailGlpi mail, IOptions<GlpiOptions> options, ILogger<AlertesGlpi> logger)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly SemaphoreSlim _verrou = new(1, 1);
    private EtatAlertes? _etat;

    public DateTime? DerniereVerification { get; private set; }
    public string? DerniereErreur { get; private set; }
    public bool MailConfigure => mail.EstConfigure;
    public string Expediteur => mail.Expediteur;
    public string ProfilRh => options.Value.Alertes.ProfilRh;

    private string Fichier => options.Value.Alertes.Fichier;

    private EtatAlertes Charger()
    {
        if (_etat is not null) return _etat;
        try
        {
            if (File.Exists(Fichier))
                _etat = JsonSerializer.Deserialize<EtatAlertes>(File.ReadAllText(Fichier), Json);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Alertes GLPI : fichier de réglages illisible ({Type}), réglages par défaut.", ex.GetType().Name);
        }
        if (_etat is null)
        {
            _etat = new EtatAlertes();
            var defaut = options.Value.Alertes.DestinataireParDefaut;
            if (!string.IsNullOrWhiteSpace(defaut)) _etat.Destinataires.Add(defaut.Trim());
        }
        return _etat;
    }

    private void Enregistrer(EtatAlertes e)
    {
        try
        {
            var dossier = Path.GetDirectoryName(Fichier);
            if (!string.IsNullOrEmpty(dossier)) Directory.CreateDirectory(dossier);
            var tmp = Fichier + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(e, Json));
            File.Move(tmp, Fichier, overwrite: true);
        }
        catch (Exception ex)
        {
            // Réglages gardés en mémoire ; signalé à l'écran.
            DerniereErreur = "Réglages non enregistrés sur le disque : " + ex.GetType().Name;
            logger.LogWarning("Alertes GLPI : écriture de {Fichier} impossible : {Message}", Fichier, ex.Message);
        }
    }

    public async Task<EtatAlertes> CopieAsync(CancellationToken ct)
    {
        await _verrou.WaitAsync(ct);
        try
        {
            var e = Charger();
            return JsonSerializer.Deserialize<EtatAlertes>(JsonSerializer.Serialize(e, Json), Json)!;
        }
        finally { _verrou.Release(); }
    }

    public async Task<EtatAlertes> ReglerAsync(bool active, IReadOnlyList<string> destinataires, IReadOnlyList<string> motsCles, string par, CancellationToken ct)
    {
        await _verrou.WaitAsync(ct);
        try
        {
            var e = Charger();
            e.Active = active;
            e.Destinataires = [.. destinataires];
            e.MotsCles = [.. motsCles];
            e.ModifiePar = par;
            e.ModifieLe = DateTime.UtcNow;
            Enregistrer(e);
            logger.LogInformation("Alertes GLPI réglées par {Par} : {Etat}, {Nb} destinataire(s), {Mots} mot(s)-clé(s).",
                par, active ? "actives" : "désactivées", destinataires.Count, motsCles.Count);
            return JsonSerializer.Deserialize<EtatAlertes>(JsonSerializer.Serialize(e, Json), Json)!;
        }
        finally { _verrou.Release(); }
    }

    public Task EnvoyerTestAsync(IReadOnlyList<string> destinataires, string par, CancellationToken ct)
    {
        var texte = $"Ceci est un mail de test des alertes GLPI de My Kyntus, demandé par {par}.\n" +
                    "Si vous le recevez, l'envoi fonctionne.";
        var html = $"<p>{WebUtility.HtmlEncode(texte).Replace("\n", "<br>")}</p>";
        return mail.EnvoyerAsync(destinataires, "[GLPI] Test des alertes My Kyntus", html, texte, ct);
    }

    /// <summary>Appelé après chaque relecture réussie de GLPI.</summary>
    public async Task TraiterAsync(Instantane i, CancellationToken ct)
    {
        await _verrou.WaitAsync(ct);
        try
        {
            DerniereVerification = DateTime.UtcNow;
            var e = Charger();
            var maxId = i.Tickets.Count == 0 ? 0 : i.Tickets.Max(t => t.Id);

            // Inactif, sans destinataire, sans serveur mail, ou premier démarrage : on suit seulement le dernier
            // numéro, pour ne jamais envoyer de mails sur les tickets déjà existants.
            if (!e.Active || e.Destinataires.Count == 0 || !mail.EstConfigure || e.DernierIdTraite == 0)
            {
                if (e.DernierIdTraite < maxId || e.EnAttente.Count > 0)
                {
                    e.DernierIdTraite = Math.Max(e.DernierIdTraite, maxId);
                    e.EnAttente.Clear();
                    Enregistrer(e);
                }
                DerniereErreur = null;
                return;
            }

            var attente = e.EnAttente.ToDictionary(a => a.Id, a => a.Essais);
            TimeZoneInfo fuseau;
            try { fuseau = TimeZoneInfo.FindSystemTimeZoneById(options.Value.Fuseau); }
            catch (TimeZoneNotFoundException) { fuseau = TimeZoneInfo.Utc; }
            var limite = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, fuseau).AddHours(-Math.Max(1, options.Value.Alertes.AgeMaxHeures));
            var candidats = i.Tickets
                .Where(t => t.Id > e.DernierIdTraite || attente.ContainsKey(t.Id))
                .OrderBy(t => t.Id)
                .Take(100)
                .ToList();
            if (candidats.Count == 0)
            {
                DerniereErreur = null;
                return;
            }

            var details = await lecteur.LireDetailsAlertesAsync(candidats.Select(t => t.Id).ToArray(), ProfilRh, ct);
            var nouvelleAttente = new List<TicketEnAttente>();
            foreach (var t in candidats)
            {
                attente.TryGetValue(t.Id, out var essais);
                if (!details.TryGetValue(t.Id, out var d)) continue;
                var texte = DetectionAlertes.TexteBrut(d.Contenu);
                var mots = DetectionAlertes.MotsTrouves(DetectionAlertes.Normaliser(t.Titre + " " + texte), e.MotsCles);
                if (!d.AuteurOuDemandeurRh && mots.Count == 0)
                {
                    // GLPI enregistre les demandeurs juste après le ticket : on le revoit une fois au tour suivant.
                    if (!d.DemandeursConnus && essais < 1) nouvelleAttente.Add(new TicketEnAttente { Id = t.Id, Essais = essais + 1 });
                    continue;
                }
                if (t.Creation < limite) continue;

                var motifs = new List<string>();
                if (d.AuteurOuDemandeurRh) motifs.Add($"profil {ProfilRh}");
                motifs.AddRange(mots);
                var motifsTexte = string.Join(", ", motifs);
                try
                {
                    var (sujet, html, brut) = Composer(t, d, texte, motifs, i);
                    await mail.EnvoyerAsync(e.Destinataires, sujet, html, brut, ct);
                    Journaliser(e, t, motifsTexte, true, "Envoyé à " + string.Join(", ", e.Destinataires));
                    logger.LogInformation("Alerte GLPI envoyée : ticket #{Id} ({Motifs}).", t.Id, motifsTexte);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    logger.LogWarning("Alerte GLPI non envoyée (ticket #{Id}, essai {Essai}) : {Type} {Message}", t.Id, essais + 1, ex.GetType().Name, ex.Message);
                    if (essais + 1 < 10) nouvelleAttente.Add(new TicketEnAttente { Id = t.Id, Essais = essais + 1 });
                    else Journaliser(e, t, motifsTexte, false, "Échec de l'envoi : " + ex.Message);
                    DerniereErreur = "Envoi du mail impossible : " + ex.Message;
                }
            }
            e.DernierIdTraite = Math.Max(e.DernierIdTraite, candidats.Max(t => t.Id));
            e.EnAttente = nouvelleAttente;
            Enregistrer(e);
            if (nouvelleAttente.All(a => a.Essais <= 1)) DerniereErreur = null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // Par exemple une table GLPI différente de celle attendue : le tableau continue de fonctionner.
            DerniereErreur = "Vérification des alertes impossible : " + ex.GetType().Name;
            logger.LogWarning("Alertes GLPI : vérification impossible : {Type} {Message}", ex.GetType().Name, ex.Message);
        }
        finally { _verrou.Release(); }
    }

    private static void Journaliser(EtatAlertes e, TicketGlpi t, string motifs, bool envoye, string statut)
    {
        e.Journal.Insert(0, new AlerteJournal
        {
            Le = DateTime.UtcNow, TicketId = t.Id, Titre = t.Titre, Motifs = motifs, Envoye = envoye, Statut = statut,
        });
        if (e.Journal.Count > 50) e.Journal.RemoveRange(50, e.Journal.Count - 50);
    }

    private (string Sujet, string Html, string Texte) Composer(TicketGlpi t, DetailTicketAlerte d, string texte, IReadOnlyList<string> motifs, Instantane i)
    {
        var titre = t.Titre.Length > 120 ? t.Titre[..120] + "…" : t.Titre;
        var sujet = $"[GLPI] {string.Join(" · ", motifs)} — Ticket #{t.Id} : {titre}";
        var url = string.IsNullOrWhiteSpace(options.Value.UrlWeb)
            ? null
            : $"{options.Value.UrlWeb.TrimEnd('/')}/front/ticket.form.php?id={t.Id}";
        var categorie = i.Categories.TryGetValue(t.CategorieId, out var c) && c.Length > 0 ? c : "—";
        var demandeurs = d.Demandeurs.Count > 0 ? string.Join(", ", d.Demandeurs) : "—";
        var extrait = DetectionAlertes.Extrait(texte);
        var lignes = new (string, string)[]
        {
            ("Ticket", $"#{t.Id} — {t.Titre}"),
            ("Créé le", t.Creation.ToString("dd/MM/yyyy HH:mm")),
            ("Demandeur", demandeurs),
            ("Catégorie", categorie),
            ("Détecté", string.Join(", ", motifs)),
        };

        var b = new StringBuilder();
        b.Append("<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1f2937\">");
        b.Append("<p style=\"margin:0 0 12px\">Un nouveau ticket GLPI correspond aux critères d'alerte.</p>");
        b.Append("<table style=\"border-collapse:collapse\">");
        foreach (var (k, v) in lignes)
            b.Append($"<tr><td style=\"padding:4px 16px 4px 0;color:#6b7280\">{WebUtility.HtmlEncode(k)}</td><td style=\"padding:4px 0\"><strong>{WebUtility.HtmlEncode(v)}</strong></td></tr>");
        b.Append("</table>");
        if (extrait.Length > 0)
            b.Append($"<p style=\"margin:14px 0 4px;color:#6b7280\">Description</p><blockquote style=\"margin:0;padding:8px 12px;border-left:3px solid #d1d5db;background:#f9fafb\">{WebUtility.HtmlEncode(extrait)}</blockquote>");
        if (url is not null)
            b.Append($"<p style=\"margin:16px 0\"><a href=\"{WebUtility.HtmlEncode(url)}\" style=\"background:#2563eb;color:#fff;padding:8px 14px;border-radius:6px;text-decoration:none\">Ouvrir le ticket dans GLPI</a></p>");
        b.Append("<p style=\"margin:16px 0 0;color:#9ca3af;font-size:12px\">Mail automatique de My Kyntus (Dashboard GLPI › Alertes mail). Destinataires modifiables depuis cet écran.</p></div>");

        var brut = new StringBuilder("Un nouveau ticket GLPI correspond aux critères d'alerte.\n\n");
        foreach (var (k, v) in lignes) brut.Append($"{k} : {v}\n");
        if (extrait.Length > 0) brut.Append($"\nDescription :\n{extrait}\n");
        if (url is not null) brut.Append($"\nOuvrir dans GLPI : {url}\n");
        return (sujet, b.ToString(), brut.ToString());
    }
}
