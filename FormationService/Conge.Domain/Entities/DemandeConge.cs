using Conge.Domain.Enums;
using Conge.Domain.Events;
using Conge.Domain.Exceptions;

namespace Conge.Domain.Entities;

/// <summary>
/// Aggregate Root — Demande de congé.
/// Contient toute la logique métier relative à une demande.
/// </summary>
public class DemandeConge
{
    private readonly List<object> _domainEvents = new();
    private readonly List<DemandeCongeDecision> _decisions = new();

    public IReadOnlyCollection<object> DomainEvents => _domainEvents.AsReadOnly();
    public IReadOnlyCollection<DemandeCongeDecision> Decisions => _decisions.AsReadOnly();

    public Guid Id { get; private set; }
    public Guid EmployeId { get; private set; }
    /// <summary>Validateur historique (premier responsable / ManagerId snapshot) — compat.</summary>
    public Guid ManagerId { get; private set; }
    public TypeConge TypeConge { get; private set; }
    public TypeCongeExceptionnel? TypeExceptionnel { get; private set; }
    public DateTime DateDebut { get; private set; }
    public DateTime DateFin { get; private set; }
    public double NombreJours { get; private set; }
    public StatutDemande Statut { get; private set; }
    public string? Motif { get; private set; }
    public string? CommentaireManager { get; private set; }
    public string? CommentaireRh { get; private set; }
    public DateTime DateDemande { get; private set; }
    public DateTime? DateValidationSuperviseur { get; private set; }
    public DateTime? DateDecision { get; private set; }

    /// <summary>Nœud org sur lequel la validation superviseur s'applique (cellule préférée).</summary>
    public string? ValidationNodeId { get; private set; }
    public string? ValidationNodeLevel { get; private set; }
    public Guid? SuperviseurDecideurId { get; private set; }
    public Guid? RhDecideurId { get; private set; }

    // EF Core constructor
    private DemandeConge() { }

    /// <summary>
    /// Crée une demande de congé annuel.
    /// </summary>
    public static DemandeConge CreerCongeAnnuel(
        Guid employeId,
        Guid managerId,
        DateTime dateDebut,
        DateTime dateFin,
        SoldeConge solde,
        EmployeSnapshot employe,
        string? motif = null,
        StatutDemande statutInitial = StatutDemande.EnAttente,
        string? validationNodeId = null,
        string? validationNodeLevel = null,
        CalendrierSamedis? samedis = null)
    {
        if (!employe.EstEligibleCongeAnnuel(dateDebut))
        {
            var eligibleAt = employe.DateEligibiliteCongeAnnuel();
            throw new EligibiliteException(
                employeId,
                $"Le congé annuel ne peut commencer qu'à partir du {eligibleAt:dd/MM/yyyy} (6 mois d'ancienneté). La demande peut être déposée dès maintenant.");
        }

        // v199 — Un seul jour (début = fin) est accepté.
        if (dateDebut.Date > dateFin.Date)
            throw new ArgumentException("La date de début doit être antérieure ou égale à la date de fin.");

        if (dateDebut.Date < DateTime.UtcNow.Date)
            throw new ArgumentException("La date de début ne peut pas être dans le passé.");

        // v99 : dimanches, samedis non travaillés et jours fériés exclus.
        var nombreJours = PolitiqueConge.DecompterJours(dateDebut, dateFin, samedis).Jours;
        if (nombreJours <= 0 && dateDebut.Date == dateFin.Date)
            throw new ArgumentException("Ce jour n'est pas décompté (dimanche, samedi non travaillé ou jour férié) : choisissez un autre jour.");

        if (!solde.ASufficament(nombreJours))
            throw new SoldeInsuffisantException(employeId, nombreJours, solde.SoldeRestant);

        EnsureStatutInitial(statutInitial);

        var demande = new DemandeConge
        {
            Id = Guid.NewGuid(),
            EmployeId = employeId,
            ManagerId = managerId,
            TypeConge = TypeConge.Annuel,
            DateDebut = dateDebut,
            DateFin = dateFin,
            NombreJours = nombreJours,
            Statut = statutInitial,
            Motif = motif,
            DateDemande = DateTime.UtcNow,
            ValidationNodeId = NormalizeNode(validationNodeId),
            ValidationNodeLevel = NormalizeNode(validationNodeLevel)
        };

        demande._domainEvents.Add(new CongeDemandeEvent(demande.Id, employeId, managerId, TypeConge.Annuel, nombreJours));
        return demande;
    }

