using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Planning.Application.Abstractions;
using Planning.Application.PilotPlanning;
using Planning.Application.Pointage;
using Planning.Domain.Entities;
using Planning.Domain.Enums;
using Planning.Infrastructure.Helpers;
using Planning.Infrastructure.Persistence;
using G = Planning.Infrastructure.Services.Encadrement.GenerateurEncadrement;

namespace Planning.Infrastructure.Services.Encadrement;

// ───────────── Échanges avec l'écran ─────────────

/// <summary>v101 — <see cref="Libelle"/> : « Contrat › Pôle » (le pôle seul si le contrat est inconnu).</summary>
public sealed record PoleEncadrementDto(int Id, string Nom, string? Contrat, string Libelle);

/// <summary>v147 — <see cref="Pause"/> : début de la pause (« HH:mm »), facultatif ; affiché sous l'arrivée.</summary>
public sealed record HoraireEncadrementDto(int? Id, string Libelle, string Debut, string Fin, int MinSemaine, int MinSamedi, int Ordre, string? Pause = null,
    // v204 : activité de l'horaire (vide : commun à l'équipe).
    string? Activite = null);

/// <summary>v101 — <see cref="Activite"/> : cellule(s) de la personne dans le pôle (sa couleur dans le tableau).</summary>
/// <summary>v116 — <see cref="HoraireFixeId"/> : horaire fixe (superviseurs), sans rotation.</summary>
/// <summary>v147 — <see cref="ModeSamedi"/> (Groupe, Tous, TourDeRole, Jamais) ; <see cref="AlterneAvecUserId"/> : alterne son horaire fixe.</summary>
public sealed record MembreEncadrementDto(int UserId, string Nom, string? Role, int GroupeSamedi, string? Activite = null, int? HoraireFixeId = null,
    string? ModeSamedi = null, int? AlterneAvecUserId = null,
    // v204 : activité tenue dans ce planning (horaires sur lesquels la personne tourne).
    string? ActivitePlanning = null);

/// <summary>v147 — Équipe managériale (planning d'un RP et de son superviseur).</summary>
public sealed record EquipeEncadrementRequest(string Nom);

/// <summary>v116 — Responsable (superviseur) d'un planning Formation / Qualité.</summary>
public sealed record ResponsableEncadrementDto(int UserId, string Nom, string? Role);

/// <summary>v116 — Responsables d'un planning Formation / Qualité et superviseurs qu'on peut désigner.</summary>
public sealed record ResponsablesEncadrementDto(IReadOnlyList<ResponsableEncadrementDto> Responsables, IReadOnlyList<ResponsableEncadrementDto> Candidats);

/// <summary>Personne d'encadrement qu'on peut ajouter au pôle ; <see cref="DuPole"/> si elle y est rattachée.</summary>
/// <param name="AutreEquipe">v177 — Déjà membre de cette autre équipe : montré, mais seul l'Admin peut l'y prendre.</param>
public sealed record CandidatEncadrementDto(int UserId, string Nom, string? Role, string Rattachement, bool DuPole, string? Activite = null,
    string? AutreEquipe = null);

public sealed record ConfigEncadrementDto(int PoleId, IReadOnlyList<HoraireEncadrementDto> Horaires, IReadOnlyList<MembreEncadrementDto> Membres);

/// <summary>v101 — <see cref="Debut"/> / <see cref="Fin"/> : heures saisies à la main (sinon celles de l'horaire).</summary>
public sealed record CaseEncadrementDto(string Jour, int? HoraireId, string Statut, bool Manuel, string? Debut = null, string? Fin = null);

/// <summary>
/// v101 — <see cref="HoraireSemaineId"/> : horaire tenu cette semaine (rotation hebdomadaire) ;
/// <see cref="HorairePrecedentId"/> : celui de la dernière semaine travaillée.
/// </summary>
public sealed record LigneEncadrementDto(
    int UserId, string Nom, string? Role, int GroupeSamedi, IReadOnlyList<CaseEncadrementDto> Cases, int Ouvertures, int FinsDeService,
    string? Activite = null, int? HoraireSemaineId = null, int? HorairePrecedentId = null,
    // v116 : le lecteur peut corriger cette ligne.
    bool Modifiable = false,
    // v147 : samedi de la personne (Groupe, Tous, TourDeRole, Jamais).
    string? ModeSamedi = null);

public sealed record AlerteEncadrementDto(string Jour, int HoraireId, int Minimum, int Effectif);

public sealed record FerieEncadrementDto(string Jour, string Nom);

public sealed record SemaineEncadrementDto(
    int PoleId,
    string Lundi,
    // « Brouillon », « Publie », ou null si la semaine n'a pas encore été générée.
    string? Statut,
    IReadOnlyList<string> Jours,
    IReadOnlyList<HoraireEncadrementDto> Horaires,
    IReadOnlyList<LigneEncadrementDto> Lignes,
    IReadOnlyList<AlerteEncadrementDto> Alertes,
    IReadOnlyList<FerieEncadrementDto> Feries,
    int? OuvertureId,
    int? FinDeServiceId,
    // Faux quand un brouillon existe mais que le lecteur ne peut voir que le publié.
    bool Visible,
    // v116 : générer / publier, configurer ce planning ; Complet = toutes les lignes sont affichées
    // (sinon les effectifs par horaire ne se lisent pas sur les seules lignes visibles).
    bool PeutGenerer = false,
    bool PeutConfigurer = false,
    // v181 — Renommer / supprimer l'équipe : Admin et responsables désignés seulement.
    bool PeutGererEquipe = false,
    bool Complet = true,
    // v151 : e-mails mis en file à la publication (null : aucune publication dans cette réponse).
    int? EmailsEnvoyes = null,
    // v204 : ouvertures et fins de service, une par activité.
    IReadOnlyList<int>? OuvertureIds = null,
    IReadOnlyList<int>? FinDeServiceIds = null);

/// <summary>v116 — Action refusée au lecteur (403).</summary>
public sealed class EncadrementInterditException(string message) : Exception(message);

/// <summary>v101 — <see cref="Debut"/> / <see cref="Fin"/> (« HH:mm ») : heures saisies à la main, avec ou sans horaire.</summary>
public sealed record CaseEncadrementRequest(int PoleId, string Lundi, int UserId, string Jour, int? HoraireId, string Statut, string? Debut = null, string? Fin = null);

/// <summary>Erreur de saisie à montrer telle quelle (400).</summary>
public sealed class EncadrementException(string message) : Exception(message);

