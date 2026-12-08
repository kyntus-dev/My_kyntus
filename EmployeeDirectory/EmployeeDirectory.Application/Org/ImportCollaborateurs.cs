using System.Globalization;
using System.Text;

namespace EmployeeDirectory.Application.Org;

/// <summary>
/// v128 — Réorganisation depuis la liste des collaborateurs (Nom, Fonction, Contrat, Pôle, Cellule, Référent
/// technique, Superviseur, Chef de projet). Règles validées le 08/12/2026 :
/// <list type="bullet">
/// <item>L'arbre du fichier fait foi, par contrat (mêmes noms de pôles / cellules permis sous des contrats différents).</item>
/// <item>Un pôle / une cellule existant est repris (et renommé) quand la majorité de ses agents du fichier y sont
/// déjà, dans le même contrat ; sinon le nom le plus proche du même contrat ; sinon il est créé. Une cellule n'est
/// reprise que dans son pôle cible. Chaque nœud existant ne sert qu'une fois.</item>
/// <item>Fautes évidentes corrigées (« Ticekts » → « Tickets », « acitivité » → « activité ») ; sinon le nom du fichier.</item>
/// <item>1 cellule = 1 unité : les agents vont dans le service le plus nombreux de la cellule (ses horaires), créé s'il n'y en a pas.</item>
/// <item>Fonction → rôle (liste à valider) ; responsables : 1er nom = principal, suivants = ajoutés.</item>
/// <item>Case vide ou « - » : rien ne change pour cette information. Rien n'est jamais supprimé.</item>
/// </list>
/// Règles pures (sans base) : testées dans ImportCollaborateursV128Tests.
/// </summary>
public static class ImportCollaborateurs
{
    // ── Entrées ─────────────────────────────────────────────────────────────────────────────────────
    public sealed record Ligne(string Nom, string Fonction, string Contrat, string Pole, string Cellule,
        string Referent, string Superviseur, string ChefDeProjet);

    public sealed record Agent(Guid Id, string Nom, string Prenom, string Role, bool Actif, Guid? Contrat,
        string? Pole, string? Cellule, string? Service, Guid? ChefDeProjet, Guid? Superviseur, Guid? Referent);

    public sealed record Contrat(Guid Id, string Nom);
    public sealed record Pole(string Id, string Nom, IReadOnlyCollection<Guid> Contrats, bool Archive);
    public sealed record Cellule(string Id, string Nom, string PoleId, bool Archive);
    public sealed record Service(string Id, string Nom, string CelluleId, bool Archive);

    /// <summary>Affectation structurelle active (Kind = ChefDeProjet | Superviseur | ReferentTechnique | Pilote).</summary>
    public sealed record Affectation(string Kind, string NodeId, Guid EmployeeId);

    public sealed record Etat(IReadOnlyList<Agent> Agents, IReadOnlyList<Contrat> Contrats, IReadOnlyList<Pole> Poles,
        IReadOnlyList<Cellule> Cellules, IReadOnlyList<Service> Services, IReadOnlyList<Affectation> Affectations);

    // ── Plan ────────────────────────────────────────────────────────────────────────────────────────
    public sealed record NoeudPlan(string Cle, string Contrat, string Pole, string? Cellule, string Nom, string Action,
        string? IdExistant, string? NomActuel, int Agents, int AgentsDejaLa, string? UniteId = null, string? UniteNom = null)
    {
        public bool Applicable => !Action.StartsWith("non appliqué", StringComparison.Ordinal);
    }

    /// <summary>Compte proposé pour un nom non reconnu : l'Admin / RH confirme dans l'aperçu (jamais appliqué d'office).</summary>
    public sealed record Suggestion(Guid Id, string Nom, string Role);

    public sealed record ResponsablePlan(string Texte, Guid? Id, string? Compte, string Correspondance, bool Principal,
        IReadOnlyList<Suggestion> Suggestions);