    /// <summary>
    /// v95 — Congé déjà pris, repris de l'historique HTEL (calendrier de présence) pour la période d'avant
    /// MyKyntus. Il entre directement « Validée » avec le nombre de jours déclaré dans HTEL : les règles de
    /// dépôt (date passée, ancienneté, solde suffisant, jours ouvrables recalculés) ne s'appliquent pas à
    /// un congé déjà pris. Aucun événement n'est émis : ni planning, ni présence, ni notification.
    /// </summary>
    public static DemandeConge ImporterHistoriqueHtel(
        Guid employeId,
        Guid managerId,
        DateTime dateDebut,
        DateTime dateFin,
        double nombreJours,
        string motif,
        Guid importeurId,
        string? importeurNom,
        string? commentaire = null)
    {
        if (nombreJours <= 0)
            throw new ArgumentException("Le nombre de jours doit être positif.");
        if (dateFin.Date < dateDebut.Date)
            throw new ArgumentException("La date de fin précède la date de début.");

        // Colonnes « timestamp with time zone » : dates enregistrées à minuit UTC, comme à la création.
        // Les dates viennent de HTEL (« yyyy-MM-dd », Kind=Unspecified) : sans cela, PostgreSQL refuse l'écriture.
        var debutUtc = DateTime.SpecifyKind(dateDebut.Date, DateTimeKind.Utc);
        var finUtc = DateTime.SpecifyKind(dateFin.Date, DateTimeKind.Utc);

        var demande = new DemandeConge
        {
            Id = Guid.NewGuid(),
            EmployeId = employeId,
            ManagerId = managerId,
            TypeConge = TypeConge.Annuel,
            DateDebut = debutUtc,
            DateFin = finUtc,
            NombreJours = nombreJours,
            Statut = StatutDemande.Validee,
            Motif = motif,
            DateDemande = debutUtc,
            DateDecision = DateTime.UtcNow,
            RhDecideurId = importeurId,
            // v119 : un congé HTEL à venir porte son propre commentaire.
            CommentaireRh = commentaire ?? "Repris de l'historique HTEL",
        };
        demande.AppendDecision(
            importeurId,
            importeurNom,
            "RH",
            DemandeCongeDecisionActions.ImportHtel,
            StatutDemande.Validee,
            StatutDemande.Validee,
            commentaire is null ? "Repris de l'historique HTEL (calendrier de présence)" : commentaire);
        return demande;
    }

    /// <summary>
    /// Crée une demande de congé exceptionnel.
    /// </summary>
    public static DemandeConge CreerCongeExceptionnel(
        Guid employeId,
        Guid managerId,
        TypeCongeExceptionnel typeExceptionnel,
        DateTime dateDebut,
        string? motif = null,
        StatutDemande statutInitial = StatutDemande.EnAttente,
        string? validationNodeId = null,
        string? validationNodeLevel = null)
    {
        var duree = PolitiqueConge.GetDureeExceptionnelle(typeExceptionnel);
        var dateFin = dateDebut.AddDays(duree - 1);

        EnsureStatutInitial(statutInitial);

        var demande = new DemandeConge
        {
            Id = Guid.NewGuid(),
            EmployeId = employeId,
            ManagerId = managerId,
            TypeConge = TypeConge.Exceptionnel,
            TypeExceptionnel = typeExceptionnel,
            DateDebut = dateDebut,
            DateFin = dateFin,
            NombreJours = duree,
            Statut = statutInitial,
            Motif = motif,
            DateDemande = DateTime.UtcNow,
            ValidationNodeId = NormalizeNode(validationNodeId),
            ValidationNodeLevel = NormalizeNode(validationNodeLevel)
        };

        demande._domainEvents.Add(new CongeDemandeEvent(demande.Id, employeId, managerId, TypeConge.Exceptionnel, duree));
        return demande;
    }