/// <summary>
/// v100 — Planning de l'encadrement d'un pôle : horaires et minimums, membres (avec leur groupe du samedi),
/// génération d'une semaine, corrections à la main, publication. Module séparé du planning des agents :
/// il ne lit ni n'écrit aucune de ses tables (seulement les congés validés, en lecture).
/// </summary>
public sealed class PlanningEncadrementService(
    AppDbContext db, IPlanningPerimeterResolver perimetre, IDirectoryOrgWriteClient? annuaire = null,
    INotificationEmailQueue? emails = null, ILogger<PlanningEncadrementService>? logger = null,
    Planning.Application.Presence.IPresenceService? presences = null)
{
    /// <summary>Statut spécial d'une case : rendre la case à la génération (« Auto »).</summary>
    public const string StatutAuto = "Auto";

    /// <summary>
    /// v102 — Planning managérial commun : un seul planning pour tout l'encadrement (horaires, minimums,
    /// membres, semaines), rangé sous ce numéro à la place d'un pôle. Les activités se distinguent par
    /// leurs couleurs.
    /// </summary>
    public const int Commun = 0;

    // ───────────── v116 : lecteur, plannings visibles, périmètres ─────────────

    /// <summary>
    /// Contexte du lecteur : périmètre (sous-services de sa cellule et de ses responsabilités inscrites
    /// dans Organisation RH), plannings Formation / Qualité dont il est responsable, plannings où il a sa ligne.
    /// </summary>
    public async Task<DroitsManagerial.Lecteur> LecteurAsync(int? moiId, string? role, bool global, CancellationToken ct)
    {
        var zone = new HashSet<int>();
        var responsable = new HashSet<int>();
        var membre = new HashSet<int>();
        if (moiId is int id)
        {
            var moi = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
            if (moi is not null)
            {
                zone.UnionWith(await perimetre.GetManagedSubServiceIdsAsync(moi, ct));
                if (moi.SubServiceId is int propre) zone.Add(propre);
            }
            responsable.UnionWith(await db.EncadrementGestionnaires.AsNoTracking().Where(g => g.UserId == id).Select(g => g.FloorId).ToListAsync(ct));
            membre.UnionWith(await db.EncadrementMembres.AsNoTracking().Where(m => m.UserId == id).Select(m => m.FloorId).ToListAsync(ct));
        }
        return new DroitsManagerial.Lecteur(moiId, role, global, zone, responsable, membre);
    }

    /// <summary>Plannings que le lecteur peut ouvrir : Encadrement, Formation, Qualité.</summary>
    public static IReadOnlyList<PoleEncadrementDto> PlanningsVisibles(DroitsManagerial.Lecteur l) =>
        DroitsManagerial.Plannings
            .Where(p => DroitsManagerial.VoitPlanning(l, p))
            .Select(p => new PoleEncadrementDto(p, DroitsManagerial.Nom(p), null, $"Planning {DroitsManagerial.Nom(p)}"))
            .ToList();

    /// <summary>
    /// v147 — Plannings visibles, avec les équipes managériales actives que le lecteur peut ouvrir.
    /// v149 — Seulement les équipes : les plannings automatiques (Encadrement, Formation, Qualité) sont retirés.
    /// </summary>
    public async Task<IReadOnlyList<PoleEncadrementDto>> PlanningsVisiblesAsync(DroitsManagerial.Lecteur l, CancellationToken ct) =>
        (await db.EncadrementEquipes.AsNoTracking().Where(e => e.Actif).OrderBy(e => e.Nom).ToListAsync(ct))
            .Where(e => DroitsManagerial.VoitPlanning(l, e.Numero))
            .Select(e => new PoleEncadrementDto(e.Numero, e.Nom, null, $"Planning {e.Nom}"))
            .ToList();

    // ───────────── v147 : équipes managériales — v149 : créées aussi par un RP ou un superviseur ─────────────

    public async Task<PoleEncadrementDto> CreerEquipeAsync(string? nom, DroitsManagerial.Lecteur l, int? acteurId, CancellationToken ct)
    {
        Exiger(DroitsManagerial.CreeEquipe(l), "Seuls l'Admin, les RP et les superviseurs créent une équipe.");
        var propre = NomEquipe(nom);
        if (await db.EncadrementEquipes.AnyAsync(e => e.Actif && e.Nom.ToLower() == propre.ToLower(), ct))
            throw new EncadrementException($"Une équipe « {propre} » existe déjà.");
        var plusBas = await db.EncadrementEquipes.Select(e => (int?)e.Numero).MinAsync(ct) ?? (DroitsManagerial.PremiereEquipe + 1);
        var numero = Math.Min(plusBas, DroitsManagerial.PremiereEquipe + 1) - 1;
        db.EncadrementEquipes.Add(new EncadrementEquipe { Numero = numero, Nom = propre, CreePar = acteurId });
        // v149 : un RP ou un superviseur qui crée son équipe en est responsable (il la planifie).
        if (!DroitsManagerial.EstAdmin(l) && l.Id is int moi)
            db.EncadrementGestionnaires.Add(new EncadrementGestionnaire { FloorId = numero, UserId = moi, AjoutePar = acteurId });
        await db.SaveChangesAsync(ct);
        return new PoleEncadrementDto(numero, propre, null, $"Planning {propre}");
    }

    public async Task RenommerEquipeAsync(int numero, string? nom, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        Exiger(DroitsManagerial.GereEquipe(l, numero), "Seuls l'Admin et les responsables de l'équipe la renomment.");
        var e = await db.EncadrementEquipes.FirstOrDefaultAsync(x => x.Numero == numero && x.Actif, ct)
            ?? throw new EncadrementException("Équipe introuvable.");
        e.Nom = NomEquipe(nom);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Retire l'équipe (membres et responsables libérés) ; ses semaines déjà générées restent en base.</summary>
    public async Task SupprimerEquipeAsync(int numero, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        Exiger(DroitsManagerial.GereEquipe(l, numero), "Seuls l'Admin et les responsables de l'équipe la suppriment.");
        var e = await db.EncadrementEquipes.FirstOrDefaultAsync(x => x.Numero == numero && x.Actif, ct)
            ?? throw new EncadrementException("Équipe introuvable.");
        e.Actif = false;
        db.EncadrementMembres.RemoveRange(await db.EncadrementMembres.Where(m => m.FloorId == numero).ToListAsync(ct));
        db.EncadrementGestionnaires.RemoveRange(await db.EncadrementGestionnaires.Where(g => g.FloorId == numero).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }

    private static string NomEquipe(string? nom)
    {
        var propre = (nom ?? string.Empty).Trim();
        if (propre.Length is 0 or > 80) throw new EncadrementException("Donnez un nom à l'équipe (80 caractères au plus).");
        return propre;
    }

    /// <summary>Sous-services de chaque personne : sa cellule, ses sous-services et les services qu'elle gère.</summary>
    private async Task<Dictionary<int, HashSet<int>>> PerimetresAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var liste = ids.Distinct().ToList();
        var res = liste.ToDictionary(i => i, _ => new HashSet<int>());
        if (liste.Count == 0) return res;
        foreach (var u in await db.Users.AsNoTracking().Where(u => liste.Contains(u.Id) && u.SubServiceId != null)
                     .Select(u => new { u.Id, Ss = u.SubServiceId!.Value }).ToListAsync(ct))
            res[u.Id].Add(u.Ss);
        foreach (var l in await db.UserSubServices.AsNoTracking().Where(l => liste.Contains(l.UserId))
                     .Select(l => new { l.UserId, l.SubServiceId }).ToListAsync(ct))
            res[l.UserId].Add(l.SubServiceId);
        var geres = await db.UserManagedServices.AsNoTracking().Where(l => liste.Contains(l.UserId))
            .Select(l => new { l.UserId, l.ServiceId }).ToListAsync(ct);
        if (geres.Count > 0)
        {
            var services = geres.Select(g => g.ServiceId).Distinct().ToList();
            var parService = (await db.SubServices.AsNoTracking().Where(s => services.Contains(s.ServiceId))
                    .Select(s => new { s.Id, s.ServiceId }).ToListAsync(ct))
                .GroupBy(s => s.ServiceId).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            foreach (var g in geres)
                if (parService.TryGetValue(g.ServiceId, out var ss)) res[g.UserId].UnionWith(ss);
        }
        return res;
    }

    /// <summary>
    /// Semaine telle que le lecteur la voit : lignes de son périmètre (planning Encadrement), droit de
    /// corriger chacune, droits de générer et de configurer le planning.
    /// </summary>
    private async Task<SemaineEncadrementDto> PourLecteurAsync(SemaineEncadrementDto s, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        var ids = s.Lignes.Select(x => x.UserId).ToList();
        var perimetres = await PerimetresAsync(ids, ct);
        // v182 : une équipe est gérée (générer, publier, horaires, membres, cases) par l'Admin et ses responsables
        // désignés — le RP de son contrat. Les autres RP la consultent seulement.
        var pilote = DroitsManagerial.Genere(l, s.PoleId);
        var lignes = s.Lignes
            .Where(x => DroitsManagerial.VoitLigne(l, s.PoleId, x.UserId, perimetres[x.UserId], DroitsManagerial.CategorieDe(x.Role)))
            .Select(x => x with
            {
                Modifiable = DroitsManagerial.ModifieLigne(l, s.PoleId, DroitsManagerial.CategorieDe(x.Role), perimetres[x.UserId]),
            })
            .ToList();
        return s with
        {
            Lignes = lignes,
            PeutGenerer = pilote,
            PeutConfigurer = pilote,
            PeutGererEquipe = DroitsManagerial.EstEquipe(s.PoleId) && DroitsManagerial.GereEquipe(l, s.PoleId),
            Complet = lignes.Count == s.Lignes.Count,
        };
    }

    /// <summary>
    /// v182 — Gère l'équipe (générer, publier, horaires, membres) : l'Admin et les responsables désignés de l'équipe
    /// (un RP par contrat : l'Admin désigne le RP de chaque équipe). Les autres RP la consultent.
    /// </summary>
    private Task<bool> PiloteAsync(DroitsManagerial.Lecteur l, int pole, CancellationToken ct) =>
        Task.FromResult(DroitsManagerial.Genere(l, pole));

    private const string PiloteRefuse =
        "Seuls l'Admin et les responsables de cette équipe (le RP de son contrat) la gèrent : vous pouvez la consulter.";

    private static void Exiger(bool autorise, string message)
    {
        if (!autorise) throw new EncadrementInterditException(message);
    }

    // ───────────── Pôles visibles ─────────────

    /// <summary>
    /// Pôles que le lecteur peut voir : tous pour l'Admin, les RH et l'Audit ; sinon ceux de son
    /// rattachement, de son périmètre (sous-services gérés) et des plannings d'encadrement dont il est membre.
    /// </summary>
    public async Task<HashSet<int>> PolesVisiblesAsync(int? moiId, string? role, CancellationToken ct)
    {
        if (EncadrementRegles.VoitTousLesPoles(role))
            return (await db.Floors.AsNoTracking().Where(f => !f.IsArchived).Select(f => f.Id).ToListAsync(ct)).ToHashSet();
        if (moiId is not { } id) return [];
        var moi = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (moi is null) return [];

        var sousServices = new HashSet<int>(await perimetre.GetManagedSubServiceIdsAsync(moi, ct));
        if (moi.SubServiceId is { } propre) sousServices.Add(propre);
        var sousServicesListe = sousServices.ToList();
        var poles = await db.SubServices.AsNoTracking()
            .Where(ss => sousServicesListe.Contains(ss.Id))
            .Select(ss => ss.Service.FloorId)
            .ToListAsync(ct);
        var membre = await db.EncadrementMembres.AsNoTracking().Where(m => m.UserId == moi.Id).Select(m => m.FloorId).ToListAsync(ct);
        return poles.Concat(membre).ToHashSet();
    }

    /// <summary>
    /// v101 — Pôles proposés : parmi les pôles visibles, ceux où sont rattachés des RP, superviseurs,
    /// référents techniques, formateurs ou qualiticiens (ou qui ont déjà des membres), libellés
    /// « Contrat › Pôle » d'après les contrats (activités opérationnelles) de l'annuaire.
    /// </summary>
    public async Task<IReadOnlyList<PoleEncadrementDto>> PolesAsync(HashSet<int> visibles, CancellationToken ct)
    {
        var liste = visibles.ToList();
        var floors = await db.Floors.AsNoTracking()
            .Where(f => !f.IsArchived && liste.Contains(f.Id))
            .Select(f => new { f.Id, f.Name, f.FloorNumber, f.PrimePoleId })
            .ToListAsync(ct);
        if (floors.Count == 0) return [];

        var avecEncadrement = await PolesAvecEncadrementAsync(ct);
        var contrats = await ContratsParPoleAsync(ct);
        return floors
            .Where(f => avecEncadrement.Contains(f.Id))
            .Select(f =>
            {
                var contrat = f.PrimePoleId is { Length: > 0 } pp && contrats.TryGetValue(pp.Trim(), out var c) ? c : null;
                return (f.FloorNumber, Dto: new PoleEncadrementDto(f.Id, f.Name, contrat, contrat is null ? f.Name : $"{contrat} › {f.Name}"));
            })
            .OrderBy(x => x.Dto.Contrat is null ? 1 : 0)
            .ThenBy(x => x.Dto.Contrat, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.FloorNumber)
            .ThenBy(x => x.Dto.Nom, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.Dto)
            .ToList();
    }

    /// <summary>Pôles où travaille au moins une personne d'encadrement active, ou qui ont déjà des membres.</summary>
    private async Task<HashSet<int>> PolesAvecEncadrementAsync(CancellationToken ct)
    {
        var encadrants = (await db.Users.AsNoTracking()
                .Where(u => u.IsActive)
                .Select(u => new
                {
                    u.Id,
                    Role = u.Role != null ? u.Role.Name : null,
                    Pole = u.SubService != null ? (int?)u.SubService.Service.FloorId : null,
                })
                .ToListAsync(ct))
            .Where(u => EncadrementRegles.EstEncadrement(u.Role))
            .ToList();
        var ids = encadrants.Select(u => u.Id).ToList();
        var parSousService = await db.UserSubServices.AsNoTracking()
            .Where(l => ids.Contains(l.UserId)).Select(l => l.SubService.Service.FloorId).ToListAsync(ct);
        var parService = await db.UserManagedServices.AsNoTracking()
            .Where(l => ids.Contains(l.UserId)).Select(l => l.Service.FloorId).ToListAsync(ct);
        var membres = await db.EncadrementMembres.AsNoTracking().Select(m => m.FloorId).ToListAsync(ct);
        return encadrants.Where(u => u.Pole is not null).Select(u => u.Pole!.Value)
            .Concat(parSousService).Concat(parService).Concat(membres)
            .ToHashSet();
    }

    /// <summary>
    /// Contrat de chaque pôle (identifiant Prime du pôle → nom du contrat), lu dans l'annuaire. Annuaire
    /// injoignable ou lent : dictionnaire vide, les pôles s'affichent alors sans leur contrat.
    /// </summary>
    private async Task<Dictionary<string, string>> ContratsParPoleAsync(CancellationToken ct)
    {
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (annuaire is null) return res;
        try
        {
            using var delai = CancellationTokenSource.CreateLinkedTokenSource(ct);
            delai.CancelAfter(TimeSpan.FromSeconds(5));
            foreach (var d in await annuaire.GetOperationalDepartmentsAsync(delai.Token))
            {
                var nom = (d.Name ?? string.Empty).Trim() is { Length: > 0 } n ? n : (d.Code ?? string.Empty).Trim();
                if (nom.Length == 0) continue;
                foreach (var pole in d.PoleIds ?? [])
                    if (!string.IsNullOrWhiteSpace(pole)) res[pole.Trim()] = nom;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Libellés sans contrat : rien d'autre ne dépend de l'annuaire ici.
        }
        return res;
    }

    // ───────────── Configuration : horaires et membres ─────────────

    public async Task<ConfigEncadrementDto> ConfigAsync(int pole, CancellationToken ct) =>
        new(pole, await HorairesDtoAsync(pole, ct), await MembresDtoAsync(pole, ct));

    /// <summary>v116 — Configuration lue par un lecteur qui voit ce planning.</summary>
    public async Task<ConfigEncadrementDto> ConfigAsync(int pole, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(DroitsManagerial.VoitPlanning(l, pole), "Ce planning ne fait pas partie de votre périmètre.");
        return await ConfigAsync(pole, ct);
    }

    /// <summary>
    /// Remplace les horaires du pôle. Un horaire retiré reste en base, inactif : les semaines passées
    /// gardent leur libellé.
    /// </summary>
    public async Task EnregistrerHorairesAsync(int pole, IReadOnlyList<HoraireEncadrementDto> horaires, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(await PiloteAsync(l, pole, ct), PiloteRefuse);
        if (horaires.Count > 40) throw new EncadrementException("40 horaires au plus par équipe.");
        var existants = await db.EncadrementHoraires.Where(h => h.FloorId == pole).ToListAsync(ct);
        var gardes = new HashSet<int>();
        var renommages = new List<(string Avant, string? Apres)>();
        var ordre = 0;
        foreach (var dto in horaires)
        {
            var libelle = (dto.Libelle ?? string.Empty).Trim();
            if (libelle.Length is 0 or > 60) throw new EncadrementException("Chaque horaire a un libellé (60 caractères au plus).");
            if (!TimeOnly.TryParseExact(dto.Debut, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var debut)
                || !TimeOnly.TryParseExact(dto.Fin, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fin))
                throw new EncadrementException($"« {libelle} » : heures au format HH:mm.");
            if (fin <= debut) throw new EncadrementException($"« {libelle} » : la fin doit suivre le début.");
            var activite = string.IsNullOrWhiteSpace(dto.Activite) ? null : dto.Activite.Trim();
            if (activite is { Length: > 80 }) throw new EncadrementException($"« {libelle} » : activité de 80 caractères au plus.");
            // v147 : début de pause facultatif, entre l'arrivée et la fin.
            TimeOnly? pause = null;
            if (!string.IsNullOrWhiteSpace(dto.Pause))
            {
                if (!TimeOnly.TryParseExact(dto.Pause.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var p))
                    throw new EncadrementException($"« {libelle} » : début de pause au format HH:mm.");
                if (p <= debut || p >= fin)
                    throw new EncadrementException($"« {libelle} » : la pause doit être entre l'arrivée et la fin.");
                pause = p;
            }
            if (dto.MinSemaine is < 0 or > 50 || dto.MinSamedi is < 0 or > 50)
                throw new EncadrementException($"« {libelle} » : minimum entre 0 et 50.");

            var h = dto.Id is { } id ? existants.FirstOrDefault(x => x.Id == id) : null;
            if (h is null)
            {
                h = new EncadrementHoraire { FloorId = pole };
                db.EncadrementHoraires.Add(h);
            }
            else gardes.Add(h.Id);
            if (h.Activite is { Length: > 0 } avant) renommages.Add((avant, activite));
            h.Activite = activite;
            h.Libelle = libelle;
            h.Debut = debut;
            h.Fin = fin;
            h.DebutPause = pause;
            h.MinSemaine = dto.MinSemaine;
            h.MinSamedi = dto.MinSamedi;
            h.Ordre = ordre++;
            h.Actif = true;
        }
        foreach (var h in existants.Where(x => !gardes.Contains(x.Id))) h.Actif = false;
        // v204 : activité renommée sur tous ses horaires : ses membres suivent.
        var actuelles = horaires.Select(x => G.CleActivite(x.Activite)).ToHashSet();
        foreach (var g in renommages.GroupBy(r => G.CleActivite(r.Avant)).Where(g => !actuelles.Contains(g.Key)))
        {
            var nouveaux = g.Where(r => r.Apres is not null).Select(r => r.Apres!).DistinctBy(G.CleActivite).ToList();
            if (nouveaux.Count != 1) continue;
            foreach (var m in (await db.EncadrementMembres.Where(m => m.FloorId == pole && m.ActivitePlanning != null).ToListAsync(ct))
                         .Where(m => G.CleActivite(m.ActivitePlanning) == g.Key))
                m.ActivitePlanning = nouveaux[0];
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Personnes d'encadrement actives qu'on peut ajouter au pôle : celles qui y sont rattachées
    /// (service, sous-service géré, service géré) d'abord, puis les autres — un formateur sans
    /// rattachement s'ajoute ainsi à la main.
    /// </summary>
    public async Task<IReadOnlyList<CandidatEncadrementDto>> CandidatsAsync(int pole, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(await PiloteAsync(l, pole, ct), PiloteRefuse);
        var deja = (await db.EncadrementMembres.AsNoTracking().Where(m => m.FloorId == pole).Select(m => m.UserId).ToListAsync(ct)).ToHashSet();
        var gens = await db.Users.AsNoTracking()
            .Where(u => u.IsActive)
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.LastName,
                Role = u.Role != null ? u.Role.Name : null,
                PoleService = u.SubService != null ? (int?)u.SubService.Service.FloorId : null,
                NomPole = u.SubService != null ? u.SubService.Service.Floor.Name : null,
            })
            .ToListAsync(ct);
        // v116 : chaque planning reçoit sa catégorie (Encadrement : CP, superviseurs, référents ; Formation ; Qualité).
        var candidats = gens.Where(g => EncadrementRegles.EstEncadrement(g.Role) && !deja.Contains(g.Id)
            && (!DroitsManagerial.EstPlanning(pole) || DroitsManagerial.AccepteMembre(pole, g.Role))).ToList();
        // v149 : un RP / superviseur ne propose que les personnes de rang inférieur de son périmètre, libres
        // (dans aucune autre équipe). L'Admin voit tout le monde (il déplace).
        // v177 : périmètre = celui du tableau de présence (superviseurs et référents placés dans ses unités ou désignés
        // sur la fiche de ses agents, personnes dont la fiche le désigne). Celles déjà dans une autre équipe sont
        // montrées avec son nom (l'Admin seul les déplace) au lieu de disparaître.
        var autreEquipe = new Dictionary<int, string>();
        if (DroitsManagerial.EstEquipe(pole) && !DroitsManagerial.EstAdmin(l))
        {
            candidats = candidats.Where(c => DroitsManagerial.PeutAjouter(l, DroitsManagerial.CategorieDe(c.Role))).ToList();
            var dansZone = await PersonnesDuPerimetreAsync(l, candidats.Select(c => c.Id).ToList(), ct);
            candidats = candidats.Where(c => dansZone.Contains(c.Id)).ToList();
            var ailleurs = await MembresAilleursAsync(candidats.Select(c => c.Id).ToList(), pole, ct);
            if (ailleurs.Count > 0)
            {
                var numeros = ailleurs.Select(a => a.FloorId).Distinct().ToList();
                var noms = await db.EncadrementEquipes.AsNoTracking().Where(e => numeros.Contains(e.Numero))
                    .ToDictionaryAsync(e => e.Numero, e => e.Nom, ct);
                foreach (var a in ailleurs) autreEquipe[a.UserId] = noms.GetValueOrDefault(a.FloorId, "une autre équipe");
            }
        }
        if (candidats.Count == 0) return [];

        var ids = candidats.Select(c => c.Id).ToList();
        var parSousService = await db.UserSubServices.AsNoTracking()
            .Where(l => ids.Contains(l.UserId))
            .Select(l => new { l.UserId, l.SubService.Service.FloorId })
            .ToListAsync(ct);
        var parService = await db.UserManagedServices.AsNoTracking()
            .Where(l => ids.Contains(l.UserId))
            .Select(l => new { l.UserId, l.Service.FloorId })
            .ToListAsync(ct);
        var gerePole = parSousService.Select(x => (x.UserId, x.FloorId)).Concat(parService.Select(x => (x.UserId, x.FloorId)))
            .Where(x => x.FloorId == pole).Select(x => x.UserId).ToHashSet();

        var activites = await ActivitesAsync(pole, ids, ct);
        return candidats
            .Select(c =>
            {
                var duPole = c.PoleService == pole || gerePole.Contains(c.Id);
                var rattachement = duPole ? "du pôle" : c.NomPole is { Length: > 0 } p ? p : "sans rattachement";
                return new CandidatEncadrementDto(c.Id, UserDisplayName.Format(c.FirstName, c.LastName), c.Role, rattachement, duPole,
                    activites.GetValueOrDefault(c.Id), autreEquipe.GetValueOrDefault(c.Id));
            })
            .OrderBy(c => c.AutreEquipe is not null).ThenByDescending(c => c.DuPole).ThenBy(c => c.Nom, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Remplace les membres du pôle. Un membre sans groupe du samedi valide reçoit celui qui équilibre
    /// les deux samedis.
    /// </summary>
    public async Task EnregistrerMembresAsync(int pole, IReadOnlyList<MembreEncadrementDto> membres, DroitsManagerial.Lecteur l, int? acteurId, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(await PiloteAsync(l, pole, ct), PiloteRefuse);
        var ids = membres.Select(m => m.UserId).Distinct().ToList();
        var roles = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, Role = u.Role != null ? u.Role.Name : null }).ToListAsync(ct);
        var inconnus = ids.Except(roles.Select(r => r.Id)).ToList();
        if (inconnus.Count > 0) throw new EncadrementException("Une des personnes choisies n'existe plus ou est désactivée.");
        var horsEncadrement = roles.Where(r => !EncadrementRegles.EstEncadrement(r.Role)).ToList();
        if (horsEncadrement.Count > 0)
            throw new EncadrementException("Seuls les RP, superviseurs, référents techniques, formateurs et qualiticiens font partie de ce planning.");
        if (DroitsManagerial.EstPlanning(pole) && roles.Any(r => !DroitsManagerial.AccepteMembre(pole, r.Role)))
            throw new EncadrementException(pole switch
            {
                DroitsManagerial.Formation => "Le planning Formation reçoit les formateurs et l'équipe formation.",
                DroitsManagerial.Qualite => "Le planning Qualité reçoit les qualiticiens.",
                _ => "Le planning Encadrement reçoit les chefs de projet, superviseurs et référents techniques.",
            });
        // v149 : un RP / superviseur n'ajoute que des personnes de rang inférieur de son périmètre (celles déjà
        // dans l'équipe, ajoutées par un autre responsable ou l'Admin, restent).
        if (DroitsManagerial.EstEquipe(pole) && !DroitsManagerial.EstAdmin(l))
        {
            var dejaLa = (await db.EncadrementMembres.AsNoTracking().Where(m => m.FloorId == pole).Select(m => m.UserId).ToListAsync(ct)).ToHashSet();
            var nouveaux = roles.Where(r => !dejaLa.Contains(r.Id)).ToList();
            var nomDe = membres.DistinctBy(m => m.UserId).ToDictionary(m => m.UserId, m => m.Nom);
            var rangTropHaut = nouveaux.FirstOrDefault(r => !DroitsManagerial.PeutAjouter(l, DroitsManagerial.CategorieDe(r.Role)));
            if (rangTropHaut is not null)
                throw new EncadrementException($"{nomDe.GetValueOrDefault(rangTropHaut.Id, "Une personne")} : vous ne pouvez ajouter que des personnes de rang inférieur au vôtre.");
            var dansZone = await PersonnesDuPerimetreAsync(l, nouveaux.Select(r => r.Id).ToList(), ct);
            var hors = nouveaux.FirstOrDefault(r => !dansZone.Contains(r.Id));
            if (hors is not null)
                throw new EncadrementException($"{nomDe.GetValueOrDefault(hors.Id, "Une personne")} ne fait pas partie de votre périmètre.");
        }
        // v116 : horaire fixe = un horaire actif de ce planning.
        var horairesDuPlanning = (await db.EncadrementHoraires.AsNoTracking().Where(h => h.FloorId == pole && h.Actif).Select(h => h.Id).ToListAsync(ct)).ToHashSet();
        if (membres.Any(m => m.HoraireFixeId is int hf && !horairesDuPlanning.Contains(hf)))
            throw new EncadrementException("L'horaire fixe doit être un horaire de ce planning.");
        // v147 : « alterne avec » = une autre personne de ce planning ; les deux ont un horaire fixe (ils l'échangent
        // une semaine sur deux).
        var parId = membres.DistinctBy(m => m.UserId).ToDictionary(m => m.UserId);
        foreach (var m in parId.Values.Where(m => m.AlterneAvecUserId is not null))
        {
            var p = m.AlterneAvecUserId!.Value;
            if (p == m.UserId || !parId.TryGetValue(p, out var autre))
                throw new EncadrementException($"{m.Nom} : « alterne avec » doit désigner une autre personne de ce planning.");
            if (m.HoraireFixeId is null || autre.HoraireFixeId is null)
                throw new EncadrementException($"{m.Nom} et {autre.Nom} : donnez un horaire fixe à chacun pour qu'ils l'échangent chaque semaine.");
        }

        // v147 : une personne n'a qu'un planning. L'Admin la déplace ; un responsable d'équipe ne prend pas
        // quelqu'un d'une autre équipe. v149 : seules les équipes actives comptent (plannings automatiques retirés).
        if (DroitsManagerial.EstEquipe(pole))
        {
            var ailleurs = await MembresAilleursAsync(ids, pole, ct);
            if (ailleurs.Count > 0)
            {
                if (!DroitsManagerial.EstAdmin(l))
                {
                    var nom = parId.TryGetValue(ailleurs[0].UserId, out var x) ? x.Nom : "Une personne";
                    var equipe = await db.EncadrementEquipes.AsNoTracking().Where(e => e.Numero == ailleurs[0].FloorId)
                        .Select(e => e.Nom).FirstOrDefaultAsync(ct);
                    throw new EncadrementException(
                        $"{nom} fait déjà partie de l'équipe « {equipe} » : demandez à ses responsables de la retirer, ou à l'Admin de la déplacer.");
                }
                db.EncadrementMembres.RemoveRange(ailleurs);
            }
        }

        var existants = await db.EncadrementMembres.Where(m => m.FloorId == pole).ToListAsync(ct);
        db.EncadrementMembres.RemoveRange(existants.Where(e => !ids.Contains(e.UserId)));
        var groupes = new List<int>();
        // v204 : activités des horaires de ce planning ; une activité qui n'existe plus est retirée du membre.
        var activites = (await db.EncadrementHoraires.AsNoTracking().Where(h => h.FloorId == pole && h.Actif && h.Activite != null)
                .Select(h => h.Activite!).ToListAsync(ct))
            .DistinctBy(G.CleActivite).ToDictionary(a => G.CleActivite(a));
        foreach (var dto in membres.DistinctBy(m => m.UserId))
        {
            var activitePlanning = activites.GetValueOrDefault(G.CleActivite(dto.ActivitePlanning));
            var e = existants.FirstOrDefault(x => x.UserId == dto.UserId);
            var groupe = dto.GroupeSamedi is 1 or 2 ? dto.GroupeSamedi : G.GroupePourNouveau(groupes);
            var mode = EncadrementSamedi.Normaliser(dto.ModeSamedi);
            if (e is null)
                db.EncadrementMembres.Add(new EncadrementMembre
                {
                    FloorId = pole, UserId = dto.UserId, GroupeSamedi = groupe, AjoutePar = acteurId, HoraireFixeId = dto.HoraireFixeId,
                    ModeSamedi = mode, AlterneAvecUserId = dto.AlterneAvecUserId, ActivitePlanning = activitePlanning,
                });
            else
            {
                e.GroupeSamedi = groupe;
                e.HoraireFixeId = dto.HoraireFixeId;
                e.ModeSamedi = mode;
                e.AlterneAvecUserId = dto.AlterneAvecUserId;
                e.ActivitePlanning = activitePlanning;
            }
            groupes.Add(groupe);
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Semaine ─────────────

    /// <summary>v116 — Semaine vue par un lecteur (lignes de son périmètre, droits par ligne).</summary>
    public async Task<SemaineEncadrementDto> SemaineAsync(int pole, DateOnly lundi, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(DroitsManagerial.VoitPlanning(l, pole), "Ce planning ne fait pas partie de votre périmètre.");
        return await PourLecteurAsync(await SemaineAsync(pole, lundi, DroitsManagerial.VoitBrouillon(l, pole), ct), l, ct);
    }

    public async Task<SemaineEncadrementDto> SemaineAsync(int pole, DateOnly lundi, bool voirBrouillon, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        lundi = EncadrementRegles.LundiDe(lundi);
        var horaires = await HorairesAsync(pole, ct);
        var membres = await MembresDtoAsync(pole, ct);
        var planning = await db.EncadrementPlannings.AsNoTracking().FirstOrDefaultAsync(p => p.FloorId == pole && p.Lundi == lundi, ct);
        var visible = planning is not null && (planning.Statut == EncadrementPlanningStatuts.Publie || voirBrouillon);

        var cases = new List<G.Case>();
        var heures = new Dictionary<(int, DateOnly), (TimeOnly? Debut, TimeOnly? Fin)>();
        var precedents = new Dictionary<int, int?>();
        if (visible)
        {
            var ids = membres.Select(m => m.UserId).ToList();
            var lignes = await db.EncadrementAffectations.AsNoTracking()
                .Where(a => a.PlanningId == planning!.Id && ids.Contains(a.UserId))
                .Select(a => new { a.UserId, a.Jour, a.HoraireId, a.Statut, a.Manuel, a.Debut, a.Fin })
                .ToListAsync(ct);
            cases = lignes.Select(a => new G.Case(a.UserId, a.Jour, a.HoraireId, a.Statut, a.Manuel)).ToList();
            foreach (var a in lignes.Where(a => a.Debut is not null || a.Fin is not null)) heures[(a.UserId, a.Jour)] = (a.Debut, a.Fin);
            // v151 : un congé validé ou un motif d'absence saisi dans Présence (arrêt maladie…) après la
            // génération s'affiche en congé ce jour-là, sans toucher au planning enregistré.
            var absents = await AbsencesAsync(ids, lundi, ct);
            // v184 : un jour de repos (samedi non travaillé…) reste « Repos » : l'absence n'y compte pas.
            cases = cases.Select(c => absents.Contains((c.UserId, c.Jour)) && c.Statut != EncadrementStatuts.Conge
                                      && c.Statut != EncadrementStatuts.Repos
                ? c with { HoraireId = null, Statut = EncadrementStatuts.Conge }
                : c).ToList();
            foreach (var a in absents.Where(a => cases.Any(c => c.UserId == a.UserId && c.Jour == a.Jour && c.Statut == EncadrementStatuts.Conge)))
                heures.Remove(a);
            precedents = (await HistoriqueAsync(pole, lundi, horaires, ids, ct)).ToDictionary(h => h.UserId, h => h.HorairePrecedent);
        }
        return Composer(pole, lundi, planning?.Statut, horaires, await HorairesDtoAsync(pole, ct), membres, cases, heures, precedents,
            visible || planning is null);
    }

    /// <summary>
    /// Génère (ou régénère) le brouillon de la semaine : les cases corrigées à la main sont gardées, les
    /// autres recalculées. Une semaine publiée doit d'abord être dépubliée.
    /// </summary>
    public async Task<SemaineEncadrementDto> GenererAsync(int pole, DateOnly lundi, DroitsManagerial.Lecteur l, int? acteurId, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(await PiloteAsync(l, pole, ct), PiloteRefuse);
        return await PourLecteurAsync(await GenererAsync(pole, lundi, acteurId, ct), l, ct);
    }

    private async Task<SemaineEncadrementDto> GenererAsync(int pole, DateOnly lundi, int? acteurId, CancellationToken ct)
    {
        lundi = EncadrementRegles.LundiDe(lundi);
        var horaires = await HorairesAsync(pole, ct);
        var membres = await MembresDtoAsync(pole, ct);
        if (membres.Count == 0) throw new EncadrementException("Ajoutez d'abord les membres du planning (onglet Membres).");
        membres = AvecActivites(membres, horaires);

        var planning = await db.EncadrementPlannings.FirstOrDefaultAsync(p => p.FloorId == pole && p.Lundi == lundi, ct);
        if (planning?.Statut == EncadrementPlanningStatuts.Publie)
            throw new EncadrementException("Cette semaine est publiée : dépubliez-la avant de la régénérer.");
        if (planning is null)
        {
            planning = new EncadrementPlanning { FloorId = pole, Lundi = lundi };
            db.EncadrementPlannings.Add(planning);
            await db.SaveChangesAsync(ct);
        }

        var ids = membres.Select(m => m.UserId).ToList();
        var samedi = lundi.AddDays(5);
        var lignes = await db.EncadrementAffectations.Where(a => a.PlanningId == planning.Id).ToListAsync(ct);
        var figees = lignes.Where(a => a.Manuel && ids.Contains(a.UserId))
            .Select(a => new G.CaseFigee(a.UserId, a.Jour, a.HoraireId, a.Statut)).ToList();

        // v151 : congés validés et motifs d'absence saisis dans Présence (arrêt maladie, absence…).
        var conges = await AbsencesAsync(ids, lundi, ct);

        var historique = await HistoriqueAsync(pole, lundi, horaires, ids, ct);
        // v147 : alternance des horaires fixes (une semaine sur deux) et personne de garde du samedi à tour de rôle.
        var fixes = G.HorairesFixesDeLaSemaine(membres.Select(m => (m.UserId, m.HoraireFixeId, m.AlterneAvecUserId)).ToList(), lundi);
        var tour = await TourDuSamediAsync(lundi, ct);
        // v204 : rotation dans l'activité de chacun (sans activité : rotation commune, comme avant).
        var resultat = G.GenererParActivite(
            lundi,
            membres.Select(m => new G.Membre(m.UserId, m.GroupeSamedi, fixes.GetValueOrDefault(m.UserId), m.ModeSamedi ?? EncadrementSamedi.Groupe, m.ActivitePlanning)).ToList(),
            horaires,
            conges,
            figees,
            historique,
            tour);

        // Les cases recalculées sont réécrites sur place (pas de suppression puis réinsertion de la même clé) ;
        // les cases manuelles des membres restent ; les lignes des anciens membres disparaissent.
        var maintenant = DateTime.UtcNow;
        var reutilisables = lignes.Where(a => !a.Manuel && ids.Contains(a.UserId)).ToDictionary(a => (a.UserId, a.Jour));
        foreach (var c in resultat.Cases.Where(c => !c.Manuel))
        {
            if (!reutilisables.Remove((c.UserId, c.Jour), out var ligne))
            {
                ligne = new EncadrementAffectation { PlanningId = planning.Id, UserId = c.UserId, Jour = c.Jour };
                db.EncadrementAffectations.Add(ligne);
            }
            ligne.HoraireId = c.HoraireId;
            ligne.Statut = c.Statut;
            ligne.Debut = null;
            ligne.Fin = null;
            ligne.Manuel = false;
            ligne.UpdatedAt = maintenant;
            ligne.UpdatedBy = acteurId;
        }
        db.EncadrementAffectations.RemoveRange(reutilisables.Values.Concat(lignes.Where(a => !ids.Contains(a.UserId))));
        planning.GenereLe = maintenant;
        planning.GenerePar = acteurId;
        await db.SaveChangesAsync(ct);

        var heures = lignes.Where(a => a.Manuel && ids.Contains(a.UserId) && (a.Debut is not null || a.Fin is not null))
            .ToDictionary(a => (a.UserId, a.Jour), a => (a.Debut, a.Fin));
        return Composer(pole, lundi, planning.Statut, horaires, await HorairesDtoAsync(pole, ct), membres, resultat.Cases, heures,
            historique.ToDictionary(h => h.UserId, h => h.HorairePrecedent), true);
    }

    /// <summary>Correction d'une case (gardée par les générations suivantes), ou « Auto » pour la rendre à la génération.</summary>
    public async Task ModifierCaseAsync(CaseEncadrementRequest r, DroitsManagerial.Lecteur l, int? acteurId, CancellationToken ct)
    {
        await PoleExisteAsync(r.PoleId, ct);
        // v116 : lignes des CP et superviseurs = Admin ; référents = Admin, CP et superviseurs de leur périmètre ;
        // Formation / Qualité = Admin et leurs responsables.
        var roleMembre = await db.Users.AsNoTracking().Where(u => u.Id == r.UserId).Select(u => u.Role != null ? u.Role.Name : null).FirstOrDefaultAsync(ct);
        var perimetreMembre = (await PerimetresAsync([r.UserId], ct))[r.UserId];
        Exiger(DroitsManagerial.ModifieLigne(l, r.PoleId, DroitsManagerial.CategorieDe(roleMembre), perimetreMembre),
            DroitsManagerial.EstEquipe(r.PoleId)
                ? "Vous ne pouvez pas modifier cette ligne : cette équipe est modifiée par l'Admin et ses responsables (le RP de son contrat)."
                : "Vous ne pouvez pas modifier cette ligne : lignes des chefs de projet et des superviseurs réservées à l'Admin, "
                  + "référents techniques modifiables par leur chef de projet ou leur superviseur.");
        if (!DateOnly.TryParseExact(r.Lundi, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var lundi)
            || !DateOnly.TryParseExact(r.Jour, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jour))
            throw new EncadrementException("Dates au format aaaa-mm-jj.");
        lundi = EncadrementRegles.LundiDe(lundi);
        if (jour < lundi || jour > lundi.AddDays(5)) throw new EncadrementException("Ce jour n'appartient pas à la semaine (lundi → samedi).");
        if (!await db.EncadrementMembres.AnyAsync(m => m.FloorId == r.PoleId && m.UserId == r.UserId, ct))
            throw new EncadrementException("Cette personne ne fait pas partie du planning managérial.");

        var auto = r.Statut == StatutAuto;
        if (!auto && !EncadrementStatuts.EstValide(r.Statut)) throw new EncadrementException("Statut inconnu.");
        int? horaire = null;
        TimeOnly? debut = null, fin = null;
        if (!auto && r.Statut == EncadrementStatuts.Travail)
        {
            // v101 : heures saisies à la main — sur un horaire (ajusté) ou sans horaire (horaire libre).
            var saisie = !string.IsNullOrWhiteSpace(r.Debut) || !string.IsNullOrWhiteSpace(r.Fin);
            if (saisie)
            {
                if (!TimeOnly.TryParseExact(r.Debut?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    || !TimeOnly.TryParseExact(r.Fin?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                    throw new EncadrementException("Heures au format HH:mm (début et fin).");
                if (f <= d) throw new EncadrementException("L'heure de fin doit suivre l'heure de début.");
                (debut, fin) = (d, f);
            }
            if (r.HoraireId is { } hid)
            {
                if (!await db.EncadrementHoraires.AnyAsync(h => h.Id == hid && h.FloorId == r.PoleId && h.Actif, ct))
                    throw new EncadrementException("Choisissez un horaire du planning.");
                horaire = hid;
            }
            else if (!saisie)
                throw new EncadrementException("Choisissez un horaire du planning, ou saisissez les heures.");
        }

        var planning = await db.EncadrementPlannings.FirstOrDefaultAsync(p => p.FloorId == r.PoleId && p.Lundi == lundi, ct);
        if (planning is null)
        {
            if (auto) return;
            planning = new EncadrementPlanning { FloorId = r.PoleId, Lundi = lundi };
            db.EncadrementPlannings.Add(planning);
            await db.SaveChangesAsync(ct);
        }

        var ligne = await db.EncadrementAffectations.FirstOrDefaultAsync(a => a.PlanningId == planning.Id && a.UserId == r.UserId && a.Jour == jour, ct);
        if (auto)
        {
            if (ligne is not null) { ligne.Manuel = false; ligne.Debut = null; ligne.Fin = null; ligne.UpdatedAt = DateTime.UtcNow; ligne.UpdatedBy = acteurId; }
        }
        else
        {
            if (ligne is null)
            {
                ligne = new EncadrementAffectation { PlanningId = planning.Id, UserId = r.UserId, Jour = jour };
                db.EncadrementAffectations.Add(ligne);
            }
            ligne.HoraireId = horaire;
            ligne.Statut = r.Statut;
            ligne.Debut = debut;
            ligne.Fin = fin;
            ligne.Manuel = true;
            ligne.UpdatedAt = DateTime.UtcNow;
            ligne.UpdatedBy = acteurId;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>v151 — Renvoie le nombre d'e-mails mis en file (0 à la dépublication).</summary>
    public async Task<int> PublierAsync(int pole, DateOnly lundi, bool publier, DroitsManagerial.Lecteur l, int? acteurId, CancellationToken ct)
    {
        await PoleExisteAsync(pole, ct);
        Exiger(await PiloteAsync(l, pole, ct), PiloteRefuse);
        lundi = EncadrementRegles.LundiDe(lundi);
        var planning = await db.EncadrementPlannings.FirstOrDefaultAsync(p => p.FloorId == pole && p.Lundi == lundi, ct)
            ?? throw new EncadrementException("Générez d'abord la semaine.");
        var dejaPublie = planning.PublieLe is not null;
        if (publier)
        {
            planning.Statut = EncadrementPlanningStatuts.Publie;
            planning.PublieLe = DateTime.UtcNow;
            planning.PubliePar = acteurId;
        }
        else
        {
            planning.Statut = EncadrementPlanningStatuts.Brouillon;
        }
        await db.SaveChangesAsync(ct);
        // v151 : la semaine publiée part directement dans la boîte mail de chaque membre.
        return publier ? await EnvoyerParEmailAsync(pole, lundi, dejaPublie, ct) : 0;
    }

    // ───────────── v116 : responsables des plannings Formation / Qualité ─────────────

    public async Task<ResponsablesEncadrementDto> ResponsablesAsync(int pole, DroitsManagerial.Lecteur l, CancellationToken ct)
    {
        Exiger(!DroitsManagerial.EstRetire(pole) && DroitsManagerial.EstPlanning(pole) && DroitsManagerial.VoitPlanning(l, pole),
            "Ce planning ne fait pas partie de votre périmètre.");
        var ids = (await db.EncadrementGestionnaires.AsNoTracking().Where(g => g.FloorId == pole).Select(g => g.UserId).ToListAsync(ct)).ToHashSet();
        var gens = (await db.Users.AsNoTracking()
                .Where(u => u.IsActive || ids.Contains(u.Id))
                .Select(u => new { u.Id, u.FirstName, u.LastName, Role = u.Role != null ? u.Role.Name : null })
                .ToListAsync(ct))
            .Where(u => ids.Contains(u.Id) || DroitsManagerial.PeutEtreResponsable(pole, u.Role))
            .Select(u => new ResponsableEncadrementDto(u.Id, UserDisplayName.Format(u.FirstName, u.LastName), u.Role))
            .OrderBy(u => u.Nom, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new ResponsablesEncadrementDto(
            gens.Where(g => ids.Contains(g.UserId)).ToList(),
            DroitsManagerial.DesigneResponsables(l, pole) ? gens.Where(g => !ids.Contains(g.UserId)).ToList() : []);
    }

    public async Task<ResponsablesEncadrementDto> EnregistrerResponsablesAsync(
        int pole, IReadOnlyList<int> userIds, DroitsManagerial.Lecteur l, int? acteurId, CancellationToken ct)
    {
        Exiger(DroitsManagerial.EstPlanning(pole) && DroitsManagerial.DesigneResponsables(l, pole),
            "Seuls l'Admin et les responsables de l'équipe désignent ses responsables.");
        await PoleExisteAsync(pole, ct);
        var voulus = userIds.Distinct().ToList();
        // v149 : un responsable ne se retire pas lui-même (un autre responsable ou l'Admin peut le faire).
        if (!DroitsManagerial.EstAdmin(l) && l.Id is int moi && !voulus.Contains(moi))
            throw new EncadrementException("Vous restez responsable de cette équipe : un autre responsable ou l'Admin peut vous retirer.");
        var roles = await db.Users.AsNoTracking().Where(u => voulus.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, Role = u.Role != null ? u.Role.Name : null }).ToListAsync(ct);
        if (roles.Count != voulus.Count || roles.Any(r => !DroitsManagerial.PeutEtreResponsable(pole, r.Role)))
            throw new EncadrementException(DroitsManagerial.EstEquipe(pole)
                ? "Les responsables d'une équipe sont des chefs de projet (RP) ou des superviseurs actifs."
                : "Les responsables sont des superviseurs actifs.");
        var existants = await db.EncadrementGestionnaires.Where(g => g.FloorId == pole).ToListAsync(ct);
        db.EncadrementGestionnaires.RemoveRange(existants.Where(e => !voulus.Contains(e.UserId)));
        foreach (var id in voulus.Where(id => existants.All(e => e.UserId != id)))
            db.EncadrementGestionnaires.Add(new EncadrementGestionnaire { FloorId = pole, UserId = id, AjoutePar = acteurId });
        await db.SaveChangesAsync(ct);
        return await ResponsablesAsync(pole, l, ct);
    }

    private const int Encadrement_ = DroitsManagerial.Encadrement;

    /// <summary>
    /// v147 — Personne de garde du samedi parmi les membres « à tour de rôle » de tous les plannings (actifs, pas
    /// en congé validé ce samedi-là) : une par samedi, chacun son tour.
    /// </summary>
    private async Task<int?> TourDuSamediAsync(DateOnly lundi, CancellationToken ct)
    {
        var samedi = lundi.AddDays(5);
        var candidats = await db.EncadrementMembres.AsNoTracking()
            .Where(m => m.ModeSamedi == EncadrementSamedi.TourDeRole
                && db.Users.Any(u => u.Id == m.UserId && u.IsActive)
                // v149 : seulement les équipes actives (plannings automatiques retirés).
                && m.FloorId <= DroitsManagerial.PremiereEquipe && db.EncadrementEquipes.Any(e => e.Numero == m.FloorId && e.Actif))
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(ct);
        if (candidats.Count == 0) return null;
        // v151 : congé validé ou motif d'absence saisi dans Présence ce samedi-là : il passe son tour.
        var enConge = (await AbsencesAsync(candidats, lundi, ct)).Where(a => a.Jour == samedi).Select(a => a.UserId).ToHashSet();
        return G.TourDuSamedi(candidats.Where(c => !enConge.Contains(c)), lundi);
    }

    // ───────────── Interne ─────────────

    /// <summary>
    /// v151 — Jours d'absence de la semaine (lundi → samedi) : congés validés et motifs d'absence saisis dans
    /// le tableau de présence (arrêt maladie, absence…, comme pour le planning des pilotes).
    /// </summary>
    private async Task<HashSet<(int UserId, DateOnly Jour)>> AbsencesAsync(IReadOnlyCollection<int> ids, DateOnly lundi, CancellationToken ct)
    {
        var res = new HashSet<(int UserId, DateOnly Jour)>();
        if (ids.Count == 0) return res;
        var samedi = lundi.AddDays(5);
        var conges = await db.Conges.AsNoTracking()
            .Where(c => ids.Contains(c.UserId) && c.Status == CongeStatus.Approved && c.StartDate <= samedi && c.EndDate >= lundi)
            .Select(c => new { c.UserId, c.StartDate, c.EndDate })
            .ToListAsync(ct);
        conges.AddRange((await PresenceAbsencesPlanning.CongesVirtuelsAsync(db, ids, lundi, samedi, ct))
            .Select(c => new { c.UserId, c.StartDate, c.EndDate }));
        foreach (var c in conges)
            foreach (var j in G.Jours(lundi).Where(j => j >= c.StartDate && j <= c.EndDate))
                res.Add((c.UserId, j));
        return res;
    }

    /// <summary>
    /// v151 — À la publication, chaque membre reçoit sa semaine sur son adresse professionnelle (même e-mail que
    /// le planning des pilotes : arrivée et début de pause par jour ; congé, repos). Passe par la file d'envoi.
    /// </summary>
    private async Task<int> EnvoyerParEmailAsync(int pole, DateOnly lundi, bool miseAJour, CancellationToken ct)
    {
        if (emails is null) return 0;
        try
        {
            if (!await emails.IsEnabledAsync(ct))
            {
                logger?.LogWarning("Envoi e-mail non configuré : planning managérial {Pole} du {Lundi} non envoyé.", pole, lundi);
                return 0;
            }
            var semaine = await SemaineAsync(pole, lundi, voirBrouillon: true, ct);
            var nomPlanning = await db.EncadrementEquipes.AsNoTracking().Where(e => e.Numero == pole).Select(e => e.Nom).FirstOrDefaultAsync(ct)
                              ?? "Planning managérial";
            var horaires = semaine.Horaires.Where(h => h.Id is not null).ToDictionary(h => h.Id!.Value);
            var ids = semaine.Lignes.Select(x => x.UserId).ToList();
            var gens = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive)
                .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email }).ToDictionaryAsync(u => u.Id, ct);
            var code = $"{ISOWeek.GetYear(lundi.ToDateTime(TimeOnly.MinValue))}-W{ISOWeek.GetWeekOfYear(lundi.ToDateTime(TimeOnly.MinValue)):D2}";
            var sujet = PilotPlanningEmailComposer.Subject(code, miseAJour);
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmm");
            var envoyes = 0;
            foreach (var ligne in semaine.Lignes)
            {
                if (!gens.TryGetValue(ligne.UserId, out var u)) continue;
                if (!PilotPlanningEmailComposer.IsValidPersonalEmail(u.Email))
                {
                    logger?.LogWarning("Membre {UserId} sans adresse professionnelle valide : planning managérial non envoyé.", u.Id);
                    continue;
                }
                var jours = ligne.Cases.Select(c => LigneEmail(c, horaires)).ToList();
                var html = PilotPlanningEmailComposer.BuildHtml(u.FirstName ?? "", u.LastName ?? "", code, nomPlanning, lundi, jours);
                var cle = $"managerial:{pole}:{lundi:yyyyMMdd}:{(miseAJour ? "maj" : "pub")}:{stamp}:u{u.Id}";
                if (await emails.EnqueueDirectAsync(u.Id, u.Email!, PilotPlanningPersonalEmailService.Category, sujet, html, cle, ct))
                    envoyes++;
            }
            logger?.LogInformation("Planning managérial {Pole} du {Lundi} : {N} e-mail(s) mis en file.", pole, lundi, envoyes);
            return envoyes;
        }
        catch (Exception ex)
        {
            // La publication reste faite : l'e-mail ne doit jamais la faire échouer.
            logger?.LogWarning(ex, "Mise en file des e-mails du planning managérial {Pole} échouée.", pole);
            return 0;
        }
    }

    /// <summary>v151 — Case du planning managérial → ligne de l'e-mail (arrivée, début de pause).</summary>
    public static PilotPlanningDayRow LigneEmail(CaseEncadrementDto c, IReadOnlyDictionary<int, HoraireEncadrementDto> horaires)
    {
        var jour = DateOnly.ParseExact(c.Jour, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var h = c.HoraireId is int id && horaires.TryGetValue(id, out var x) ? x : null;
        var conge = c.Statut == EncadrementStatuts.Conge;
        var ferie = c.Statut == EncadrementStatuts.Ferie;
        var travail = c.Statut == EncadrementStatuts.Travail;
        return new PilotPlanningDayRow(
            jour,
            travail ? h?.Libelle ?? "Travail" : c.Statut,
            travail ? c.Debut ?? h?.Debut ?? "" : "",
            travail ? c.Fin ?? h?.Fin ?? "" : "",
            travail ? h?.Pause : null,
            conge,
            ferie);
    }

    /// <summary>v149 — Appartenances à une autre équipe active.</summary>
    private Task<List<EncadrementMembre>> MembresAilleursAsync(IReadOnlyCollection<int> ids, int pole, CancellationToken ct) =>
        db.EncadrementMembres
            .Where(m => ids.Contains(m.UserId) && m.FloorId != pole && m.FloorId <= DroitsManagerial.PremiereEquipe
                        && db.EncadrementEquipes.Any(e => e.Numero == m.FloorId && e.Actif))
            .ToListAsync(ct);

    /// <summary>
    /// v177 — Personnes du périmètre du lecteur, parmi <paramref name="ids"/> : le même que son tableau de présence
    /// (agents de ses unités, superviseurs et référents placés dans ses unités ou désignés sur la fiche de ses
    /// agents, personnes dont la fiche le désigne, de rang inférieur). Sans le service des présences (tests) :
    /// règle v149.
    /// </summary>
    private async Task<HashSet<int>> PersonnesDuPerimetreAsync(DroitsManagerial.Lecteur l, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0 || l.Id is not int moiId) return new HashSet<int>();
        if (presences is null) return await DansPerimetreAsync(l, ids, ct);
        var moi = await db.Users.AsNoTracking().Where(u => u.Id == moiId)
            .Select(u => new { u.AuthUserId, u.Guid, u.Email }).FirstOrDefaultAsync(ct);
        if (moi is null) return new HashSet<int>();
        var auteur = await presences.ResoudreAsync(new Planning.Application.Presence.PresenceViewer(
            moi.AuthUserId, moi.Guid == Guid.Empty ? null : moi.Guid, moi.Email, l.Role, Global: false, EncadrementVoir: true), ct);
        return auteur.Agents is null ? ids.ToHashSet() : ids.Where(auteur.Agents.Contains).ToHashSet();
    }

    /// <summary>
    /// v149 — Personnes du périmètre du lecteur : placées dans ses unités (ou les gérant), dont la fiche le désigne
    /// (chef de projet, superviseur, référent, responsable ajouté), ou désignées sur la fiche d'un agent de ses unités.
    /// </summary>
    private async Task<HashSet<int>> DansPerimetreAsync(DroitsManagerial.Lecteur l, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var res = new HashSet<int>();
        if (ids.Count == 0 || l.Id is not int moiId) return res;
        var perimetres = await PerimetresAsync(ids, ct);
        res.UnionWith(ids.Where(i => perimetres[i].Overlaps(l.Perimetre)));
        var moi = await db.Users.AsNoTracking().Where(u => u.Id == moiId).Select(u => u.Guid).FirstOrDefaultAsync(ct);
        if (moi == Guid.Empty) return res;

        var reste = ids.Where(i => !res.Contains(i)).ToList();
        if (reste.Count == 0) return res;
        var fiches = await db.UserHrProfiles.AsNoTracking()
            .Where(p => reste.Contains(p.UserId))
            .Select(p => new { p.UserId, p.ChefDeProjetId, p.SuperviseurId, p.ReferentTechniqueId, p.ResponsablesSupplementaires })
            .ToListAsync(ct);
        res.UnionWith(fiches
            .Where(f => f.ChefDeProjetId == moi || f.SuperviseurId == moi || f.ReferentTechniqueId == moi
                        || ResponsablesSupplementaires.Lire(f.ResponsablesSupplementaires).Contient(moi))
            .Select(f => f.UserId));

        reste = ids.Where(i => !res.Contains(i)).ToList();
        if (reste.Count == 0 || l.Perimetre.Count == 0) return res;
        var guids = await db.Users.AsNoTracking().Where(u => reste.Contains(u.Id)).Select(u => new { u.Id, u.Guid }).ToListAsync(ct);
        var cles = guids.Where(g => g.Guid != Guid.Empty).Select(g => (Guid?)g.Guid).ToList();
        var zone = l.Perimetre.ToList();
        var designes = await db.UserHrProfiles.AsNoTracking()
            .Where(p => p.User.IsActive && p.User.SubServiceId != null && zone.Contains(p.User.SubServiceId.Value)
                        && (cles.Contains(p.ChefDeProjetId) || cles.Contains(p.SuperviseurId) || cles.Contains(p.ReferentTechniqueId)))
            .Select(p => new { p.ChefDeProjetId, p.SuperviseurId, p.ReferentTechniqueId })
            .ToListAsync(ct);
        var nommes = designes.SelectMany(d => new[] { d.ChefDeProjetId, d.SuperviseurId, d.ReferentTechniqueId })
            .Where(g => g is not null).Select(g => g!.Value).ToHashSet();
        res.UnionWith(guids.Where(g => nommes.Contains(g.Guid)).Select(g => g.Id));
        return res;
    }

    private async Task PoleExisteAsync(int pole, CancellationToken ct)
    {
        if (DroitsManagerial.EstRetire(pole))
            throw new EncadrementException("Ce planning a été retiré : chaque RP ou superviseur crée maintenant son équipe.");
        if (DroitsManagerial.EstEquipe(pole))
        {
            if (!await db.EncadrementEquipes.AnyAsync(e => e.Numero == pole && e.Actif, ct))
                throw new EncadrementException("Équipe introuvable.");
            return;
        }
        if (DroitsManagerial.EstPlanning(pole)) return;
        if (!await db.Floors.AnyAsync(f => f.Id == pole && !f.IsArchived, ct))
            throw new EncadrementException("Pôle introuvable.");
    }

    private async Task<List<G.Horaire>> HorairesAsync(int pole, CancellationToken ct) =>
        (await db.EncadrementHoraires.AsNoTracking()
            .Where(h => h.FloorId == pole && h.Actif)
            .OrderBy(h => h.Ordre).ThenBy(h => h.Id)
            .ToListAsync(ct))
        .Select(h => new G.Horaire(h.Id, h.Debut, h.Fin, h.MinSemaine, h.MinSamedi, h.Ordre, h.Activite))
        .ToList();

    private async Task<IReadOnlyList<HoraireEncadrementDto>> HorairesDtoAsync(int pole, CancellationToken ct) =>
        (await db.EncadrementHoraires.AsNoTracking()
            .Where(h => h.FloorId == pole && h.Actif)
            .OrderBy(h => h.Ordre).ThenBy(h => h.Id)
            .ToListAsync(ct))
        .Select(VersDto)
        .ToList();

    private static HoraireEncadrementDto VersDto(EncadrementHoraire h) => new(
        h.Id, h.Libelle, h.Debut.ToString("HH:mm", CultureInfo.InvariantCulture), h.Fin.ToString("HH:mm", CultureInfo.InvariantCulture),
        h.MinSemaine, h.MinSamedi, h.Ordre, h.DebutPause?.ToString("HH:mm", CultureInfo.InvariantCulture), h.Activite);

    private async Task<List<MembreEncadrementDto>> MembresDtoAsync(int pole, CancellationToken ct)
    {
        var membres = await db.EncadrementMembres.AsNoTracking()
            .Where(m => m.FloorId == pole)
            .Select(m => new { m.UserId, m.GroupeSamedi, m.HoraireFixeId, m.ModeSamedi, m.AlterneAvecUserId, m.ActivitePlanning })
            .ToListAsync(ct);
        var ids = membres.Select(m => m.UserId).ToList();
        var gens = (await db.Users.AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.FirstName, u.LastName, Role = u.Role != null ? u.Role.Name : null })
                .ToListAsync(ct))
            .ToDictionary(u => u.Id);
        var activites = await ActivitesAsync(pole, ids, ct);
        return membres
            .Where(m => gens.ContainsKey(m.UserId))
            .Select(m =>
            {
                var u = gens[m.UserId];
                return new MembreEncadrementDto(m.UserId, UserDisplayName.Format(u.FirstName, u.LastName), u.Role, m.GroupeSamedi,
                    activites.GetValueOrDefault(m.UserId), m.HoraireFixeId, EncadrementSamedi.Normaliser(m.ModeSamedi), m.AlterneAvecUserId, m.ActivitePlanning);
            })
            .OrderBy(m => m.Nom, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// v101 — Activité de chaque personne dans le pôle : la ou les cellules qu'elle y occupe ou encadre
    /// (son service, ses sous-services et services gérés). À défaut, sa cellule dans un autre pôle, puis
    /// une activité tirée de son rôle (Formation, Qualité, Pilotage du pôle).
    /// </summary>
    private async Task<Dictionary<int, string>> ActivitesAsync(int pole, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var liste = ids.Distinct().ToList();
        if (liste.Count == 0) return [];
        if (DroitsManagerial.EstPlanning(pole)) return await ActivitesCommunesAsync(liste, ct);
        var propres = await db.Users.AsNoTracking()
            .Where(u => liste.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                Role = u.Role != null ? u.Role.Name : null,
                Cellule = u.SubService != null ? u.SubService.Service.Name : null,
                Pole = u.SubService != null ? (int?)u.SubService.Service.FloorId : null,
            })
            .ToListAsync(ct);
        var sousServices = await db.UserSubServices.AsNoTracking()
            .Where(l => liste.Contains(l.UserId))
            .Select(l => new { l.UserId, Cellule = l.SubService.Service.Name, l.SubService.Service.FloorId })
            .ToListAsync(ct);
        var services = await db.UserManagedServices.AsNoTracking()
            .Where(l => liste.Contains(l.UserId))
            .Select(l => new { l.UserId, Cellule = l.Service.Name, l.Service.FloorId })
            .ToListAsync(ct);

        var dansLePole = propres.Where(p => p.Pole == pole && p.Cellule is not null).Select(p => (p.Id, Cellule: p.Cellule!))
            .Concat(sousServices.Where(x => x.FloorId == pole).Select(x => (Id: x.UserId, x.Cellule)))
            .Concat(services.Where(x => x.FloorId == pole).Select(x => (Id: x.UserId, x.Cellule)))
            .Where(x => !string.IsNullOrWhiteSpace(x.Cellule))
            .GroupBy(x => x.Id)
            .ToDictionary(
                g => g.Key,
                g => string.Join(" + ", g.Select(x => x.Cellule.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)));

        var res = new Dictionary<int, string>();
        foreach (var p in propres)
        {
            res[p.Id] = dansLePole.TryGetValue(p.Id, out var a) ? a
                : !string.IsNullOrWhiteSpace(p.Cellule) ? p.Cellule.Trim()
                : EncadrementRegles.ActiviteParRole(p.Role);
        }
        return res;
    }

    /// <summary>
    /// v102 — Activité dans le planning commun : la cellule de la personne ; à défaut la cellule qu'elle
    /// encadre, ou, si elle en encadre plusieurs (RP), le ou les pôles concernés ; sinon une activité
    /// tirée de son rôle (Formation, Qualité…).
    /// </summary>
    private async Task<Dictionary<int, string>> ActivitesCommunesAsync(List<int> liste, CancellationToken ct)
    {
        var propres = await db.Users.AsNoTracking()
            .Where(u => liste.Contains(u.Id))
            .Select(u => new { u.Id, Role = u.Role != null ? u.Role.Name : null, Cellule = u.SubService != null ? u.SubService.Service.Name : null })
            .ToListAsync(ct);
        var parSousService = await db.UserSubServices.AsNoTracking()
            .Where(l => liste.Contains(l.UserId))
            .Select(l => new { l.UserId, Cellule = l.SubService.Service.Name, Pole = l.SubService.Service.Floor.Name })
            .ToListAsync(ct);
        var parService = await db.UserManagedServices.AsNoTracking()
            .Where(l => liste.Contains(l.UserId))
            .Select(l => new { l.UserId, Cellule = l.Service.Name, Pole = l.Service.Floor.Name })
            .ToListAsync(ct);
        var encadrees = parSousService.Concat(parService)
            .Where(x => !string.IsNullOrWhiteSpace(x.Cellule))
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.ToList());

        static List<string> Distincts(IEnumerable<string?> noms) => noms
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

        var res = new Dictionary<int, string>();
        foreach (var p in propres)
        {
            if (!string.IsNullOrWhiteSpace(p.Cellule)) { res[p.Id] = p.Cellule.Trim(); continue; }
            if (encadrees.TryGetValue(p.Id, out var e))
            {
                var cellules = Distincts(e.Select(x => x.Cellule));
                var poles = Distincts(e.Select(x => x.Pole));
                res[p.Id] = cellules.Count == 1 || poles.Count == 0 ? string.Join(" + ", cellules) : string.Join(" + ", poles);
                continue;
            }
            res[p.Id] = EncadrementRegles.ActiviteParRole(p.Role);
        }
        return res;
    }

    /// <summary>
    /// Ouvertures et fins de service des 8 semaines précédentes (horaires actuels du pôle) et, v101,
    /// horaire principal de la dernière semaine travaillée : point de départ de la rotation hebdomadaire.
    /// </summary>
    private async Task<List<G.Historique>> HistoriqueAsync(
        int pole, DateOnly lundi, IReadOnlyList<G.Horaire> horaires, IReadOnlyList<int> ids, CancellationToken ct)
    {
        if (horaires.Count == 0 || ids.Count == 0) return [];
        var (ouvertures, finsDeService) = G.ExtremesParActivite(horaires);
        var debut = lundi.AddDays(-56);
        var passees = await db.EncadrementAffectations.AsNoTracking()
            .Where(a => ids.Contains(a.UserId)
                && a.Statut == EncadrementStatuts.Travail
                && a.HoraireId != null
                && a.Jour >= debut && a.Jour < lundi
                && db.EncadrementPlannings.Any(p => p.Id == a.PlanningId && p.FloorId == pole))
            .Select(a => new { a.UserId, a.Jour, a.HoraireId, a.Statut })
            .ToListAsync(ct);
        var actifs = horaires.Select(h => h.Id).ToHashSet();
        return passees.GroupBy(a => a.UserId)
            .Select(g =>
            {
                var precedent = g.Where(a => actifs.Contains(a.HoraireId!.Value))
                    .GroupBy(a => EncadrementRegles.LundiDe(a.Jour))
                    .OrderByDescending(w => w.Key)
                    .Select(w => EncadrementRegles.HoraireDeLaSemaine(w.Select(a => (a.Jour, a.HoraireId, a.Statut))))
                    .FirstOrDefault(h => h is not null);
                return new G.Historique(
                    g.Key,
                    g.Count(a => ouvertures.Contains(a.HoraireId!.Value)),
                    g.Count(a => finsDeService.Contains(a.HoraireId!.Value)),
                    precedent);
            })
            .ToList();
    }

    /// <summary>
    /// v211 — Horaires tous rangés par activité : un membre sans activité choisie (ni horaire fixe) prend celle de sa
    /// cellule, pour la génération et l'affichage seulement (le choix fait dans « Membres » passe toujours avant).
    /// </summary>
    private static List<MembreEncadrementDto> AvecActivites(IReadOnlyList<MembreEncadrementDto> membres, IReadOnlyList<G.Horaire> horaires)
    {
        var noms = horaires.Select(h => h.Activite?.Trim() ?? string.Empty).DistinctBy(G.CleActivite).ToList();
        if (noms.Count == 0 || noms.Any(n => n.Length == 0)) return membres.ToList();
        var cles = noms.Select(G.CleActivite).ToHashSet();
        return membres.Select(m => cles.Contains(G.CleActivite(m.ActivitePlanning)) || horaires.Any(h => h.Id == m.HoraireFixeId)
            ? m
            : m with { ActivitePlanning = EncadrementRegles.ActiviteDeduite(m.Role, m.Activite, noms) }).ToList();
    }

    private static SemaineEncadrementDto Composer(
        int pole, DateOnly lundi, string? statut, IReadOnlyList<G.Horaire> horaires, IReadOnlyList<HoraireEncadrementDto> horairesDto,
        IReadOnlyList<MembreEncadrementDto> membres, IReadOnlyList<G.Case> cases,
        IReadOnlyDictionary<(int, DateOnly), (TimeOnly? Debut, TimeOnly? Fin)> heures,
        IReadOnlyDictionary<int, int?> precedents, bool visible)
    {
        var jours = G.Jours(lundi);
        var bilan = EncadrementRegles.Controler(lundi, horaires, cases);
        var (ouvertures, finsDeService) = G.ExtremesParActivite(horaires);
        // v204 : planning par activité : lignes rangées et colorées par activité du planning.
        var activites = horaires.Select(h => G.CleActivite(h.Activite)).Where(a => a.Length > 0).Distinct().ToList();
        string? ActivitePlanning(MembreEncadrementDto m) => activites.Count == 0 ? null
            : horaires.FirstOrDefault(h => h.Id == m.HoraireFixeId)?.Activite ?? m.ActivitePlanning;
        int Rang(MembreEncadrementDto m)
        {
            var i = activites.IndexOf(G.CleActivite(ActivitePlanning(m)));
            return i < 0 ? int.MaxValue : i;
        }
        if (activites.Count > 0)
            membres = AvecActivites(membres, horaires).OrderBy(m => Rang(m)).ToList();
        var parCle = cases.GroupBy(c => (c.UserId, c.Jour)).ToDictionary(g => g.Key, g => g.Last());
        string F(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        static string? H(TimeOnly? t) => t?.ToString("HH:mm", CultureInfo.InvariantCulture);

        var lignes = membres.Select(m => new LigneEncadrementDto(
                m.UserId, m.Nom, m.Role, m.GroupeSamedi,
                jours.Select(j =>
                    {
                        if (!parCle.TryGetValue((m.UserId, j), out var c)) return new CaseEncadrementDto(F(j), null, string.Empty, false);
                        var (debut, fin) = heures.TryGetValue((m.UserId, j), out var hh) && c.Statut == EncadrementStatuts.Travail ? hh : (null, null);
                        return new CaseEncadrementDto(F(j), c.HoraireId, c.Statut, c.Manuel, H(debut), H(fin));
                    })
                    .ToList(),
                bilan.Ouvertures.GetValueOrDefault(m.UserId),
                bilan.FinsDeService.GetValueOrDefault(m.UserId),
                ActivitePlanning(m) ?? m.Activite,
                EncadrementRegles.HoraireDeLaSemaine(cases.Where(c => c.UserId == m.UserId).Select(c => (c.Jour, c.HoraireId, c.Statut))),
                precedents.GetValueOrDefault(m.UserId),
                ModeSamedi: m.ModeSamedi))
            .ToList();

        return new SemaineEncadrementDto(
            pole,
            F(lundi),
            statut,
            jours.Select(F).ToList(),
            horairesDto,
            lignes,
            cases.Count == 0 ? [] : bilan.Alertes.Select(a => new AlerteEncadrementDto(F(a.Jour), a.HoraireId, a.Minimum, a.Effectif)).ToList(),
            jours.Where(j => JoursFeries.Nom(j) is not null).Select(j => new FerieEncadrementDto(F(j), JoursFeries.Nom(j)!)).ToList(),
            ouvertures.Count == 1 ? ouvertures.First() : null,
            finsDeService.Count == 1 ? finsDeService.First() : null,
            visible,
            OuvertureIds: ouvertures.ToList(),
            FinDeServiceIds: finsDeService.ToList());
    }
}
