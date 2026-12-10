using System.Globalization;
using System.Text;

namespace Planning.Application.Presence;

/// <summary>
/// v125 — Une journée du calendrier de présence HTEL (API v2_api_commentaires.php), telle que lue.
/// </summary>
public sealed record JourneeHtel(
    DateOnly Date,
    string? AbsenceCode,
    string? AbsenceLibelle,
    bool AbsencePartielle,
    string? Commentaire,
    string? CommentaireProduction,
    string? CommentaireIndicateur,
    ElementPaieHtel? ElementPaie,
    IReadOnlyList<string> Autorisations,
    IReadOnlyList<string> Signalements,
    IReadOnlyList<string> Autres,
    string? SaisiPar,
    DateTime? SaisiLe);

/// <summary>Élément de paie d'une journée HTEL (libellé et montant tels que fournis).</summary>
public sealed record ElementPaieHtel(string Libelle, decimal Montant, string? Commentaire);

/// <summary>Ce que la journée HTEL devient dans le tableau des présences (une ligne PresenceJours).</summary>
public sealed record PresenceHtelCible(
    string? Code,
    bool RetardAutorise,
    bool RetardPauseAutorise,
    string? MotifAutorisation,
    string? Commentaire,
    bool AbsencePartielle,
    string Auteur,
    DateTime? SaisiLe,
    string? CodeInconnu);

/// <summary>Manquement (Avertissements) ou élément variable de paie (ElementsVariablesPaie) repris de HTEL.</summary>
public sealed record SuiviHtelCible(string Type, decimal Montant, string Commentaire);

/// <summary>
/// v125 — Reprise de l'historique du calendrier de présence HTEL dans les tableaux MyKyntus (règles pures, testées).
/// <list type="bullet">
/// <item>Motif d'absence : le code HTEL est repris s'il existe dans la liste du service paie (P, ABS, AM, CP, REC…).
/// Un code inconnu n'est jamais deviné : la journée garde son calcul et le code est écrit dans le commentaire.</item>
/// <item>« formation » (sans absence) → FOR. Autorisations « retard_autorise » / « retard_pause_autorise » → cases
/// Retard / Pause autorisés, motif tiré du commentaire. Les autres marques restent lisibles dans le commentaire.</item>
/// <item>Signalements → manquements « … (HTEL) » ; élément de paie → élément variable « … (HTEL) ».</item>
/// <item>Toute ligne reprise porte l'auteur « HTEL · &lt;saisi_par&gt; » : c'est ce qui la distingue d'une saisie
/// MyKyntus, qui n'est jamais modifiée. Une ligne reprise puis modifiée dans MyKyntus devient une saisie MyKyntus.</item>
/// </list>
/// </summary>
public static class HistoriqueHtel
{
    public const string Auteur = "HTEL";
    public const string SuffixeType = " (HTEL)";

    /// <summary>Ligne écrite par la reprise HTEL (et jamais retouchée dans MyKyntus).</summary>
    public static bool EstReprise(string? auteur) =>
        auteur is not null && (auteur == Auteur || auteur.StartsWith(Auteur + " · ", StringComparison.Ordinal));

    /// <summary>
    /// « HTEL · ideal · 01/10/2026 15:33 » : auteur et heure de la saisie dans HTEL, tels que fournis (heure du
    /// serveur HTEL, sans conversion).
    /// </summary>
    public static string NomAuteur(string? saisiPar, DateTime? saisiLe = null)
    {
        var nom = Auteur;
        if (!string.IsNullOrWhiteSpace(saisiPar)) nom += " · " + saisiPar.Trim();
        if (saisiLe is DateTime le) nom += " · " + le.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        return Tronquer(nom, 120)!;
    }

