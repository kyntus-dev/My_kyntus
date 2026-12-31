using Conge.Application.Abstractions;
using Conge.Application.Commands.ChangerStatutConge;
using Conge.Application.Commands.ModifierConge;
using Conge.Application.Contracts;
using Conge.Application.Services;
using Conge.Domain.Entities;
using Conge.Domain.Enums;
using Conge.Domain.Exceptions;
using Conge.Domain.Interfaces;
using Kyntus.Messaging.Contracts;
using Xunit;

namespace Conge.UnitTests;

/// <summary>v64.2 — modification des dates d'une demande de congé (en attente ou validée). Données fictives.</summary>
public class ModifierCongeTests
{
    /// <summary>Année des congés de test : toujours dans le futur ; novembre est hors des mois interdits par défaut.</summary>
    private static readonly int An = DateTime.Today.Year + 1;

    private static EmployeSnapshot Employe() => EmployeSnapshot.Creer(
        Guid.NewGuid(), "Agent", "Test", "agent.test@example.com",
        Guid.NewGuid(), Guid.NewGuid(), "Service test",
        DateTime.UtcNow.AddYears(-3));

    /// <summary>Lundi → vendredi d'une semaine de novembre sans jour férié, validé (5 jours débités).</summary>
    private static (DemandeConge Demande, SoldeConge Solde) CongeValide(EmployeSnapshot emp, double soldeAnnuel = 18)
    {
        var solde = SoldeConge.Initialiser(emp.EmployeId, soldeAnnuel, An);
        var debut = LundiDeNovembre();
        var demande = DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, debut, debut.AddDays(4), solde, emp);
        demande.ValiderParSuperviseur(emp.ManagerId, "ok", etapeRh: false);
        solde.DeduireSolde(demande.NombreJours);
        return (demande, solde);
    }

    /// <summary>
    /// Premier lundi à partir du 15 novembre. v99 : les jours fériés ne sont plus décomptés ; le début de
    /// novembre contient la Toussaint (1er) et l'Armistice (11), qui fausseraient les durées attendues.
    /// Du 15 novembre au 24 décembre, il n'y a aucun jour férié, quelle que soit l'année.
    /// </summary>
    private static DateTime LundiDeNovembre()
    {
        var d = new DateTime(An, 11, 15);
        while (d.DayOfWeek != DayOfWeek.Monday) d = d.AddDays(1);
        return d;
    }

    // ── Domaine ──────────────────────────────────────────────────────────────

    [Fact]
    public void Conge_valide_modifiable_duree_recalculee_et_trace_dans_l_historique()
    {
        var emp = Employe();
        var (demande, _) = CongeValide(emp);
        var debut = demande.DateDebut;

        var ancien = demande.Modifier(debut, debut.AddDays(11), Guid.NewGuid(), "RH Test", "RH", "Prolongation");

        Assert.Equal(StatutDemande.Validee, demande.Statut);
        Assert.Equal(5, ancien.AncienNombreJours);
        Assert.Equal(10, demande.NombreJours);
        Assert.Equal(debut.AddDays(11), demande.DateFin);
        var trace = Assert.Single(demande.Decisions, d => d.Action == DemandeCongeDecisionActions.Modification);
        Assert.Equal(StatutDemande.Validee, trace.StatutAvant);
        Assert.Equal(StatutDemande.Validee, trace.StatutApres);
        Assert.Contains("Prolongation", trace.Commentaire);
        Assert.Contains("(10 j)", trace.Commentaire);
    }

    [Theory]
    [InlineData(StatutDemande.Refusee)]
    [InlineData(StatutDemande.Annulee)]
    public void Demande_refusee_ou_annulee_non_modifiable(StatutDemande statut)
    {
        var emp = Employe();
        var solde = SoldeConge.Initialiser(emp.EmployeId, 18, An);
        var debut = LundiDeNovembre();
        var demande = DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, debut, debut.AddDays(4), solde, emp);
        if (statut == StatutDemande.Refusee) demande.Refuser(emp.ManagerId, "non");
        else demande.Annuler(emp.EmployeId);

        Assert.Throws<InvalidOperationException>(() =>
            demande.Modifier(debut.AddDays(7), debut.AddDays(9), Guid.NewGuid()));
    }

    [Fact]
    public void Conge_exceptionnel_la_fin_suit_la_duree_fixe()
    {
        var emp = Employe();
        var debut = LundiDeNovembre();
        var demande = DemandeConge.CreerCongeExceptionnel(emp.EmployeId, emp.ManagerId, TypeCongeExceptionnel.Mariage, debut);

        demande.Modifier(debut.AddDays(7), dateFin: null, Guid.NewGuid());

        Assert.Equal(debut.AddDays(10), demande.DateFin);
        Assert.Equal(4, demande.NombreJours);
    }

    [Fact]
    public void Debut_deplace_dans_le_passe_refuse_mais_conge_commence_peut_etre_raccourci()
    {
        var emp = Employe();
        var (demande, _) = CongeValide(emp);
        var debut = demande.DateDebut;
        var pendantLeConge = debut.AddDays(2);

        Assert.Throws<ArgumentException>(() =>
            demande.Modifier(debut.AddDays(1), debut.AddDays(4), Guid.NewGuid(), aujourdhui: pendantLeConge));

        demande.Modifier(debut, debut.AddDays(2), Guid.NewGuid(), aujourdhui: pendantLeConge);
        Assert.Equal(3, demande.NombreJours);
    }

    [Fact]
    public void V199_debut_dans_le_passe_accepte_avec_le_droit()
    {
        var emp = Employe();
        var (demande, _) = CongeValide(emp);
        var debut = demande.DateDebut;

        demande.Modifier(debut.AddDays(1), debut.AddDays(4), Guid.NewGuid(), aujourdhui: debut.AddDays(2), debutPasseAutorise: true);

        Assert.Equal(debut.AddDays(1), demande.DateDebut);
        Assert.Equal(4, demande.NombreJours);
    }

    [Fact]
    public void V199_conge_annuel_d_un_seul_jour_accepte_mais_pas_un_dimanche()
    {
        var emp = Employe();
        var solde = SoldeConge.Initialiser(emp.EmployeId, 18, An);
        var lundi = LundiDeNovembre();

        var d = DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, lundi, lundi, solde, emp);
        Assert.Equal(1, d.NombreJours);
        Assert.Equal(lundi, d.DateFin);

        Assert.Throws<ArgumentException>(() =>
            DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, lundi.AddDays(6), lundi.AddDays(6), solde, emp));
    }

    [Fact]
    public void Dates_identiques_ou_periode_sans_jour_ouvrable_refusees()
    {
        var emp = Employe();
        var (demande, _) = CongeValide(emp);
        var debut = demande.DateDebut;

        Assert.Throws<InvalidOperationException>(() => demande.Modifier(debut, debut.AddDays(4), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => demande.Modifier(debut.AddDays(5), debut.AddDays(6), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => demande.Modifier(debut.AddDays(3), debut.AddDays(1), Guid.NewGuid()));
        Assert.Empty(demande.Decisions.Where(d => d.Action == DemandeCongeDecisionActions.Modification));
    }

    // ── Commande (solde, planning, contrôles) ───────────────────────────────

    [Fact]
    public async Task Conge_valide_prolonge_ecart_debite_planning_et_journal_prevenus()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp);
        var ctx = new Contexte(emp, demande, solde);
        var debut = demande.DateDebut;

        var r = await ctx.Handler().Handle(
            new ModifierCongeCommand(demande.Id, debut, debut.AddDays(11), "Prolongation", Guid.NewGuid(), "RH"),
            CancellationToken.None);

        Assert.Equal(10, r.NombreJours);
        Assert.Equal(5, r.AncienNombreJours);
        Assert.Equal(18 - 10, solde.SoldeRestant);
        Assert.Equal(1, ctx.UnitOfWork.Saves);
        var modif = Assert.Single(ctx.Publisher.Modifies);
        Assert.Equal((debut, debut.AddDays(4)), (modif.AncienDebut, modif.AncienneFin));
        var journal = Assert.Single(ctx.Publisher.Journal);
        Assert.Equal("Modification de la demande de congé", journal.Operation);
        Assert.Equal("5", journal.AnciennesValeurs!["Nombre de jours"]);
        Assert.Equal("10", journal.NouvellesValeurs!["Nombre de jours"]);
    }

    [Fact]
    public async Task Conge_valide_raccourci_jours_restitues()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp);
        var ctx = new Contexte(emp, demande, solde);
        var debut = demande.DateDebut;

        await ctx.Handler().Handle(
            new ModifierCongeCommand(demande.Id, debut, debut.AddDays(1), null, Guid.NewGuid(), "Admin"),
            CancellationToken.None);

        Assert.Equal(18 - 2, solde.SoldeRestant);
    }

    [Fact]
    public async Task Solde_insuffisant_rien_n_est_enregistre_ni_publie()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp, soldeAnnuel: 6);
        var ctx = new Contexte(emp, demande, solde);
        var debut = demande.DateDebut;

        await Assert.ThrowsAsync<SoldeInsuffisantException>(() => ctx.Handler().Handle(
            new ModifierCongeCommand(demande.Id, debut, debut.AddDays(11), null, Guid.NewGuid(), "RH"),
            CancellationToken.None));

        Assert.Equal(0, ctx.UnitOfWork.Saves);
        Assert.Empty(ctx.Publisher.Modifies);
        Assert.Empty(ctx.Publisher.Journal);
    }

    [Fact]
    public void Chevauchement_avec_une_autre_demande_detecte_la_demande_modifiee_exclue()
    {
        var emp = Employe();
        var (demande, _) = CongeValide(emp);
        var solde = SoldeConge.Initialiser(emp.EmployeId, 18, An);
        var autre = DemandeConge.CreerCongeAnnuel(
            emp.EmployeId, emp.ManagerId, demande.DateDebut.AddDays(14), demande.DateDebut.AddDays(18), solde, emp);

        Assert.False(ModifierCongeHandler.ChevaucheAutreDemande([demande, autre], demande));
        demande.Modifier(demande.DateDebut, demande.DateDebut.AddDays(15), Guid.NewGuid());
        Assert.True(ModifierCongeHandler.ChevaucheAutreDemande([demande, autre], demande));

        autre.Annuler(emp.EmployeId);
        Assert.False(ModifierCongeHandler.ChevaucheAutreDemande([demande, autre], demande));
    }

    [Fact]
    public async Task Demande_en_attente_modifiee_sans_toucher_au_solde_ni_au_planning()
    {
        var emp = Employe();
        var solde = SoldeConge.Initialiser(emp.EmployeId, 18, DateTime.Today.Year);
        var debut = LundiDeNovembre();
        var demande = DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, debut, debut.AddDays(4), solde, emp);
        var ctx = new Contexte(emp, demande, solde);

        await ctx.Handler().Handle(
            new ModifierCongeCommand(demande.Id, debut.AddDays(7), debut.AddDays(9), null, Guid.NewGuid(), "RH"),
            CancellationToken.None);

        Assert.Equal(StatutDemande.EnAttente, demande.Statut);
        Assert.Equal(3, demande.NombreJours);
        Assert.Equal(18, solde.SoldeRestant);
        Assert.Empty(ctx.Publisher.Modifies);
        Assert.Single(ctx.Publisher.Journal);
    }

    [Theory]
    [InlineData("Super Admin", "Admin")]
    [InlineData("SuperAdmin", "Admin")]
    [InlineData("RH", "RH")]
    public void Role_super_admin_presente_comme_admin(string role, string attendu)
        => Assert.Equal(attendu, ModifierCongeHandler.NormaliserRole(role));

    // ── v111 — changement de statut d'un congé validé ───────────────────────

    private static ChangerStatutCongeCommand Statut(DemandeConge d, StatutDemande cible, string? commentaire = null) =>
        new(d.Id, cible, commentaire, Guid.NewGuid(), "RH");

    [Fact]
    public async Task Suspendre_rend_les_jours_retire_du_planning_puis_reactiver_les_redecompte()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp);
        var ctx = new Contexte(emp, demande, solde);
        Assert.Equal(13, solde.SoldeRestant);

        var r = await ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Suspendue, "Agent rappelé"), CancellationToken.None);

        Assert.Equal(StatutDemande.Suspendue, demande.Statut);
        Assert.Equal(5, r.JoursRendus);
        Assert.Equal(18, solde.SoldeRestant);
        Assert.StartsWith(ChangerStatutCongeHandler.MotifSuspension + " — congé du ", Assert.Single(ctx.Publisher.Refuses));
        Assert.Contains("Agent rappelé", ctx.Publisher.Refuses[0]);
        Assert.Equal("Suspendue", Assert.Single(ctx.Publisher.Journal).NouvellesValeurs!["Statut"]);

        r = await ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Validee), CancellationToken.None);

        Assert.Equal(StatutDemande.Validee, demande.Statut);
        Assert.Equal(5, r.JoursDecomptes);
        Assert.Equal(13, solde.SoldeRestant);
        Assert.Equal(demande.Id, Assert.Single(ctx.Publisher.Valides));
        Assert.Contains(demande.Decisions, x => x.Action == DemandeCongeDecisionActions.Suspension);
        Assert.Contains(demande.Decisions, x => x.Action == DemandeCongeDecisionActions.Reactivation);
    }

    [Fact]
    public async Task A_confirmer_plus_tard_retour_en_attente_jours_rendus_responsable_prevenu()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp);
        var ctx = new Contexte(emp, demande, solde);

        await ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.EnAttente), CancellationToken.None);

        Assert.Equal(StatutDemande.EnAttente, demande.Statut);            // validée par le superviseur à l'origine
        Assert.Null(demande.SuperviseurDecideurId);
        Assert.Equal(18, solde.SoldeRestant);
        Assert.StartsWith(ChangerStatutCongeHandler.MotifAConfirmer, Assert.Single(ctx.Publisher.Refuses));
        Assert.Equal(demande.Id, Assert.Single(ctx.Publisher.Demandes));

        // Elle peut de nouveau être validée normalement.
        demande.ValiderParSuperviseur(emp.ManagerId, "ok", etapeRh: false);
        Assert.Equal(StatutDemande.Validee, demande.Statut);
    }

    [Fact]
    public async Task Annuler_un_conge_valide_ou_suspendu_jours_rendus_une_seule_fois()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp);
        var ctx = new Contexte(emp, demande, solde);

        await ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Suspendue), CancellationToken.None);
        var r = await ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Annulee), CancellationToken.None);

        Assert.Equal(StatutDemande.Annulee, demande.Statut);
        Assert.Equal(0, r.JoursRendus);                                    // déjà rendus à la suspension
        Assert.Equal(18, solde.SoldeRestant);
        Assert.StartsWith(ChangerStatutCongeHandler.MotifAnnulation, ctx.Publisher.Refuses[^1]);

        var (autre, solde2) = CongeValide(Employe());
        var ctx2 = new Contexte(Employe(), autre, solde2);
        await ctx2.HandlerStatut().Handle(Statut(autre, StatutDemande.Annulee), CancellationToken.None);
        Assert.Equal(18, solde2.SoldeRestant);
    }

    [Fact]
    public async Task Transitions_interdites_et_reactivation_sur_solde_insuffisant()
    {
        var emp = Employe();
        var (demande, solde) = CongeValide(emp);
        var ctx = new Contexte(emp, demande, solde);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Validee), CancellationToken.None));   // déjà validée

        await ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Suspendue), CancellationToken.None);
        solde.DeduireSolde(16);                                              // le solde a servi entre-temps
        var saves = ctx.UnitOfWork.Saves;
        await Assert.ThrowsAsync<SoldeInsuffisantException>(() =>
            ctx.HandlerStatut().Handle(Statut(demande, StatutDemande.Validee), CancellationToken.None));
        Assert.Equal(saves, ctx.UnitOfWork.Saves);

        var refusee = DemandeConge.CreerCongeAnnuel(emp.EmployeId, emp.ManagerId, demande.DateDebut.AddDays(14), demande.DateDebut.AddDays(15), solde, emp);
        refusee.Refuser(emp.ManagerId, "non");
        Assert.Throws<InvalidOperationException>(() => refusee.Suspendre(Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => refusee.AnnulerParResponsable(Guid.NewGuid()));
    }

    // ── Doublures ────────────────────────────────────────────────────────────

    private sealed class Contexte
    {
        public FakeDemandeRepo Demandes { get; } = new();
        public FakeSoldeRepo Soldes { get; } = new();
        public FakeEmployeRepo Employes { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; } = new();
        public FakePublisher Publisher { get; } = new();

        public Contexte(EmployeSnapshot emp, DemandeConge demande, SoldeConge solde)
        {
            Employes.Employees.Add(emp);
            Demandes.Items.Add(demande);
            Soldes.Items.Add(solde);
        }

        public ChangerStatutCongeHandler HandlerStatut()
        {
            var regles = new CongeReglesService(new FakePeriodeRepo(), new FakeQuotaRepo(), Demandes, Employes);
            var finalizer = new CongeValidationFinalizer(
                Demandes, Soldes, Employes, UnitOfWork, Publisher, new FakeWorkflow());
            return new ChangerStatutCongeHandler(Demandes, Soldes, Employes, UnitOfWork, Publisher, regles, finalizer);
        }

        public ModifierCongeHandler Handler()
        {
            var regles = new CongeReglesService(new FakePeriodeRepo(), new FakeQuotaRepo(), Demandes, Employes);
            var finalizer = new CongeValidationFinalizer(
                Demandes, Soldes, Employes, UnitOfWork, Publisher, new FakeWorkflow());
            return new ModifierCongeHandler(Demandes, Soldes, Employes, UnitOfWork, Publisher, regles, finalizer);
        }
    }

    private sealed class FakeWorkflow : ILeaveWorkflowPolicy
    {
        public Task<bool> IsRhValidationRequiredAsync(CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class FakePublisher : ICongeEventPublisher
    {
        public List<(Guid DemandeId, DateTime AncienDebut, DateTime AncienneFin)> Modifies { get; } = new();
        public List<JournalActionMessage> Journal { get; } = new();

        public List<Guid> Valides { get; } = new();
        public List<string> Refuses { get; } = new();
        public List<Guid> Demandes { get; } = new();

        public Task PublishCongeValideAsync(
            Guid employeId, Guid demandeId, DateTime dateDebut, DateTime dateFin,
            double nombreJours, string typeConge, string? typeExceptionnel = null,
            Guid? validateurId = null, string? validateurNom = null, CancellationToken ct = default)
        {
            Valides.Add(demandeId);
            return Task.CompletedTask;
        }

        public Task PublishCongeModifieAsync(
            Guid employeId, Guid demandeId, DateTime dateDebut, DateTime dateFin,
            double nombreJours, string typeConge, string? typeExceptionnel,
            DateTime ancienneDateDebut, DateTime ancienneDateFin,
            Guid? acteurId = null, string? acteurNom = null, CancellationToken ct = default)
        {
            Modifies.Add((demandeId, ancienneDateDebut, ancienneDateFin));
            return Task.CompletedTask;
        }

        public Task PublishJournalAsync(JournalActionMessage message, CancellationToken ct = default)
        {
            Journal.Add(message);
            return Task.CompletedTask;
        }

        public Task PublishCongeRefuseAsync(
            Guid employeId, Guid demandeId, string motif,
            Guid? validateurId = null, string? validateurNom = null, CancellationToken ct = default)
        {
            Refuses.Add(motif);
            return Task.CompletedTask;
        }

        public Task PublishCongeDemandeAsync(
            Guid employeId, Guid demandeId, Guid managerId,
            DateTime dateDebut, DateTime dateFin, CancellationToken ct = default)
        {
            Demandes.Add(demandeId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Saves { get; private set; }

        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            Saves++;
            return Task.FromResult(1);
        }
    }

    private sealed class FakePeriodeRepo : IPeriodeInterditeRepository
    {
        private readonly PeriodeInterditeConge _row = PeriodeInterditeConge.CreerParDefaut();
        public Task<PeriodeInterditeConge> GetOrCreateAsync(CancellationToken ct = default) => Task.FromResult(_row);
        public Task<PeriodeInterditeConge?> GetByScopeAsync(string scopeKind, string? scopeId, CancellationToken ct = default)
            => Task.FromResult<PeriodeInterditeConge?>(
                PeriodeInterditeScopeKinds.Normalize(scopeKind) == PeriodeInterditeScopeKinds.General ? _row : null);
        public Task<IReadOnlyList<PeriodeInterditeConge>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PeriodeInterditeConge>>([_row]);
        public Task AddAsync(PeriodeInterditeConge config, CancellationToken ct = default) => Task.CompletedTask;
        public void Update(PeriodeInterditeConge config) { }
        public void Remove(PeriodeInterditeConge config) { }
    }

    private sealed class FakeQuotaRepo : IQuotaCongeServiceRepository
    {
        public Task<QuotaCongeService?> GetByServiceIdAsync(string serviceId, CancellationToken ct = default)
            => Task.FromResult<QuotaCongeService?>(null);
        public Task<IReadOnlyList<QuotaCongeService>> GetByServiceIdsAsync(IEnumerable<string> serviceIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<QuotaCongeService>>([]);
        public Task AddAsync(QuotaCongeService quota, CancellationToken ct = default) => Task.CompletedTask;
        public void Update(QuotaCongeService quota) { }
    }

    private sealed class FakeSoldeRepo : ISoldeCongeRepository
    {
        public List<SoldeConge> Items { get; } = new();

        public Task<SoldeConge?> GetByEmployeAndAnneeAsync(Guid employeId, int annee, CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(s => s.EmployeId == employeId && s.Annee == annee));

        public Task<IEnumerable<SoldeConge>> GetAllByEmployeAsync(Guid employeId, CancellationToken ct = default)
            => Task.FromResult(Items.Where(s => s.EmployeId == employeId).AsEnumerable());

        public Task AddAsync(SoldeConge solde, CancellationToken ct = default)
        {
            Items.Add(solde);
            return Task.CompletedTask;
        }

        public void Update(SoldeConge solde) { }
    }

    private sealed class FakeEmployeRepo : IEmployeSnapshotRepository
    {
        public List<EmployeSnapshot> Employees { get; } = new();

        public Task<EmployeSnapshot?> GetByEmployeIdAsync(Guid employeId, CancellationToken ct = default)
            => Task.FromResult(Employees.FirstOrDefault(e => e.EmployeId == employeId));
        public Task<EmployeSnapshot?> GetByEmployeIdOrEmailAsync(Guid employeId, string? email, CancellationToken ct = default)
            => GetByEmployeIdAsync(employeId, ct);
        public Task<IEnumerable<EmployeSnapshot>> GetByManagerIdAsync(Guid managerId, CancellationToken ct = default)
            => Task.FromResult(Employees.Where(e => e.ManagerId == managerId).AsEnumerable());
        public Task<IReadOnlyList<EmployeSnapshot>> GetByPerimeterAsync(
            Guid managerId, IReadOnlyList<string>? orgNodeIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<EmployeSnapshot>>(Employees.ToList());
        public Task<IReadOnlyList<EmployeSnapshot>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<EmployeSnapshot>>(Employees.ToList());
        public Task<IReadOnlyList<EmployeSnapshot>> GetByServiceIdAsync(Guid serviceId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<EmployeSnapshot>>(Employees.Where(e => e.ServiceId == serviceId).ToList());
        public Task<IReadOnlyList<EmployeSnapshot>> GetByOrgNodeIdAsync(string orgNodeId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<EmployeSnapshot>>(Employees.ToList());
        public Task AddAsync(EmployeSnapshot employe, CancellationToken ct = default)
        {
            Employees.Add(employe);
            return Task.CompletedTask;
        }
        public void Update(EmployeSnapshot employe) { }
        public void Remove(EmployeSnapshot employe) => Employees.Remove(employe);
        public Task<EmployeSnapshot?> GetAdminOuRhAsync(CancellationToken ct = default)
            => Task.FromResult<EmployeSnapshot?>(null);
        public Task<bool> ExistsAsync(Guid employeId, CancellationToken ct = default)
            => Task.FromResult(Employees.Any(e => e.EmployeId == employeId));
    }

    private sealed class FakeDemandeRepo : IDemandeCongeRepository
    {
        public List<DemandeConge> Items { get; } = new();

        public Task<DemandeConge?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(d => d.Id == id));
        public Task<IEnumerable<DemandeConge>> GetByEmployeIdAsync(Guid employeId, CancellationToken ct = default)
            => Task.FromResult(Items.Where(d => d.EmployeId == employeId).AsEnumerable());
        public Task<IEnumerable<DemandeConge>> GetByManagerIdAsync(
            Guid managerId, IEnumerable<string>? validationNodeIds = null, CancellationToken ct = default)
            => Task.FromResult(Items.Where(d => d.ManagerId == managerId).AsEnumerable());
        public Task<IEnumerable<DemandeConge>> GetByStatutAsync(StatutDemande statut, CancellationToken ct = default)
            => Task.FromResult(Items.Where(d => d.Statut == statut).AsEnumerable());
        public Task<IEnumerable<DemandeConge>> GetHistoriqueAsync(Guid employeId, int annee, CancellationToken ct = default)
            => Task.FromResult(Items.AsEnumerable());
        public Task<IEnumerable<DemandeConge>> GetByAnneeAsync(int annee, CancellationToken ct = default)
            => Task.FromResult(Items.AsEnumerable());
        public Task AddAsync(DemandeConge demande, CancellationToken ct = default)
        {
            Items.Add(demande);
            return Task.CompletedTask;
        }
        public void Update(DemandeConge demande) { }
        public Task<bool> ExistsCongeEnChevauchementAsync(
            Guid employeId, DateTime debut, DateTime fin, CancellationToken ct = default)
            => Task.FromResult(false);
        public Task<IReadOnlyList<DemandeConge>> GetOccupyingQuotaAsync(
            IEnumerable<Guid> employeIds, DateTime debut, DateTime fin,
            Guid? excludeDemandeId = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DemandeConge>>(Items
                .Where(d => employeIds.Contains(d.EmployeId)
                    && CongeQuotaStatuts.Occupants.Contains(d.Statut)
                    && d.DateDebut <= fin && d.DateFin >= debut
                    && (!excludeDemandeId.HasValue || d.Id != excludeDemandeId.Value))
                .ToList());
    }
}