    public void AssignerNoeudValidation(string? validationNodeId, string? validationNodeLevel)
    {
        ValidationNodeId = NormalizeNode(validationNodeId);
        ValidationNodeLevel = NormalizeNode(validationNodeLevel);
    }

    private static void EnsureStatutInitial(StatutDemande statut)
    {
        if (statut is not (StatutDemande.EnAttente or StatutDemande.EnAttenteRh))
            throw new ArgumentException("Statut initial invalide pour une nouvelle demande.");
    }

    /// <summary>
    /// Validation superviseur : EnAttente → EnAttenteRh, ou directement Validee
    /// si l’étape RH est inactive dans la matrice d’accès.
    /// </summary>
    public void ValiderParSuperviseur(
        Guid superviseurId,
        string? commentaire = null,
        string? acteurNom = null,
        string? acteurRole = null,
        bool etapeRh = true)
    {
        EnsureTransition(StatutDemande.EnAttente, "valider (superviseur)");

        var avant = Statut;
        CommentaireManager = commentaire;
        DateValidationSuperviseur = DateTime.UtcNow;
        SuperviseurDecideurId = superviseurId;
        Statut = etapeRh ? StatutDemande.EnAttenteRh : StatutDemande.Validee;
        if (!etapeRh)
            DateDecision = DateTime.UtcNow;

        AppendDecision(
            superviseurId,
            acteurNom,
            acteurRole ?? "Superviseur",
            DemandeCongeDecisionActions.ValidationSuperviseur,
            avant,
            Statut,
            commentaire);

        if (!etapeRh)
            _domainEvents.Add(new CongeValideEvent(Id, EmployeId, superviseurId, NombreJours, TypeConge));
    }

    /// <summary>
    /// File RH déjà validée par le superviseur : clôture sans palier RH
    /// (matrice « Valider les congés » désactivée pour RH).
    /// </summary>
    public void FinaliserSansEtapeRh(
        Guid acteurId,
        string? acteurNom = null,
        string? acteurRole = null)
    {
        EnsureTransition(StatutDemande.EnAttenteRh, "finaliser sans étape RH");

        var avant = Statut;
        var validateur = SuperviseurDecideurId ?? acteurId;
        Statut = StatutDemande.Validee;
        DateDecision = DateTime.UtcNow;

        AppendDecision(
            acteurId,
            acteurNom,
            acteurRole ?? "Superviseur",
            DemandeCongeDecisionActions.ValidationSuperviseur,
            avant,
            Statut,
            "Étape RH inactive");

        _domainEvents.Add(new CongeValideEvent(Id, EmployeId, validateur, NombreJours, TypeConge));
    }

    /// <summary>Validation RH finale : EnAttenteRh → Validee.</summary>
    public void ValiderParRh(
        Guid rhId,
        string? commentaire = null,
        string? acteurNom = null,
        string? acteurRole = null)
    {
        EnsureTransition(StatutDemande.EnAttenteRh, "valider (RH)");

        var avant = Statut;
        Statut = StatutDemande.Validee;
        CommentaireRh = commentaire;
        DateDecision = DateTime.UtcNow;
        RhDecideurId = rhId;

        AppendDecision(
            rhId,
            acteurNom,
            acteurRole ?? "RH",
            DemandeCongeDecisionActions.ValidationRh,
            avant,
            Statut,
            commentaire);

        _domainEvents.Add(new CongeValideEvent(Id, EmployeId, rhId, NombreJours, TypeConge));
    }