    /// <summary>
    /// Ligne du tableau des présences pour une journée HTEL ; null si la journée n'y apporte rien (ex. seulement un
    /// signalement). <paramref name="sousContrat"/> = false : comme une saisie MyKyntus, ni motif ni autorisation
    /// hors contrat, seul le commentaire est gardé.
    /// </summary>
    public static PresenceHtelCible? VersPresence(JourneeHtel j, bool sousContrat = true)
    {
        var codeHtel = Normaliser(j.AbsenceCode);
        string? code = null;
        string? inconnu = null;
        if (codeHtel is not null)
        {
            if (PresenceCodes.EstValide(codeHtel)) code = codeHtel;
            else inconnu = codeHtel;
        }

        var autres = j.Autres.Select(Normaliser).Where(a => a is not null).Select(a => a!).ToList();
        if (code is null && inconnu is null && autres.Any(a => a.Equals("FORMATION", StringComparison.OrdinalIgnoreCase)))
            code = PresenceCodes.Formation;

        var autorisations = j.Autorisations.Select(Normaliser).Where(a => a is not null).Select(a => a!.ToLowerInvariant()).ToList();
        var retard = autorisations.Contains("retard_autorise");
        var pause = autorisations.Contains("retard_pause_autorise");

        var notes = new List<string>();
        Ajouter(notes, j.Commentaire);
        if (!string.IsNullOrWhiteSpace(j.CommentaireProduction)) notes.Add("Production : " + j.CommentaireProduction.Trim());
        if (!string.IsNullOrWhiteSpace(j.CommentaireIndicateur)) notes.Add("Indicateur : " + j.CommentaireIndicateur.Trim());
        if (inconnu is not null)
            notes.Add($"[HTEL : motif « {inconnu}{(string.IsNullOrWhiteSpace(j.AbsenceLibelle) ? "" : " — " + j.AbsenceLibelle.Trim())} » non repris]");
        var autresAutorisations = autorisations.Where(a => a is not ("retard_autorise" or "retard_pause_autorise")).ToList();
        if (autresAutorisations.Count > 0) notes.Add("[HTEL autorisation : " + string.Join(", ", autresAutorisations.Select(Lisible)) + "]");
        var autresMarques = autres.Where(a => !(a.Equals("FORMATION", StringComparison.OrdinalIgnoreCase) && code == PresenceCodes.Formation)).ToList();
        if (autresMarques.Count > 0) notes.Add("[HTEL : " + string.Join(", ", autresMarques.Select(Lisible)) + "]");

        var partielle = j.AbsencePartielle;
        if (!sousContrat)
        {
            code = null;
            retard = pause = partielle = false;
        }
        var commentaire = Tronquer(notes.Count == 0 ? null : string.Join(" | ", notes), 1000);
        var motif = retard || pause ? Tronquer(MotifAutorisation(j.Commentaire) ?? "Autorisé dans HTEL", 300) : null;

        if (code is null && !retard && !pause && !partielle && commentaire is null) return null;
        return new PresenceHtelCible(code, retard, pause, motif, commentaire, partielle, NomAuteur(j.SaisiPar, j.SaisiLe), j.SaisiLe,
            sousContrat ? inconnu : null);
    }

    /// <summary>Un manquement par signalement HTEL (« avertissement » → « Avertissement (HTEL) »).</summary>
    public static IReadOnlyList<SuiviHtelCible> VersManquements(JourneeHtel j)
    {
        var texte = Tronquer(FirstNonEmpty(j.CommentaireProduction, j.Commentaire, j.CommentaireIndicateur) ?? "Signalé dans HTEL", 1000)!;
        return j.Signalements.Select(Normaliser).Where(s => s is not null).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(s => new SuiviHtelCible(TypeHtel(s!), 0, texte))
            .ToList();
    }

    /// <summary>Élément variable de paie repris tel quel (libellé « … (HTEL) », montant fourni).</summary>
    public static SuiviHtelCible? VersEvp(JourneeHtel j)
    {
        if (j.ElementPaie is not { } e || string.IsNullOrWhiteSpace(e.Libelle)) return null;
        var texte = Tronquer(FirstNonEmpty(e.Commentaire, j.Commentaire) ?? "Repris de HTEL", 1000)!;
        return new SuiviHtelCible(TypeHtel(e.Libelle), e.Montant, texte);
    }