    public sealed record AgentPlan(
        int Ligne, string? CibleCle,
        string NomFichier, Guid? Id, string? Compte, string Correspondance,
        string? Avant, string? Apres, string? RoleAvant, string? RoleApres,
        IReadOnlyList<ResponsablePlan> ChefsDeProjet, IReadOnlyList<ResponsablePlan> Superviseurs,
        IReadOnlyList<ResponsablePlan> Referents, IReadOnlyList<string> Remarques, IReadOnlyList<Suggestion> Suggestions)
    {
        public bool Deplace => Avant != Apres && Apres is not null;
        public bool ChangeRole => RoleApres is not null && !string.Equals(RoleAvant, RoleApres, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Affectation structurelle proposée : chef de projet sur le pôle, superviseur sur la cellule, référent sur
    /// l'unité. Proposée seulement si le responsable est cité sur au moins la moitié des lignes du nœud et que son
    /// rôle correspond (sinon l'affectation retirerait ses autres charges) ; ses autres agents sont couverts par la
    /// fiche (principal / ajoutés). Aucun titulaire en place n'est retiré.
    /// </summary>
    public sealed record AffectationPlan(string Kind, string CibleCle, string Noeud, Guid ResponsableId, string Responsable,
        int Lignes, int Total, string Action)
    {
        public bool AFaire => Action == "affecter";
    }

    public sealed record Plan(
        IReadOnlyList<string> ContratsACreer,
        IReadOnlyList<NoeudPlan> Poles,
        IReadOnlyList<NoeudPlan> Cellules,
        IReadOnlyList<AgentPlan> Agents,
        IReadOnlyList<AffectationPlan> Affectations,
        IReadOnlyList<string> NonApplique);

    public static string Cle(params string[] parts) => string.Join("|", parts);

    /// <summary>Rôles protégés : jamais modifiés par le fichier.</summary>
    private static readonly string[] RolesProteges = ["Admin", "RH", "Audit", "Support IT", "Ingénieur", "Manager", "RP", "Comptable"];

    private static readonly (string De, string Vers)[] Fautes = [("Ticekts", "Tickets"), ("acitivité", "activité"), ("acitivite", "activite")];

    public static string? RoleDeFonction(string? fonction) => Norm(fonction) switch
    {
        "PILOTE" => "Pilote",
        "REFERENT TECHNIQUE" => "Référent technique",
        "SUPERVISEUR" => "Superviseur",
        "CHEF DE PROJET" => "Chef de projet",
        "CONTROLEUR DE QUALITE" or "CONTROLEUR QUALITE" or "QUALITICIEN" => "Qualiticien",
        "FORMATEUR" => "Formateur",
        _ => null,
    };

    public static string CorrigerFautes(string nom)
    {
        var s = (nom ?? "").Trim();
        foreach (var (de, vers) in Fautes)
            s = s.Replace(de, vers, StringComparison.OrdinalIgnoreCase);
        return s;
    }

    public static bool Vide(string? v) => string.IsNullOrWhiteSpace(v) || v.Trim() == "-";

    // ── Calcul ──────────────────────────────────────────────────────────────────────────────────────
    /// <param name="confirmees">Correspondances confirmées dans l'aperçu : nom du fichier (normalisé ou non) → compte.</param>
    public static Plan Calculer(IReadOnlyList<Ligne> lignes, Etat etat, IReadOnlyDictionary<string, Guid>? confirmees = null)
    {
        var actifs = etat.Agents.Where(a => a.Actif).ToList();
        var corr = (confirmees ?? new Dictionary<string, Guid>())
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && actifs.Any(a => a.Id == kv.Value))
            .GroupBy(kv => Norm(kv.Key)).ToDictionary(g => g.Key, g => actifs.First(a => a.Id == g.First().Value));
        var noms = etat.Agents.ToDictionary(a => a.Id, a => $"{a.Nom} {a.Prenom}".Trim());
        var nonApplique = new List<string>();

        // 1. Agents du fichier
        var resolus = lignes.Select(l => (Ligne: l, Res: TrouverPersonne(l.Nom, actifs, corr))).ToList();

        // 2. Contrats
        Guid? ContratDe(string txt)
        {
            if (Vide(txt)) return null;
            var c = etat.Contrats.FirstOrDefault(x => Norm(x.Nom) == Norm(txt))
                    ?? etat.Contrats.Where(x => Ressemblance(x.Nom, txt) >= 0.85).OrderByDescending(x => Ressemblance(x.Nom, txt)).FirstOrDefault();
            return c?.Id;
        }
        var contratsACreer = lignes.Where(l => !Vide(l.Contrat) && !Vide(l.Pole) && ContratDe(l.Contrat) is null)
            .Select(l => l.Contrat.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // 3. Pôles (par contrat)
        var polesPlan = new List<NoeudPlan>();
        var poleCible = new Dictionary<(string, string), (string? Id, string Nom)>(); // (contrat, pôle) → id existant / nom
        var poleApplicable = new Dictionary<(string, string), bool>();
        var polesPris = new HashSet<string>();
        var groupesPole = resolus.Where(r => !Vide(r.Ligne.Pole))
            .GroupBy(r => (C: CleContrat(r.Ligne.Contrat), P: Norm(r.Ligne.Pole)))
            .Select(g => (g.Key, Lignes: g.ToList(), Contrat: ContratDe(g.First().Ligne.Contrat),
                          Texte: (C: g.First().Ligne.Contrat.Trim(), P: g.First().Ligne.Pole.Trim())))
            .ToList();
        var propositionsPole = groupesPole.SelectMany(g =>
        {
            // Contrat à créer : tout est créé dessous (aucune reprise d'un pôle d'un autre contrat).
            var candidats = g.Contrat is null && !Vide(g.Texte.C) ? new HashSet<string>()
                : etat.Poles.Where(p => !p.Archive && (g.Contrat is null || p.Contrats.Contains(g.Contrat.Value))).Select(p => p.Id).ToHashSet();
            var trouves = g.Lignes.Where(r => r.Res.Agent is not null).ToList();
            return trouves.Where(r => r.Res.Agent!.Pole is { } p && candidats.Contains(p))
                .GroupBy(r => r.Res.Agent!.Pole!)
                .Select(x => (g.Key, PoleId: x.Key, Nb: x.Count(), Part: (double)x.Count() / Math.Max(1, trouves.Count)));
        }).OrderByDescending(x => x.Part).ThenByDescending(x => x.Nb).ToList();
        var choixPole = new Dictionary<(string, string), (string Id, int Nb)>();
        foreach (var p in propositionsPole)
        {
            if (p.Part < 0.5 || choixPole.ContainsKey(p.Key) || polesPris.Contains(p.PoleId)) continue;
            choixPole[p.Key] = (p.PoleId, p.Nb);
            polesPris.Add(p.PoleId);
        }
        foreach (var g in groupesPole.OrderBy(g => g.Texte.C).ThenBy(g => g.Texte.P))
        {
            var nom = CorrigerFautes(g.Texte.P);
            string? id = null; int deja = 0;
            if (choixPole.TryGetValue(g.Key, out var c)) { id = c.Id; deja = c.Nb; }
            else
            {
                var proche = etat.Poles.Where(p => !p.Archive && !polesPris.Contains(p.Id) && !(g.Contrat is null && !Vide(g.Texte.C))
                                                   && (g.Contrat is null || p.Contrats.Contains(g.Contrat.Value)))
                    .Select(p => (p, s: Ressemblance(p.Nom, nom))).Where(x => x.s >= 0.8).OrderByDescending(x => x.s).FirstOrDefault();
                if (proche.p is not null) { id = proche.p.Id; polesPris.Add(id); }
            }
            var actuel = id is null ? null : etat.Poles.First(p => p.Id == id).Nom;
            string action;
            if (id is not null) action = Norm(actuel) == Norm(nom) ? "identique" : $"renommer « {actuel} » → « {nom} »";
            else if (Vide(g.Texte.C)) { action = "non appliqué : pôle sans contrat (à créer à la main)"; nonApplique.Add($"Pôle « {nom} » : contrat vide dans le fichier, création impossible sans contrat."); }
            else action = g.Contrat is null ? $"créer (avec le contrat « {g.Texte.C} »)" : "créer";
            poleCible[g.Key] = (id, nom);
            poleApplicable[g.Key] = !action.StartsWith("non appliqué", StringComparison.Ordinal);
            polesPlan.Add(new NoeudPlan(Cle(g.Key.C, g.Key.P), g.Texte.C, nom, null, nom, action, id, actuel, g.Lignes.Count, deja));
        }

        // 4. Cellules (dans le pôle cible)
        var cellulesPlan = new List<NoeudPlan>();
        var celluleCible = new Dictionary<(string, string, string), (string? Id, string Nom)>();
        var celluleApplicable = new Dictionary<(string, string, string), bool>();
        var cellulesPrises = new HashSet<string>();
        var groupesCell = resolus.Where(r => !Vide(r.Ligne.Pole) && !Vide(r.Ligne.Cellule))
            .GroupBy(r => (C: CleContrat(r.Ligne.Contrat), P: Norm(r.Ligne.Pole), Ce: Norm(CorrigerFautes(r.Ligne.Cellule))))
            .Select(g => (g.Key, Lignes: g.ToList(), Texte: (C: g.First().Ligne.Contrat.Trim(), P: CorrigerFautes(g.First().Ligne.Pole), Ce: CorrigerFautes(g.First().Ligne.Cellule))))
            .ToList();
        var propositionsCell = groupesCell.SelectMany(g =>
        {
            var pole = poleCible.GetValueOrDefault((g.Key.C, g.Key.P)).Id;
            var candidats = pole is null
                ? new HashSet<string>()
                : etat.Cellules.Where(c => !c.Archive && c.PoleId == pole).Select(c => c.Id).ToHashSet();
            var trouves = g.Lignes.Where(r => r.Res.Agent is not null).ToList();
            return trouves.Where(r => r.Res.Agent!.Cellule is { } c && candidats.Contains(c))
                .GroupBy(r => r.Res.Agent!.Cellule!)
                .Select(x => (g.Key, CelluleId: x.Key, Nb: x.Count(), Part: (double)x.Count() / Math.Max(1, trouves.Count)));
        }).OrderByDescending(x => x.Part).ThenByDescending(x => x.Nb).ToList();
        var choixCell = new Dictionary<(string, string, string), (string Id, int Nb)>();
        foreach (var p in propositionsCell)
        {
            if (p.Part < 0.5 || choixCell.ContainsKey(p.Key) || cellulesPrises.Contains(p.CelluleId)) continue;
            choixCell[p.Key] = (p.CelluleId, p.Nb);
            cellulesPrises.Add(p.CelluleId);
        }
        foreach (var g in groupesCell.OrderBy(g => g.Texte.C).ThenBy(g => g.Texte.P).ThenBy(g => g.Texte.Ce))
        {
            var pole = poleCible.GetValueOrDefault((g.Key.C, g.Key.P));
            string? id = null; int deja = 0;
            if (choixCell.TryGetValue(g.Key, out var c)) { id = c.Id; deja = c.Nb; }
            else if (pole.Id is not null)
            {
                var proche = etat.Cellules.Where(x => !x.Archive && x.PoleId == pole.Id && !cellulesPrises.Contains(x.Id))
                    .Select(x => (x, s: Ressemblance(x.Nom, g.Texte.Ce))).Where(x => x.s >= 0.8).OrderByDescending(x => x.s).FirstOrDefault();
                if (proche.x is not null) { id = proche.x.Id; cellulesPrises.Add(id); }
            }
            var actuel = id is null ? null : etat.Cellules.First(x => x.Id == id).Nom;
            var applicable = poleApplicable.GetValueOrDefault((g.Key.C, g.Key.P));
            var action = !applicable ? "non appliqué : pôle sans contrat"
                : id is not null
                    ? (Norm(actuel) == Norm(g.Texte.Ce) ? "identique" : $"renommer « {actuel} » → « {g.Texte.Ce} »")
                    : "créer";
            celluleCible[g.Key] = (id, g.Texte.Ce);
            celluleApplicable[g.Key] = applicable;
            var unite = id is null ? null : UniteDe(etat, id);
            cellulesPlan.Add(new NoeudPlan(Cle(g.Key.C, g.Key.P, g.Key.Ce), g.Texte.C, pole.Nom ?? g.Texte.P, g.Texte.Ce, g.Texte.Ce, action, id, actuel,
                g.Lignes.Count, deja, unite?.Id, unite?.Nom ?? g.Texte.Ce));
        }

        // 5. Agents
        var agentsPlan = new List<AgentPlan>();
        for (var i = 0; i < resolus.Count; i++)
        {
            var (l, res) = resolus[i];
            var a = res.Agent;
            string? cibleCle = null;
            var remarques = new List<string>();
            string? avant = a is null ? null : Placement(etat, a.Contrat, a.Pole, a.Cellule);
            string? apres = avant;
            if (a is not null && !Vide(l.Pole) && !Vide(l.Cellule))
            {
                var cle = (CleContrat(l.Contrat), Norm(l.Pole), Norm(CorrigerFautes(l.Cellule)));
                var cel = celluleCible.GetValueOrDefault(cle);
                var pol = poleCible.GetValueOrDefault((cle.Item1, cle.Item2));
                if (!celluleApplicable.GetValueOrDefault(cle) || pol.Nom is null)
                    remarques.Add("placement non appliqué (pôle sans contrat)");
                else
                {
                    apres = $"{(Vide(l.Contrat) ? Placement(etat, a.Contrat, null, null) : l.Contrat.Trim())} › {pol.Nom} › {cel.Nom}";
                    cibleCle = Cle(cle.Item1, cle.Item2, cle.Item3);
                }
            }
            else if (a is not null && (Vide(l.Pole) || Vide(l.Cellule)))
                remarques.Add("pôle ou cellule vide dans le fichier : rattachement inchangé");

            string? roleApres = null;
            if (a is not null && RoleDeFonction(l.Fonction) is { } r)
            {
                if (RolesProteges.Contains(a.Role, StringComparer.OrdinalIgnoreCase) && !string.Equals(a.Role, r, StringComparison.OrdinalIgnoreCase))
                    remarques.Add($"rôle « {a.Role} » protégé : non changé en « {r} »");
                else roleApres = r;
            }
            else if (a is not null && !Vide(l.Fonction)) remarques.Add($"fonction « {l.Fonction} » inconnue : rôle inchangé");

            agentsPlan.Add(new AgentPlan(i + 2, cibleCle, l.Nom, a?.Id, a is null ? null : noms[a.Id], res.Mode, avant,
                a is null ? null : apres, a?.Role, roleApres,
                Responsables(l.ChefDeProjet, "Chef de projet", actifs, noms, corr),
                Responsables(l.Superviseur, "Superviseur", actifs, noms, corr),
                Responsables(l.Referent, "Référent technique", actifs, noms, corr),
                remarques, a is null ? Suggerer(l.Nom, actifs) : Array.Empty<Suggestion>()));
        }

        foreach (var x in agentsPlan.Where(y => y.Id is null))
            nonApplique.Add($"Agent « {x.NomFichier} » : {x.Correspondance}.");
        foreach (var manque in agentsPlan.SelectMany(x => x.ChefsDeProjet.Concat(x.Superviseurs).Concat(x.Referents))
                     .Where(r => r.Id is null).Select(r => $"Responsable « {r.Texte} » : {r.Correspondance}.").Distinct())
            nonApplique.Add(manque);

        var affectations = ProposerAffectations(etat, agentsPlan, polesPlan, cellulesPlan);
        return new Plan(contratsACreer, polesPlan, cellulesPlan, agentsPlan, affectations, nonApplique);
    }

    /// <summary>Unité d'une cellule : son service actif le plus nombreux (à nombre égal, le premier par nom).</summary>
    public static Service? UniteDe(Etat etat, string celluleId)
    {
        var compte = etat.Agents.Where(a => a.Actif && a.Service is not null).GroupBy(a => a.Service!).ToDictionary(g => g.Key, g => g.Count());
        return etat.Services.Where(s => !s.Archive && s.CelluleId == celluleId)
            .OrderByDescending(s => compte.GetValueOrDefault(s.Id)).ThenBy(s => s.Nom, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static IReadOnlyList<AffectationPlan> ProposerAffectations(Etat etat, IReadOnlyList<AgentPlan> agents,
        IReadOnlyList<NoeudPlan> poles, IReadOnlyList<NoeudPlan> cellules)
    {
        var roleCible = new Dictionary<Guid, string>();
        foreach (var a in etat.Agents) roleCible[a.Id] = a.Role;
        foreach (var ap in agents.Where(x => x.Id is not null && x.RoleApres is not null)) roleCible[ap.Id!.Value] = ap.RoleApres!;
        var noms = etat.Agents.ToDictionary(a => a.Id, a => $"{a.Nom} {a.Prenom}".Trim());
        var places = agents.Where(a => a.CibleCle is not null).ToList();
        var res = new List<AffectationPlan>();

        void Proposer(string kind, string role, string cle, string noeud, string? noeudId, IEnumerable<AgentPlan> lignes, Func<AgentPlan, IReadOnlyList<ResponsablePlan>> choix)
        {
            var l = lignes.ToList();
            foreach (var g in l.SelectMany(x => choix(x).Where(r => r.Id is not null).Select(r => r.Id!.Value).Distinct()).GroupBy(id => id))
            {
                if (g.Count() * 2 < l.Count) continue;
                var id = g.Key;
                var action = !string.Equals(roleCible.GetValueOrDefault(id), role, StringComparison.OrdinalIgnoreCase)
                    ? $"non : rôle « {roleCible.GetValueOrDefault(id)} » (reste responsable via la fiche des agents)"
                    : noeudId is not null && etat.Affectations.Any(x => x.Kind == kind && x.NodeId == noeudId && x.EmployeeId == id)
                        ? "déjà en place"
                        : "affecter";
                res.Add(new AffectationPlan(kind, cle, noeud, id, noms[id], g.Count(), l.Count, action));
            }
        }

        foreach (var p in poles.Where(x => x.Applicable))
            Proposer("ChefDeProjet", "Chef de projet", p.Cle, $"{p.Contrat} › {p.Nom}", p.IdExistant,
                places.Where(a => a.CibleCle!.StartsWith(p.Cle + "|", StringComparison.Ordinal)), a => a.ChefsDeProjet);
        foreach (var c in cellules.Where(x => x.Applicable))
        {
            var lignes = places.Where(a => a.CibleCle == c.Cle).ToList();
            Proposer("Superviseur", "Superviseur", c.Cle, $"{c.Contrat} › {c.Pole} › {c.Nom}", c.IdExistant, lignes, a => a.Superviseurs);
            Proposer("ReferentTechnique", "Référent technique", c.Cle, $"{c.Contrat} › {c.Pole} › {c.Nom} (unité)", c.UniteId, lignes, a => a.Referents);
        }
        return res;
    }

    private static string Placement(Etat e, Guid? contrat, string? pole, string? cellule)
    {
        var c = contrat is null ? "" : e.Contrats.FirstOrDefault(x => x.Id == contrat)?.Nom ?? "";
        var p = pole is null ? "" : e.Poles.FirstOrDefault(x => x.Id == pole)?.Nom ?? "";
        var ce = cellule is null ? "" : e.Cellules.FirstOrDefault(x => x.Id == cellule)?.Nom ?? "";
        return pole is null && cellule is null ? c : $"{c} › {p} › {ce}";
    }

    // ── Responsables ────────────────────────────────────────────────────────────────────────────────
    public static IReadOnlyList<string> Parties(string? valeur)
    {
        if (Vide(valeur)) return [];
        var morceaux = new List<string>();
        var sb = new StringBuilder();
        var v = valeur!.Trim();
        for (var i = 0; i < v.Length; i++)
        {
            var ch = v[i];
            var coupe = ch is '/' or ','
                        || (ch == '-' && ((i > 0 && v[i - 1] == ' ') || (i + 1 < v.Length && v[i + 1] == ' ')
                            || (i + 2 < v.Length && char.IsUpper(v[i + 1]) && char.IsLower(v[i + 2]))));
            if (coupe) { morceaux.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        morceaux.Add(sb.ToString());
        return morceaux.Select(m => m.Trim()).Where(m => m.Length > 0 && m != "-").ToList();
    }

    private static IReadOnlyList<ResponsablePlan> Responsables(string? valeur, string role, IReadOnlyList<Agent> actifs,
        IReadOnlyDictionary<Guid, string> noms, IReadOnlyDictionary<string, Agent> corr) =>
        Parties(valeur).Select((p, i) =>
        {
            var (a, mode) = TrouverResponsable(p, role, actifs, corr);
            return new ResponsablePlan(p, a?.Id, a is null ? null : noms[a.Id], mode, i == 0, a is null ? Suggerer(p, actifs) : Array.Empty<Suggestion>());
        }).ToList();

    public static (Agent? Agent, string Mode) TrouverResponsable(string nom, string role, IReadOnlyList<Agent> actifs,
        IReadOnlyDictionary<string, Agent>? corr = null)
    {
        if (corr is not null && corr.TryGetValue(Norm(nom), out var confirme)) return (confirme, "confirmé dans l'aperçu");
        var m = Mots(nom);
        var cands = actifs.Where(a => m.Count > 0 && m.IsSubsetOf(Mots($"{a.Nom} {a.Prenom}"))).ToList();
        var dansRole = cands.Where(a => Norm(a.Role) == Norm(role)).ToList();
        if (dansRole.Count == 1) return (dansRole[0], m.Count == 1 ? "ok (prénom seul)" : "ok");
        if (dansRole.Count > 1) return (null, "ambigu : " + string.Join(", ", dansRole.Take(5).Select(a => $"{a.Nom} {a.Prenom}")));
        if (cands.Count == 1) return (cands[0], $"trouvé, rôle actuel « {cands[0].Role} »");
        if (cands.Count > 1) return (null, "ambigu : " + string.Join(", ", cands.Take(5).Select(a => $"{a.Nom} {a.Prenom} ({a.Role})")));
        if (m.Count == 1)
        {
            // Un seul mot mal orthographié (« Benabderahman ») : un mot proche chez un seul titulaire du rôle.
            var mot = m.First();
            var proches = actifs.Where(a => Norm(a.Role) == Norm(role)
                                            && Mots($"{a.Nom} {a.Prenom}").Any(w => w.Length >= 4 && RatioLevenshtein(w, mot) >= 0.85)).ToList();
            if (proches.Count == 1) return (proches[0], "approché (un seul mot, orthographe)");
        }
        var (p, mode) = TrouverPersonne(nom, actifs, corr);
        if (p is not null) return (p, Norm(p.Role) == Norm(role) ? mode : $"{mode}, rôle actuel « {p.Role} »");
        return (null, mode);
    }

    // ── Personnes ───────────────────────────────────────────────────────────────────────────────────
    public static (Agent? Agent, string Mode) TrouverPersonne(string nom, IReadOnlyList<Agent> actifs,
        IReadOnlyDictionary<string, Agent>? corr = null)
    {
        if (corr is not null && corr.TryGetValue(Norm(nom), out var confirme)) return (confirme, "confirmé dans l'aperçu");
        var m = Mots(nom);
        if (m.Count == 0) return (null, "nom vide");
        var exacts = actifs.Where(a => Mots($"{a.Nom} {a.Prenom}").SetEquals(m)).ToList();
        if (exacts.Count == 1) return (exacts[0], "exact");
        if (exacts.Count > 1) return (null, "homonymes : " + string.Join(", ", exacts.Select(a => $"{a.Nom} {a.Prenom}")));
        var lettres = Lettres(nom);
        var parLettres = actifs.Where(a => Lettres($"{a.Nom} {a.Prenom}") == lettres).ToList();
        if (parLettres.Count == 1) return (parLettres[0], "approché (espaces / ordre)");
        var inclus = actifs.Where(a => { var k = Mots($"{a.Nom} {a.Prenom}"); return m.IsSubsetOf(k) || k.IsSubsetOf(m); }).ToList();
        if (inclus.Count == 1) return (inclus[0], "approché (prénoms)");
        if (inclus.Count > 1) return (null, "ambigu : " + string.Join(", ", inclus.Take(4).Select(a => $"{a.Nom} {a.Prenom}")));
        // Un mot identique et le reste proche (« Amal ECHETOUANI » ↔ ECH-CHETOUANI AMAL,
        // « GUENGOMBE Abed Prince » ↔ GUENGOMBEABED Nego Prince) : retenu seulement s'il n'y a qu'un candidat.
        // Prénoms en initiales (« QERRECH FZ » ↔ QERRECH Fatima Zahra) : un seul candidat.
        var parInitiales = actifs.Where(a => AvecInitiales(nom, a.Nom, a.Prenom)).ToList();
        if (parInitiales.Count == 1) return (parInitiales[0], "approché (prénoms en initiales)");
        var parReste = actifs.Where(a => RestesProches(nom, $"{a.Nom} {a.Prenom}")).ToList();
        if (parReste.Count == 1) return (parReste[0], "approché (nom composé / orthographe)");
        var cle = string.Join(" ", m.OrderBy(x => x, StringComparer.Ordinal));
        var proches = actifs.Select(a => (a, s: RatioLevenshtein(cle, string.Join(" ", Mots($"{a.Nom} {a.Prenom}").OrderBy(x => x, StringComparer.Ordinal)))))
            .OrderByDescending(x => x.s).Take(2).ToList();
        if (proches.Count > 0 && proches[0].s >= 0.88 && (proches.Count == 1 || proches[1].s < proches[0].s - 0.05))
            return (proches[0].a, $"approché (orthographe, {proches[0].s:P0})");
        return (null, proches.Count > 0 && proches[0].s >= 0.7 ? $"introuvable (le plus proche : {proches[0].a.Nom} {proches[0].a.Prenom})" : "introuvable");
    }

    /// <summary>
    /// Jusqu'à 3 comptes proches d'un nom non reconnu. Chaque mot du fichier compte 1 s'il est contenu dans un mot du
    /// compte (ou l'inverse, 3 lettres au moins), sinon sa ressemblance avec le mot le plus proche.
    /// « GUENGOMBE Abed Prince » → GUENGOMBEABED Nego Prince ; « Amal ECHETOUANI » → ECH-CHETOUANI AMAL.
    /// </summary>
    public static IReadOnlyList<Suggestion> Suggerer(string nom, IReadOnlyList<Agent> actifs)
    {
        var mots = Mots(nom).ToList();
        if (mots.Count == 0) return [];
        double Score(Agent a)
        {
            var k = Mots($"{a.Nom} {a.Prenom}").ToList();
            if (k.Count == 0) return 0;
            return mots.Average(w => k.Max(x =>
                (w.Length >= 3 && x.Length >= 3 && (x.Contains(w, StringComparison.Ordinal) || w.Contains(x, StringComparison.Ordinal)))
                    ? 1.0 : RatioLevenshtein(w, x)));
        }
        return actifs.Select(a => (a, s: Score(a))).Where(x => x.s >= 0.6)
            .OrderByDescending(x => x.s).ThenBy(x => x.a.Nom, StringComparer.Ordinal).Take(3)
            .Select(x => new Suggestion(x.a.Id, $"{x.a.Nom} {x.a.Prenom}".Trim(), x.a.Role)).ToList();
    }

    // ── Normalisation ───────────────────────────────────────────────────────────────────────────────
    public static string Norm(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : ' ');
        }
        return string.Join(" ", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Un mot de 2 ou 3 lettres égal aux initiales du prénom (« FZ » = Fatima Zahra), les autres mots formant le nom.
    /// </summary>
    public static bool AvecInitiales(string fichier, string nom, string prenom)
    {
        var f = Norm(fichier).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var initiales = string.Concat(Norm(prenom).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]));
        if (initiales.Length < 2) return false;
        var sigle = f.Where(w => w.Length is 2 or 3 && w == initiales).ToList();
        if (sigle.Count != 1) return false;
        var reste = f.Where(w => w != sigle[0]).ToHashSet();
        return reste.Count > 0 && reste.SetEquals(Mots(nom));
    }

    public static bool RestesProches(string fichier, string compte)
    {
        var f = Norm(fichier).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var k = Norm(compte).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var communs = f.Intersect(k).Where(w => w.Length >= 3).ToList();
        if (communs.Count == 0) return false;
        var rf = string.Concat(f.Where(w => !communs.Contains(w)));
        var rk = string.Concat(k.Where(w => !communs.Contains(w)));
        if (rf.Length < 4 || rk.Length < 4) return false;
        return rk.StartsWith(rf, StringComparison.Ordinal) || rf.StartsWith(rk, StringComparison.Ordinal) || RatioLevenshtein(rf, rk) >= 0.8;
    }

    private static string CleContrat(string? c) => Vide(c) ? "" : Norm(c);

    private static HashSet<string> Mots(string? s) => Norm(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    private static string Lettres(string? s) => new(Norm(s).Replace(" ", "").OrderBy(c => c).ToArray());

    private static string SansPole(string? s) =>
        string.Join(" ", Norm(s).Split(' ').Where(w => w is not ("POLE" or "DE" or "D" or "DES" or "LA" or "LE")));

    public static double Ressemblance(string? a, string? b) => RatioLevenshtein(SansPole(a), SansPole(b));

    private static double RatioLevenshtein(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return 1 - (double)d[a.Length, b.Length] / Math.Max(a.Length, b.Length);
    }
}