    /// <summary>
    /// Validation legacy (une étape). Conservée pour compatibilité tests — préfère ValiderParRh.
    /// </summary>
    [Obsolete("Utiliser ValiderParSuperviseur puis ValiderParRh.")]
    public void Valider(Guid managerId, string? commentaire = null)
    {
        if (Statut == StatutDemande.EnAttente)
            ValiderParSuperviseur(managerId, commentaire);
        if (Statut == StatutDemande.EnAttenteRh)
            ValiderParRh(managerId, commentaire);
    }

    /// <summary>Refus par le superviseur ou RH.</summary>
    public void Refuser(
        Guid acteurId,
        string commentaire,
        string? acteurNom = null,
        string? acteurRole = null)
    {
        if (Statut is not (StatutDemande.EnAttente or StatutDemande.EnAttenteRh))
            throw AlreadyDecidedOrInvalid("refuser");

        if (string.IsNullOrWhiteSpace(commentaire))
            throw new ArgumentException("Un motif de refus est obligatoire.");

        var avant = Statut;
        Statut = StatutDemande.Refusee;
        if (avant == StatutDemande.EnAttente)
        {
            CommentaireManager = commentaire;
            SuperviseurDecideurId = acteurId;
        }
        else
        {
            CommentaireRh = commentaire;
            RhDecideurId = acteurId;
        }

        DateDecision = DateTime.UtcNow;

        AppendDecision(
            acteurId,
            acteurNom,
            acteurRole ?? (avant == StatutDemande.EnAttente ? "Superviseur" : "RH"),
            DemandeCongeDecisionActions.Refus,
            avant,
            Statut,
            commentaire);

        _domainEvents.Add(new CongeRefuseEvent(Id, EmployeId, acteurId, commentaire));
    }

    /// <summary>Annulation employé tant que pas définitivement traitée.</summary>
    public void Annuler(
        Guid? acteurId = null,
        string? acteurNom = null,
        string? acteurRole = null)
    {
        if (Statut is not (StatutDemande.EnAttente or StatutDemande.EnAttenteRh))
            throw AlreadyDecidedOrInvalid("annuler");

        var avant = Statut;
        Statut = StatutDemande.Annulee;
        DateDecision = DateTime.UtcNow;

        var id = acteurId is { } a && a != Guid.Empty ? a : EmployeId;
        AppendDecision(
            id,
            acteurNom,
            acteurRole ?? "Employee",
            DemandeCongeDecisionActions.Annulation,
            avant,
            Statut,
            null);

        _domainEvents.Add(new CongeAnnuleEvent(Id, EmployeId, NombreJours, TypeConge));
    }