    /// <summary>Motif d'une autorisation : le texte après « autorisé : » (« Retard autorisé : Légalisation Contrat »).</summary>
    public static string? MotifAutorisation(string? commentaire)
    {
        if (string.IsNullOrWhiteSpace(commentaire)) return null;
        var i = commentaire.IndexOf("autorisé", StringComparison.OrdinalIgnoreCase);
        if (i >= 0)
        {
            var deuxPoints = commentaire.IndexOf(':', i);
            if (deuxPoints >= 0 && deuxPoints + 1 < commentaire.Length)
            {
                var motif = commentaire[(deuxPoints + 1)..].Trim();
                if (motif.Length > 0) return motif;
            }
        }
        return commentaire.Trim();
    }

    /// <summary>Résumé lisible d'une ligne (exemples « avant / après » du rapport).</summary>
    public static string Resume(string? code, bool retard, bool pause, bool partielle, string? commentaire)
    {
        var parts = new List<string>();
        if (code is not null)
        {
            var libelle = PresenceCodes.Tous.FirstOrDefault(c => c.Code == code)?.Libelle;
            parts.Add(libelle is null ? code : $"{code} ({libelle})");
        }
        if (retard) parts.Add("retard autorisé");
        if (pause) parts.Add("pause autorisée");
        if (partielle) parts.Add("absence partielle");
        if (!string.IsNullOrWhiteSpace(commentaire)) parts.Add($"« {Tronquer(commentaire, 90)} »");
        return parts.Count == 0 ? "aucune saisie" : string.Join(", ", parts);
    }

    private static string TypeHtel(string brut) => Tronquer(Lisible(brut) + SuffixeType, 60)!;

    /// <summary>« retard_pause_autorise » → « Retard pause autorise ».</summary>
    private static string Lisible(string brut)
    {
        var t = brut.Replace('_', ' ').Trim();
        return t.Length == 0 ? t : char.ToUpper(t[0], CultureInfo.GetCultureInfo("fr-FR")) + t[1..];
    }

    private static string? Normaliser(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static void Ajouter(List<string> notes, string? texte)
    {
        if (!string.IsNullOrWhiteSpace(texte)) notes.Add(texte.Trim());
    }

    private static string? FirstNonEmpty(params string?[] valeurs) =>
        valeurs.Select(Normaliser).FirstOrDefault(v => v is not null);

    private static string? Tronquer(string? s, int max)
    {
        if (s is null) return null;
        s = s.Trim();
        if (s.Length <= max) return s;
        var sb = new StringBuilder(s[..(max - 1)].TrimEnd());
        sb.Append('…');
        return sb.ToString();
    }
}

/// <summary>Bilan d'une reprise (aperçu ou appliquée).</summary>
public sealed record ImportPresencesHtelRapport(
    int Annee,
    bool Appliquee,
    DateTime Le,
    int AgentsHtel,
    int AgentsRattaches,
    int JourneesHtel,
    int JoursCrees,
    int JoursMisAJour,
    int JoursRetires,
    int JoursDejaSaisisMyKyntus,
    int JoursHorsContrat,
    int JoursPaieValidee,
    int ManquementsAjoutes,
    int ManquementsRetires,
    int EvpAjoutes,
    int EvpRetires,
    IReadOnlyList<AgentHtelNonRattache> NonRattaches,
    IReadOnlyList<CodeHtelInconnu> CodesInconnus,
    IReadOnlyList<ExemplePresenceHtel> Exemples,
    IReadOnlyList<string> Erreurs);

public sealed record AgentHtelNonRattache(int HtelId, string Nom, int Journees, string Raison);

public sealed record CodeHtelInconnu(string Code, string? Libelle, int Journees);

/// <summary>Exemple « avant / après » d'une journée reprise.</summary>
public sealed record ExemplePresenceHtel(string Agent, DateOnly Jour, string Avant, string Apres);

public sealed record AnnulationPresencesHtelRapport(int Annee, int Jours, int Manquements, int Evp, int JoursPaieValidee);
