namespace EmployeeDirectory.Application.Iam;

public static class PlatformAccessCatalog
{
    public static readonly string[] Verbs = ["View", "Act", "Validate", "Configure"];
    public static readonly string[] Scopes = ["Global", "Pole", "Cellule", "Service", "Self"];

    public static readonly string[] Roles =
    [
        "Admin", "RH", "Audit", "Superviseur", "Référent technique",
        "RP", "Pilote", "Employee", "Formateur", "Equipe_Formation",
        "Qualiticien", "Comptabilité", "Ingénieur", "Support IT"
    ];

    /// <summary>
    /// Anciens noms de connexion fusionnés : « Manager » = Superviseur, « Coach » = Référent technique,
    /// et depuis la v54 « Chef de projet » = RP (une seule ligne dans Accès par rôle : les deux
    /// désignaient la même personne, et les droits cochés sur l'une ne s'appliquaient pas à l'autre).
    /// Ils ne sont plus proposés ; leurs comptes utilisent les droits du rôle cible.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Alias =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Manager"] = "Superviseur",
            ["Coach"] = "Référent technique",
            ["Chef de projet"] = "RP",
            ["ChefDeProjet"] = "RP",
        };

    /// <summary>Rôle créé par l'Admin : lettres, chiffres, espaces, - _ . ' (2 à 50 caractères).</summary>
    public static bool EstNomRolePersonnalise(string? role) =>
        !string.IsNullOrWhiteSpace(role)
        && System.Text.RegularExpressions.Regex.IsMatch(role.Trim(), @"^[\p{L}\p{N}][\p{L}\p{N} _'’.\-]{1,49}$");

    /// <summary>Cellule IT : planning IT partagé.</summary>
    private static readonly string[] EquipeIt = ["Ingénieur", "Support IT"];

    private static readonly string[] Admin = ["Admin"];
    private static readonly string[] AdminRh = ["Admin", "RH"];
    private static readonly string[] AdminAudit = ["Admin", "Audit"];
    /// <summary>v100 — Planning de l'encadrement : l'encadrement lui-même, formation et qualité comprises.</summary>
    private static readonly string[] PlanningEncadrementVoir =
        ["Admin", "RH", "Audit", "RP", "Superviseur", "Référent technique", "Formateur", "Equipe_Formation", "Qualiticien"];
    /// <summary>v116 — Planning managérial : corriger les lignes (Admin : tout ; CP et superviseurs : référents).</summary>
    private static readonly string[] PlanningEncadrementModifier = ["Admin", "RP", "Superviseur"];
    /// <summary>v152 — Planning Facturation : qui le modifie aujourd'hui (sur son équipe).</summary>
    private static readonly string[] PlanningFacturationModifier = ["Admin", "RH", "Superviseur", "Référent technique", "RP"];
    private static readonly string[] TeamLead =
    [
        "Admin", "RH", "Manager", "Superviseur", "Coach", "Référent technique", "RP"
    ];
    /// <summary>Dossier administratif et export paie : RH, Admin et chefs de projet.</summary>
    private static readonly string[] RhChefProjet = ["Admin", "RH", "RP"];
    /// <summary>v48 — Dépôt des procédures « Process Bytel » : l'encadrement, superviseurs compris.</summary>
    private static readonly string[] ProcessDepot =
        ["Admin", "RH", "RP", "Superviseur", "Référent technique"];
    private static readonly string[] PlanningGenerate =
    [
        "Admin", "RH", "Manager", "Coach", "Référent technique", "RP",
        "Pilote", "Employee", "Audit", "Equipe_Formation", "Superviseur", "Ingénieur", "Support IT"
    ];
    /// <summary>
    /// v54 — Le RP (chef de projet) a les mêmes pouvoirs qu'un superviseur sur son périmètre :
    /// configurer les horaires, enregistrer les modes de la semaine, valider et générer. Un
    /// planning ne dépend donc plus de la seule disponibilité du superviseur.
    /// </summary>
    private static readonly string[] PlanningValidation =
    [
        "Admin", "RH", "Superviseur", "RP"
    ];
    private static readonly string[] PlanningShiftConfig =
    [
        "Admin", "RH", "Superviseur", "RP"
    ];
    private static readonly string[] Self =
    [
        "Admin", "RH", "Manager", "Coach", "Référent technique", "RP",
        "Pilote", "Employee", "Audit", "Formateur", "Equipe_Formation", "Superviseur",
        "Qualiticien", "Comptabilité", "Ingénieur", "Support IT"
    ];

    // v23 : entrées de menu qui n'avaient pas encore de rubrique (mêmes rôles qu'avant).
    private static readonly string[] SelfSansCompta = [.. Self.Where(r => r != "Comptabilité")];
    private static readonly string[] FormationPlanif = ["Admin", "RH", "RP", "Superviseur", "Qualiticien"];
    private static readonly string[] FormationSuivi = ["Admin", "Equipe_Formation", "Formateur"];
    private static readonly string[] ReclamationsSelf =
    [
        // v24 : comme le serveur des réclamations (ni Superviseur, ni Formateur).
        "Admin", "RH", "Audit", "Manager", "Coach", "Référent technique", "RP",
        "Pilote", "Employee", "Equipe_Formation", "Ingénieur", "Support IT"
    ];
    private static readonly string[] CqEvaluations =
    [
        "Qualiticien", "Admin", "RH", "Superviseur", "Coach", "Référent technique", "Manager", "RP"
    ];
    private static readonly string[] CqCoaching = ["Qualiticien", "Admin", "RH", "Superviseur", "Coach", "Référent technique"];
    private static readonly string[] Pilotes = ["Pilote", "Employee"];
    private static readonly string[] PrimeModule =
    [
        "Admin", "RH", "Manager", "Coach", "Référent technique", "RP", "Pilote", "Employee",
        "Ingénieur", "Support IT", "Audit", "Superviseur", "Comptabilité"
    ];
    private static readonly string[] ParrainageModule =
    [
        "Admin", "RH", "Manager", "Pilote", "Employee", "Audit", "Coach", "Référent technique", "RP", "Superviseur",
        "Ingénieur", "Support IT"
    ];

    public static IReadOnlyList<PlatformScreenDef> Screens { get; } =
    [
        S("admin.overview", "Vue d'ensemble", "Administration", View: AdminRh),
        S("admin.access", "Accès par rôle", "Administration", View: Admin, Configure: Admin),
        // v60.2 : « Accès par compte » devient une rubrique à part (elle suivait « Accès par rôle »).
        // Pour les rôles autres qu'un administrateur restreint, « Accès par rôle » continue de l'ouvrir.
        // v190 — Admin et RH règlent les droits par compte ; « Accès par rôle » et « Rôles » : Super Admin.
        S("admin.comptes", "Accès par compte", "Administration", View: AdminRh, Configure: AdminRh),
        // v35 : gestion des rôles (création, suppression) — l'API est réservée à l'Admin.
        S("admin.roles", "Rôles (création, suppression)", "Administration", View: Admin, Act: Admin),
        S("admin.users", "Utilisateurs", "Administration", View: AdminRh, Act: AdminRh),
        // v152 — Guides de l'application (Aide) : les lire sert à tous ; les lister, créer, modifier = Admin / RH.
        S("aide.guides", "Guides de l'application (créer, modifier)", "Administration", View: AdminRh, Configure: AdminRh),
        // v21 : changement de service d'un agent (de A vers B). Modifier = réaffecter.
        // v117 — Contrats de travail : Consulter = ceux de son périmètre (Admin, RH : tous) ; Modifier = créer,
        // modifier, supprimer, confirmer la période d'essai (Admin, RH, Superviseur — comme l'écran jusque-là).
        S("rh.contrats", "Contrats", "Ressources humaines", View: TeamLead, Act: ["Admin", "RH", "Superviseur"]),
        S("rh.affectations", "Réaffecter les agents (service, pôle, contrat, poste)", "Ressources humaines", View: AdminRh, Act: AdminRh),
        // v26 : désactiver / réactiver les comptes des agents de son périmètre.
        S("rh.activation", "Activer / désactiver les comptes", "Ressources humaines", View: AdminRh, Act: AdminRh),
        S("admin.organisation", "Organisation", "Administration", View: AdminRh, Act: AdminRh),
        S("admin.sync", "Synchro organisation", "Administration", View: AdminRh, Act: AdminRh),
        S("admin.modules", "Configuration des modules", "Administration", View: AdminRh),
        S("admin.anomalies", "Inbox anomalies", "Administration", View: AdminRh, Act: AdminRh),

        S("audit.dashboard", "Tableau de bord conformité", "Audit", View: AdminAudit),
        S("audit.journal", "Journal unifié", "Audit", View: AdminAudit),
        // v64 : journal d'actions (employés, réaffectations, présences, congés, plannings, horaires,
        // imports / exports, droits d'accès, validations) — avant / après, auteur, date et heure.
        S("audit.actions", "Journal d'actions", "Audit", View: AdminAudit),
        S("audit.access-history", "Historique d'accès", "Audit", View: AdminAudit),
        S("audit.anomalies", "Anomalies", "Audit", View: AdminAudit),
        S("audit.reporting", "Reporting", "Audit", View: AdminAudit),

        S("planning.self", "Mes plannings", "Planification", View: Self),
        // v22 : entrées de menu qui n'avaient pas encore d'écran dans « Accès par rôle ».
        // v115 : « Mes renforts samedi » fusionnée dans « Renforts samedi » (voir RubriquesFusionnees).
        S("planning.equipe", "Planning de l'équipe", "Planification", View: TeamLead),
        S("planning.change-requests", "Traiter les changements", "Planification", View: TeamLead, Act: TeamLead),
        S("planning.exceptional-requests", "Demandes exceptionnelles", "Planification", View: TeamLead, Act: TeamLead),
        // v115 — Une seule rubrique pour les renforts du samedi : Consulter = recevoir les demandes qui
        // vous sont destinées et y répondre (pilotes) ; Modifier = créer et traiter les demandes de son
        // périmètre (encadrement).
        S("planning.reinforcement", "Renforts samedi", "Planification", View: Self, Act: TeamLead),
        S("planning.generate", "Générer le planning", "Planification", View: PlanningGenerate, Act: PlanningGenerate),
        S("planning.shift-config", "Configuration des horaires", "Planification", View: PlanningShiftConfig, Configure: PlanningShiftConfig),
        // Superviseur : valide (= publie) les plannings de son périmètre (cellule).
        S("planning.validation", "Valider les plannings", "Planification", View: PlanningValidation, Validate: PlanningValidation),
        S("planning.publish", "Publier un planning (2e validation)", "Planification", View: AdminRh, Validate: AdminRh),

        // Planning IT : chaque membre IT saisit ses horaires (Agir) et voit ceux des collègues ;
        // « Configurer » = corriger les horaires de n'importe quel membre.
        S("planning-it", "Planning IT", "Planification", View: ["Admin", .. EquipeIt], Act: EquipeIt, Configure: Admin),

        // v100 — Planning managérial (v101 : nouveau nom du planning de l'encadrement), un par pôle (RP, superviseurs, référents techniques, formateurs,
        // qualiticiens) : chacun consulte les semaines publiées de son pôle ; Agir = générer, corriger,
        // publier ; Configurer = horaires, minimums et membres du pôle.
        // v116 — Trois plannings (Encadrement, Formation, Qualité), chacun voit son périmètre. Modifier : l'Admin
        // (tout), les chefs de projet et superviseurs (référents de leur périmètre) ; Configurer et générer :
        // l'Admin (et les responsables Formation / Qualité qu'il désigne). La RH consulte.
        S("planning-encadrement", "Planning managérial", "Planification", View: PlanningEncadrementVoir, Act: PlanningEncadrementModifier, Configure: Admin),

        // Dashboard GLPI (lecture seule sur GLPI) : réservé à l'Admin par défaut ; à accorder ensuite à un rôle
        // (« Accès par rôle ») ou à un compte (« Accès par compte »). v93d — Configurer = régler les alertes mail
        // (destinataires, mots-clés) ; rien n'est jamais écrit dans GLPI.
        // v152 — Planning Facturation (saisi à la main) : chacun le consulte selon son équipe ; le modifier reste
        // limité à l'encadrement de l'équipe (référent, superviseur, RP) et à Admin / RH, sauf droit accordé.
        S("planning.facturation", "Planning Facturation (saisi à la main)", "Planification", View: Self, Act: PlanningFacturationModifier),
        S("glpi.dashboard", "Dashboard GLPI", "Support IT", View: Admin, Configure: Admin),

        S("pointage.self", "Mon suivi de pointage", "Pointage", View: Self),
        S("pointage.equipe", "Pointages de l'équipe / prévu-réalisé", "Pointage", View: TeamLead),
        S("pointage.regimes", "Régimes horaires", "Pointage", View: AdminRh, Configure: Admin),
        S("pointage.correspondances", "Correspondance pointeuses", "Pointage", View: AdminRh, Act: AdminRh),
        // v67 — « Heure de sortie » n'est plus une rubrique (ni la page ni son accès) : seul le Super Admin
        // l'accorde, compte par compte. Voir RubriquesRetirees.

        // Présences (périmètre du responsable ; RH / Admin : toute l'entreprise).
        // v30 : formateurs et équipe formation = agents « En formation » (présences, absences, commentaires).
        S("presences", "Tableau des présences", "Présences et paie", View: [.. TeamLead, "Formateur", "Equipe_Formation"], Act: [.. TeamLead, "Formateur", "Equipe_Formation"]),
        S("presences.retards", "Retards et autorisations", "Présences et paie", View: TeamLead),
        S("presences.avertissements", "Manquements (référentiel)", "Présences et paie", View: TeamLead, Act: TeamLead),
        S("presences.evp", "Éléments variables de paie", "Présences et paie", View: TeamLead, Act: TeamLead),
        S("presences.dossier", "Dossier administratif", "Présences et paie", View: RhChefProjet, Act: RhChefProjet),
        // v61 : tableaux dédiés des superviseurs et référents techniques du périmètre (listes du tableau
        // des présences). Consulter = voir leurs présences ; Agir = les saisir. RP coché par défaut.
        S("presences.encadrement", "Présences des superviseurs et référents", "Présences et paie", View: RhChefProjet, Act: RhChefProjet),
        // v37 : superviseur aussi (ses agents, dont ceux en formation, en couleur).
        S("presences.export", "Export paie", "Présences et paie", View: [.. RhChefProjet, "Superviseur"]),

        S("conges.self", "Mes congés", "Congés", View: Self),
        S("conges.equipe", "Congés de l'équipe", "Congés", View: TeamLead),
        S("conges.validation", "Valider les congés", "Congés", View: ["Admin", "RH", "Manager", "Superviseur", "RP"], Validate: ["Admin", "RH", "Manager", "Superviseur", "RP"]),
        S("conges.history", "Historique des congés", "Congés", View: AdminRh), // v67 : accordé à un rôle ou à un compte, l'API s'ouvre (périmètre du compte)
        // v29 : chef de projet = tout son département (Congés › Quotas).
        S("conges.quotas", "Quotas cellule / service", "Congés", View: ["Superviseur", "Admin", "RP"], Configure: ["Superviseur", "Admin", "RP"]),
        S("conges.periodes", "Périodes interdites", "Congés", View: AdminRh, Configure: AdminRh),
        // v64 : absences saisies dans le planning (écran « Absences ») — consulter, ajouter, modifier,
        // réglables par rôle et par compte. Hors portée « Toute l'entreprise » : cellules du compte seulement.
        S("conges.planning", "Absences du planning — consulter", "Congés", View: ["Admin", "RH", "Manager", "Superviseur", "RP"]),
        S("conges.planning-ajout", "Absences du planning — ajouter", "Congés", View: AdminRh, Act: AdminRh),
        S("conges.planning-modification", "Absences du planning — modifier / supprimer", "Congés", View: AdminRh, Act: AdminRh),
        // v64.2 : modifier les dates d'une demande de congé (en attente ou validée) depuis l'historique.
        S("conges.modification", "Modifier les demandes de congé", "Congés", View: AdminRh, Act: AdminRh),
        // v199 : nouvelle date de début dans le passé (en plus de « Modifier les demandes de congé »).
        S("conges.modification-passe", "Modifier un congé à une date passée", "Congés", View: AdminRh, Act: AdminRh),

        S("documentation.module", "Module Documentation (accès au menu)", "Documentation", View: Self),
        // v48 : Process Bytel — tout le monde consulte (selon la visibilité du document) ;
        // l'encadrement dépose (superviseurs compris). « Agir » s'accorde à d'autres rôles ici.
        S("process-bytel", "Process Bytel (documents partagés)", "Documentation", View: Self, Act: ProcessDepot),
        S("documentation.admin-config", "Configuration documentation", "Documentation", View: Admin, Configure: Admin),
        S("documentation.doc-types", "Types de documents", "Documentation", View: Admin, Configure: Admin),
        S("documentation.permissions", "Permissions documents", "Documentation", View: Admin, Configure: Admin),
        S("documentation.storage", "Stockage DMS", "Documentation", View: Admin, Configure: Admin),
        S("documentation.workflow", "Workflows documentaires", "Documentation", View: Admin, Configure: Admin),

        S("prime.module", "Module Prime (accès au menu)", "Prime", View: PrimeModule),
        // v77 : par défaut, un encadrant ne voit que les cellules et services dont il a la charge.
        // Accorder cette rubrique à un rôle lui ouvre les périmètres de tous les autres.
        S("perimetre.global", "Voir les périmètres des autres encadrants", "Administration", View: AdminRh),
        S("prime.workflow", "Flux de validation Prime", "Prime", View: Admin, Configure: Admin),
        S("prime.rbac", "RBAC métier Prime", "Prime", View: Admin, Configure: Admin),
        S("prime.catalog", "Types de prime Support", "Prime", View: AdminRh, Configure: AdminRh),

        S("parrainage.module", "Module Parrainage (accès au menu)", "Parrainage", View: ParrainageModule),
        S("parrainage.workflow", "Flux parrainage", "Parrainage", View: Admin, Configure: Admin),
        S("parrainage.config", "Barèmes et configuration", "Parrainage", View: AdminRh, Configure: Admin),

        S("formation.self", "Mes formations et mes sessions", "Formation", View: SelfSansCompta),
        S("formation.planification", "Formation continue (tableau de bord, bibliothèque, planifier)", "Formation", View: FormationPlanif, Act: FormationPlanif),
        S("formation.suivi-initiale", "Suivi formation initiale", "Formation", View: FormationSuivi, Act: FormationSuivi),
        S("formation.admin", "Gérer les formations", "Formation", View: AdminRh, Act: AdminRh),
        S("formation.checklist", "Checklist documents", "Formation", View: AdminRh, Configure: AdminRh),
        S("formation.passage", "Passage en production", "Formation", View: AdminRh, Act: AdminRh),

        S("communication.fil", "Fil d'actualités", "Communication", View: Self),
        S("communication.newsletter", "Nouvelle publication", "Communication", View: AdminRh, Act: AdminRh),

        S("qualite.self", "Mes demandes", "Qualité", View: ReclamationsSelf, Act: ReclamationsSelf),
        S("qualite.admin", "Traiter les demandes", "Qualité", View: ["RH", "Manager", "RP", "Admin", "Audit"], Act: ["RH", "Manager", "RP", "Admin"]),
        S("cq.evaluations", "Évaluations CQ (grilles, appels à évaluer)", "Contrôle qualité", View: CqEvaluations, Act: CqEvaluations),
        S("cq.coaching", "Coaching CQ", "Contrôle qualité", View: CqCoaching, Act: CqCoaching),
        S("cq.self", "Mes évaluations et mes coachings CQ", "Contrôle qualité", View: Pilotes),
        S("cq.parametres", "Paramètres CQ", "Contrôle qualité", View: ["Qualiticien"], Configure: ["Qualiticien"]),
        S("cq.admin", "Administration CQ", "Contrôle qualité", View: AdminRh, Configure: AdminRh),
    ];

    public static string DefaultScope(string role)
    {
        var r = role.Trim().ToLowerInvariant();
        if (r is "admin" or "rh" or "audit") return "Global";
        if (r is "manager" or "rp" or "chef de projet") return "Pole";
        if (r is "superviseur" or "coach" or "référent technique" or "referent technique") return "Cellule";
        return "Self";
    }

    public static string NormalizeRole(string role)
    {
        var trimmed = (role ?? string.Empty).Trim();
        if (Alias.TryGetValue(trimmed, out var cible)) return cible;
        return Roles.FirstOrDefault(r => string.Equals(r, trimmed, StringComparison.OrdinalIgnoreCase))
               ?? trimmed;
    }

    public static string NormalizeScope(string scope)
    {
        var trimmed = (scope ?? string.Empty).Trim();
        return Scopes.FirstOrDefault(s => string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase))
               ?? trimmed;
    }

    public static bool TryNormalizeGrant(
        string? role,
        string? action,
        string? scope,
        out string normalizedRole,
        out string normalizedAction,
        out string normalizedScope,
        out string? error)
    {
        normalizedRole = NormalizeRole(role ?? string.Empty);
        normalizedAction = (action ?? string.Empty).Trim();
        normalizedScope = NormalizeScope(scope ?? string.Empty);
        error = null;

        if (string.IsNullOrWhiteSpace(normalizedRole)
            || (!Roles.Contains(normalizedRole, StringComparer.OrdinalIgnoreCase)
                && !EstNomRolePersonnalise(normalizedRole)))
        {
            error = "rôle inconnu";
            return false;
        }

        if (!Scopes.Contains(normalizedScope, StringComparer.OrdinalIgnoreCase))
        {
            error = "périmètre inconnu";
            return false;
        }

        if (normalizedAction == "*")
            return true;

        var dot = normalizedAction.LastIndexOf('.');
        if (dot <= 0 || dot == normalizedAction.Length - 1)
        {
            error = "action invalide";
            return false;
        }

        var screenId = normalizedAction[..dot];
        var verb = normalizedAction[(dot + 1)..];
        if (!Verbs.Contains(verb, StringComparer.OrdinalIgnoreCase)
            || Screens.All(s => !string.Equals(s.Id, screenId, StringComparison.OrdinalIgnoreCase)))
        {
            error = "action hors catalogue";
            return false;
        }

        var catalogVerb = Verbs.First(v => string.Equals(v, verb, StringComparison.OrdinalIgnoreCase));
        var catalogScreen = Screens.First(s => string.Equals(s.Id, screenId, StringComparison.OrdinalIgnoreCase));
        normalizedAction = $"{catalogScreen.Id}.{catalogVerb}";
        return true;
    }

    /// <summary>
    /// v61 — Rubriques ajoutées après la mise en service : leurs droits par défaut sont posés une seule
    /// fois sur une base existante (tant qu'aucune ligne n'existe pour la rubrique, quel que soit le rôle).
    /// Une rubrique décochée ensuite garde sa ligne (refusée) : rien n'est réimposé au redémarrage.
    /// </summary>
    // Rubriques ajoutées au catalogue après la première installation : leurs lignes sont créées au
    // démarrage pour les rôles concernés (les bases en service ne sont jamais réensemencées en bloc).
    public static readonly string[] RubriquesAjoutees =
        ["presences.encadrement", "conges.planning", "conges.planning-ajout", "conges.planning-modification", "audit.actions", "conges.modification",
         // v77 : sans cette ligne, « Voir les périmètres des autres encadrants » n'apparaîtrait
         // accordée à personne dans « Accès par rôle », pas même à l'Admin et aux RH.
         "perimetre.global",
         // v100 : planning de l'encadrement (Voir pour l'encadrement, formation et qualité ; Agir et
         // Configurer pour l'Admin, les RH et les RP).
         "planning-encadrement",
         // v152 : Planning Facturation et Guides de l'application (droits par défaut = comportement actuel).
         "planning.facturation", "aide.guides",
         // v199 : Admin / RH par défaut.
         "conges.modification-passe"];

    /// <summary>
    /// v67 — Rubriques retirées du catalogue : leurs lignes (« Accès par rôle », « Accès par compte »,
    /// retraits du Super Admin) sont effacées au démarrage. « Heure de sortie » ne se règle plus par
    /// rôle ni par compte : seul le Super Admin l'accorde, compte par compte, avec l'horaire 07h40 /
    /// 08h40 (page « Accès Heure de sortie »).
    /// </summary>
    /// <summary>
    /// v117 — Verbes ajoutés à une rubrique existante : leurs droits par défaut sont posés une seule fois, tant
    /// qu'aucune ligne n'existe pour ce verbe (« Contrats › Modifier »).
    /// </summary>
    public static readonly string[] VerbesAjoutes = ["rh.contrats.Act"];

    public static readonly string[] RubriquesRetirees = ["pointage.heure-sortie", "pointage.acces-sortie", "planning.renforts-self"];

    /// <summary>
    /// v115 — Rubriques fusionnées dans une autre : avant d'effacer l'ancienne (RubriquesRetirees), ses
    /// droits « Consulter » accordés (par rôle et par compte) sont reportés sur la nouvelle. « Mes renforts
    /// samedi » et « Renforts samedi » faisaient doublon dans « Accès par rôle » ; recevoir et répondre
    /// devient « Renforts samedi › Consulter ».
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> RubriquesFusionnees =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["planning.renforts-self"] = "planning.reinforcement",
        };

    public static IEnumerable<(string Action, string Scope)> SeedRowsForRole(string role)
    {
        if (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            yield return ("*", "Global");
            yield break;
        }

        var scope = DefaultScope(role);
        foreach (var screen in Screens)
        {
            if (Has(screen.View, role)) yield return ($"{screen.Id}.View", scope);
            if (Has(screen.Act, role)) yield return ($"{screen.Id}.Act", scope);
            if (Has(screen.Validate, role)) yield return ($"{screen.Id}.Validate", scope);
            if (Has(screen.Configure, role)) yield return ($"{screen.Id}.Configure", scope);
        }
    }

    private static bool Has(IReadOnlyList<string> roles, string role) =>
        roles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase));

    private static PlatformScreenDef S(
        string id,
        string label,
        string module,
        IReadOnlyList<string>? View = null,
        IReadOnlyList<string>? Act = null,
        IReadOnlyList<string>? Validate = null,
        IReadOnlyList<string>? Configure = null) =>
        new(id, label, module, View ?? [], Act ?? [], Validate ?? [], Configure ?? []);
}

public sealed record PlatformScreenDef(
    string Id,
    string Label,
    string Module,
    IReadOnlyList<string> View,
    IReadOnlyList<string> Act,
    IReadOnlyList<string> Validate,
    IReadOnlyList<string> Configure);