    /// <summary>
    /// v64.2 — Modification des dates d'une demande en attente ou déjà validée (Admin / RH).
    /// Le statut ne change pas ; la durée est recalculée selon le type (jours ouvrables pour un
    /// congé annuel, durée fixe pour un congé exceptionnel) et l'opération est inscrite dans
    /// l'historique des décisions avec l'ancienne et la nouvelle période.
    /// Le solde et le planning sont mis à jour par l'appelant (voir ModifierCongeHandler).
    /// </summary>
    /// <returns>Ancienne période et ancienne durée, pour ajuster le solde et le planning.</returns>
    public (DateTime AncienDebut, DateTime AncienneFin, double AncienNombreJours) Modifier(
        DateTime dateDebut,
        DateTime? dateFin,
        Guid acteurId,
        string? acteurNom = null,
        string? acteurRole = null,
        string? commentaire = null,
        DateTime? aujourdhui = null,
        CalendrierSamedis? samedis = null,
        bool debutPasseAutorise = false)
    {
        if (Statut is not (StatutDemande.EnAttente or StatutDemande.EnAttenteRh or StatutDemande.Validee))
            throw new InvalidOperationException(
                $"Impossible de modifier une demande {LibelleStatut(Statut)}.");

        // Colonnes « timestamp with time zone » : dates enregistrées à minuit UTC, comme à la création.
        var debut = DateTime.SpecifyKind(dateDebut.Date, DateTimeKind.Utc);
        DateTime fin;
        double jours;
        switch (TypeConge)
        {
            case TypeConge.Annuel:
                fin = DateTime.SpecifyKind(
                    (dateFin ?? throw new ArgumentException("La date de fin est obligatoire.")).Date,
                    DateTimeKind.Utc);
                if (fin < debut)
                    throw new ArgumentException("La date de fin doit être postérieure ou égale à la date de début.");
                // v99 : même décompte qu'à la création.
                jours = PolitiqueConge.DecompterJours(debut, fin, samedis).Jours;
                if (jours <= 0)
                    throw new ArgumentException(
                        "La période ne contient aucun jour décompté (dimanches, samedis non travaillés et jours fériés exclus).");
                break;
            case TypeConge.Exceptionnel when TypeExceptionnel.HasValue:
                var duree = PolitiqueConge.GetDureeExceptionnelle(TypeExceptionnel.Value);
                fin = debut.AddDays(duree - 1);
                jours = duree;
                break;
            default:
                throw new InvalidOperationException("Ce type de congé ne peut pas être modifié ici.");
        }

        // Une période déjà commencée peut être raccourcie ou prolongée, mais on ne déplace pas
        // son début dans le passé, sauf avec le droit « Modifier un congé à une date passée » (v199).
        var jour = (aujourdhui ?? DateTime.UtcNow).Date;
        if (!debutPasseAutorise && debut != DateDebut.Date && debut < jour)
            throw new ArgumentException("La nouvelle date de début ne peut pas être dans le passé.");

        if (debut == DateDebut.Date && fin == DateFin.Date)
            throw new InvalidOperationException("Les dates sont identiques : aucune modification à enregistrer.");

        var ancien = (DateDebut, DateFin, NombreJours);
        DateDebut = debut;
        DateFin = fin;
        NombreJours = jours;

        var trace = $"Période modifiée : du {ancien.DateDebut:dd/MM/yyyy} au {ancien.DateFin:dd/MM/yyyy} ({ancien.NombreJours} j) "
            + $"→ du {debut:dd/MM/yyyy} au {fin:dd/MM/yyyy} ({jours} j).";
        if (!string.IsNullOrWhiteSpace(commentaire))
            trace += " " + commentaire.Trim();
        if (trace.Length > 500)
            trace = trace[..500];

        AppendDecision(
            acteurId,
            acteurNom,
            acteurRole ?? "RH",
            DemandeCongeDecisionActions.Modification,
            Statut,
            Statut,
            trace);

        return ancien;
    }

    // ── v111 — changement de statut d'un congé validé (droit « Modifier les demandes de congé ») ──
    // Le solde et le planning sont mis à jour par l'appelant (ChangerStatutCongeHandler).

    /// <summary>Validée → Suspendue : congé gelé, réactivable.</summary>
    public void Suspendre(Guid acteurId, string? acteurNom = null, string? acteurRole = null, string? commentaire = null)
    {
        if (Statut != StatutDemande.Validee)
            throw new InvalidOperationException($"Seul un congé validé peut être suspendu (cette demande est {LibelleStatut(Statut)}).");
        Changer(StatutDemande.Suspendue, DemandeCongeDecisionActions.Suspension, acteurId, acteurNom, acteurRole, commentaire);
    }

    /// <summary>Suspendue → Validée.</summary>
    public void Reactiver(Guid acteurId, string? acteurNom = null, string? acteurRole = null, string? commentaire = null)
    {
        if (Statut != StatutDemande.Suspendue)
            throw new InvalidOperationException($"Seul un congé suspendu peut être réactivé (cette demande est {LibelleStatut(Statut)}).");
        Changer(StatutDemande.Validee, DemandeCongeDecisionActions.Reactivation, acteurId, acteurNom, acteurRole, commentaire);
    }

    /// <summary>
    /// Validée ou Suspendue → en attente (« À confirmer plus tard ») : la demande repasse par la validation,
    /// à l'étape où elle avait commencé (superviseur, ou RH directement quand il n'y avait pas de superviseur).
    /// </summary>
    public void RemettreEnAttente(Guid acteurId, string? acteurNom = null, string? acteurRole = null, string? commentaire = null)
    {
        if (Statut is not (StatutDemande.Validee or StatutDemande.Suspendue))
            throw new InvalidOperationException($"Seul un congé validé ou suspendu peut être remis à confirmer (cette demande est {LibelleStatut(Statut)}).");
        var cible = SuperviseurDecideurId.HasValue || DateValidationSuperviseur.HasValue
            ? StatutDemande.EnAttente
            : StatutDemande.EnAttenteRh;
        Changer(cible, DemandeCongeDecisionActions.RemiseEnAttente, acteurId, acteurNom, acteurRole, commentaire);
        // Nouvelle validation complète : les décideurs précédents restent dans l'historique des décisions.
        SuperviseurDecideurId = null;
        RhDecideurId = null;
        DateValidationSuperviseur = null;
        DateDecision = null;
    }

    /// <summary>Validée ou Suspendue → Annulée (définitif).</summary>
    public void AnnulerParResponsable(Guid acteurId, string? acteurNom = null, string? acteurRole = null, string? commentaire = null)
    {
        if (Statut is not (StatutDemande.Validee or StatutDemande.Suspendue))
            throw new InvalidOperationException($"Seul un congé validé ou suspendu peut être annulé ici (cette demande est {LibelleStatut(Statut)}).");
        Changer(StatutDemande.Annulee, DemandeCongeDecisionActions.AnnulationResponsable, acteurId, acteurNom, acteurRole, commentaire);
    }

    private void Changer(StatutDemande cible, string action, Guid acteurId, string? acteurNom, string? acteurRole, string? commentaire)
    {
        var avant = Statut;
        Statut = cible;
        DateDecision = DateTime.UtcNow;
        var c = string.IsNullOrWhiteSpace(commentaire) ? null : commentaire.Trim();
        if (c is { Length: > 500 }) c = c[..500];
        AppendDecision(acteurId, acteurNom, acteurRole ?? "RH", action, avant, cible, c);
    }

    private static string LibelleStatut(StatutDemande statut) => statut switch
    {
        StatutDemande.Refusee => "refusée",
        StatutDemande.Annulee => "annulée",
        StatutDemande.Suspendue => "suspendue",
        StatutDemande.Validee => "validée",
        StatutDemande.EnAttente or StatutDemande.EnAttenteRh => "en attente",
        _ => $"au statut « {statut} »",
    };

    public void ClearDomainEvents() => _domainEvents.Clear();

    private void EnsureTransition(StatutDemande expected, string actionLabel)
    {
        if (Statut == expected)
            return;
        throw AlreadyDecidedOrInvalid(actionLabel);
    }

    private InvalidOperationException AlreadyDecidedOrInvalid(string actionLabel)
    {
        if (Statut is StatutDemande.Validee or StatutDemande.Refusee or StatutDemande.Annulee
            || (Statut == StatutDemande.EnAttenteRh && SuperviseurDecideurId.HasValue))
        {
            var decideur = RhDecideurId ?? SuperviseurDecideurId;
            if (decideur.HasValue)
            {
                return new InvalidOperationException(
                    $"Impossible de {actionLabel} : demande déjà traitée (statut '{Statut}') par {decideur.Value}.");
            }
        }

        return new InvalidOperationException(
            $"Impossible de {actionLabel} une demande avec le statut '{Statut}'.");
    }

    private void AppendDecision(
        Guid acteurId,
        string? acteurNom,
        string? acteurRole,
        string action,
        StatutDemande avant,
        StatutDemande apres,
        string? commentaire)
    {
        _decisions.Add(DemandeCongeDecision.Creer(
            Id,
            acteurId,
            acteurNom,
            acteurRole,
            action,
            avant,
            apres,
            commentaire));
    }

    private static string? NormalizeNode(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
