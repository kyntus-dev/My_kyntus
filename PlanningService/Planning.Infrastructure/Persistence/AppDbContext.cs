using Kyntus.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Planning.Infrastructure.Persistence;
using Planning.Domain.Entities;

namespace Planning.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    // ── DbSets existants ──
    public DbSet<User> Users { get; set; } = null!;
    public DbSet<Role> Roles { get; set; } = null!;
    public DbSet<Floor> Floors { get; set; } = null!;
    public DbSet<Service> Services { get; set; } = null!;
    public DbSet<Shift> Shifts { get; set; } = null!;
    public DbSet<ShiftAssignment> ShiftAssignments { get; set; } = null!;
    public DbSet<SubService> SubServices { get; set; } = null!;
    public DbSet<WeeklyPlanning> WeeklyPlannings { get; set; } = null!;
    public DbSet<WeeklyShiftConfig> WeeklyShiftConfigs { get; set; } = null!;
    public DbSet<Declaration> Declarations { get; set; } = null!;
    public DbSet<UserSubService> UserSubServices { get; set; } = null!;
    public DbSet<SaturdayGroup> SaturdayGroups { get; set; } = null!;
    public DbSet<Contract> Contracts { get; set; } = null!;
    public DbSet<ContractNotification> ContractNotifications { get; set; } = null!;
    public DbSet<PlanningNotification> PlanningNotifications { get; set; } = null!;
    public DbSet<Conge> Conges { get; set; } = null!;
    public DbSet<PlanningComment> PlanningComments { get; set; } = null!;
    public DbSet<SaturdayHistory> SaturdayHistories => Set<SaturdayHistory>();
    public DbSet<SubServiceShiftConfig> SubServiceShiftConfigs { get; set; } = null!;
    public DbSet<ShiftModeProfile> ShiftModeProfiles { get; set; } = null!;
    public DbSet<WeeklyCellShiftModePlan> WeeklyCellShiftModePlans { get; set; } = null!;
    public DbSet<WeeklyEmployeeShiftMode> WeeklyEmployeeShiftModes { get; set; } = null!;
    public DbSet<PlanningConsultation> PlanningConsultations { get; set; } = null!;
    public DbSet<PlanningAutoGenerateSettings> PlanningAutoGenerateSettings { get; set; } = null!;
    public DbSet<PlanningChangeRequest> PlanningChangeRequests { get; set; } = null!;
    public DbSet<PlanningExceptionalRequest> PlanningExceptionalRequests { get; set; } = null!;
    public DbSet<AgentHoraireFixe> AgentsHorairesFixes { get; set; } = null!;
    public DbSet<PlanningReinforcementRequest> PlanningReinforcementRequests { get; set; } = null!;
    public DbSet<PlanningReinforcementVolunteer> PlanningReinforcementVolunteers { get; set; } = null!;
    public DbSet<Reclamation> Reclamations { get; set; } = null!;
    public DbSet<ReclamationHistorique> ReclamationHistoriques { get; set; } = null!;
    public DbSet<Proposition> Propositions { get; set; } = null!;
    public DbSet<PropositionHistorique> PropositionHistoriques { get; set; } = null!;
    // ✅ NOUVEAU — Newsletter
    public DbSet<Newsletter> Newsletters { get; set; } = null!;
    public DbSet<NewsletterCampaign> NewsletterCampaigns { get; set; } = null!;
  
    public DbSet<CampaignAnalytics> CampaignAnalytics { get; set; } = null!;
    public DbSet<MediaAsset> MediaAssets { get; set; } = null!;
    public DbSet<TicketComment> TicketComments { get; set; } = null!;
    public DbSet<AppGuide> AppGuides { get; set; } = null!;
    public DbSet<AppGuideView> AppGuideViews { get; set; } = null!;
    public DbSet<EmailOutboxMessage> EmailOutboxMessages { get; set; } = null!;
    public DbSet<NotificationEmailPreference> NotificationEmailPreferences { get; set; } = null!;
    public DbSet<NotificationEmailCursor> NotificationEmailCursors { get; set; } = null!;
    public DbSet<PointageBrut> PointagesBruts { get; set; } = null!;
    public DbSet<PointageCorrespondance> PointageCorrespondances { get; set; } = null!;
    public DbSet<PointageSyncState> PointageSyncStates { get; set; } = null!;
    public DbSet<RegimeHoraire> RegimesHoraires { get; set; } = null!;
    public DbSet<RegimeHoraireJour> RegimeHoraireJours { get; set; } = null!;
    public DbSet<RegimeHoraireAffectation> RegimeHoraireAffectations { get; set; } = null!;
    public DbSet<HeureSortieAcces> HeureSortieAcces { get; set; } = null!;
    public DbSet<HeureSortieChoixJour> HeureSortieChoixJours { get; set; } = null!;
    public DbSet<ReaffectationAgent> ReaffectationsAgents { get; set; } = null!;
    /// <summary>v63 : historique des synchronisations de fiches depuis le fichier RH de référence.</summary>
    public DbSet<FicheReferenceModification> FichesReferenceModifications { get; set; } = null!;
    public DbSet<PlanningItHoraire> PlanningItHoraires { get; set; } = null!;
    public DbSet<PlanningItCommentaire> PlanningItCommentaires { get; set; } = null!;
    // v100 — Planning de l'encadrement (un par pôle).
    public DbSet<EncadrementHoraire> EncadrementHoraires { get; set; } = null!;
    public DbSet<EncadrementMembre> EncadrementMembres { get; set; } = null!;
    public DbSet<EncadrementPlanning> EncadrementPlannings { get; set; } = null!;
    public DbSet<EncadrementAffectation> EncadrementAffectations { get; set; } = null!;
    public DbSet<EncadrementGestionnaire> EncadrementGestionnaires { get; set; } = null!;
    public DbSet<EncadrementEquipe> EncadrementEquipes { get; set; } = null!;
    /// <summary>Tableau des présences : saisies des responsables (motif, retard autorisé, commentaire).</summary>
    public DbSet<PresenceJour> PresenceJours { get; set; } = null!;
    public DbSet<Avertissement> Avertissements { get; set; } = null!;
    public DbSet<PresenceTypePersonnalise> PresenceTypesPersonnalises { get; set; } = null!;
    public DbSet<ElementVariablePaie> ElementsVariablesPaie { get; set; } = null!;
    /// <summary>v58 : validation du tableau de paie par les RH (verrouillage de la période).</summary>
    public DbSet<PaiePeriodeValidation> PaiePeriodeValidations { get; set; } = null!;
    /// <summary>v64 : journal d'actions (Audit et conformité).</summary>
    public DbSet<JournalAction> JournalActions { get; set; } = null!;
    /// <summary>v87 — historique personnel des indicateurs de l'accueil.</summary>
    public DbSet<IndicateurAccueilJour> IndicateursAccueil { get; set; } = null!;
    public DbSet<DossierDocument> DossierDocuments { get; set; } = null!;
    /// <summary>v48 : bibliothèque « Process Bytel » (procédures partagées aux agents).</summary>
    public DbSet<ProcessDocument> ProcessDocuments { get; set; } = null!;

    // 🆕 Ajouter le DbSet
    public DbSet<UserManagedService> UserManagedServices { get; set; } = null!;
    public DbSet<OutboxMessage> OutboxMessages { get; set; } = null!;

    public DbSet<EmployeeImportFieldConfig> EmployeeImportFieldConfigs { get; set; } = null!;
    public DbSet<UserCustomFieldValue> UserCustomFieldValues { get; set; } = null!;
    public DbSet<EmployeeImportJob> EmployeeImportJobs { get; set; } = null!;
    public DbSet<EmployeeImportJobLine> EmployeeImportJobLines { get; set; } = null!;
    public DbSet<EmployeeImportSession> EmployeeImportSessions { get; set; } = null!;
    public DbSet<UserHrProfile> UserHrProfiles { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ── User ──
        modelBuilder.Entity<User>()
            .HasIndex(u => u.Email)
            .IsUnique();
        modelBuilder.Entity<User>()
            .Property(u => u.HtelCode)
            .HasMaxLength(128);
        modelBuilder.Entity<User>()
            .Property(u => u.HtelTechnicienName)
            .HasMaxLength(256);
        modelBuilder.Entity<User>()
            .HasIndex(u => u.IdTechnicien)
            .IsUnique()
            .HasFilter("\"IdTechnicien\" IS NOT NULL");

        // ── Role ──
        modelBuilder.Entity<Role>()
            .HasIndex(r => r.Name)
            .IsUnique();

        modelBuilder.Entity<Floor>()
            .HasIndex(f => f.PrimePoleId)
            .IsUnique()
            .HasFilter("\"PrimePoleId\" IS NOT NULL");

        modelBuilder.Entity<Service>()
            .HasIndex(s => s.PrimeCelluleId)
            .IsUnique()
            .HasFilter("\"PrimeCelluleId\" IS NOT NULL");

        modelBuilder.Entity<SubService>()
            .HasIndex(s => s.PrimeServiceId)
            .IsUnique()
            .HasFilter("\"PrimeServiceId\" IS NOT NULL");

        // ── Service ──
        modelBuilder.Entity<Service>()
            .HasIndex(s => s.Code)
            .IsUnique();

        // ── SubService ──
        modelBuilder.Entity<SubService>()
            .HasIndex(s => s.Code)
            .IsUnique();

        // ── UserSubService ──
        modelBuilder.Entity<UserSubService>()
            .HasKey(us => new { us.UserId, us.SubServiceId });

        modelBuilder.Entity<UserSubService>()
            .HasOne(us => us.User)
            .WithMany(u => u.ManagedSubServices)
            .HasForeignKey(us => us.UserId);

        modelBuilder.Entity<UserSubService>()
            .HasOne(us => us.SubService)
            .WithMany(s => s.Managers)
            .HasForeignKey(us => us.SubServiceId);

        // ── UserManagedService ──
        modelBuilder.Entity<UserManagedService>()
            .HasKey(us => new { us.UserId, us.ServiceId });

        modelBuilder.Entity<UserManagedService>()
            .HasOne(us => us.User)
            .WithMany(u => u.ManagedServices)
            .HasForeignKey(us => us.UserId);

        modelBuilder.Entity<UserManagedService>()
            .HasOne(us => us.Service)
            .WithMany(s => s.ManagedByUsers)
            .HasForeignKey(us => us.ServiceId);
        // ── ShiftAssignment ──
        modelBuilder.Entity<ShiftAssignment>()
            .HasIndex(sa => new { sa.UserId, sa.AssignedDate })
            .IsUnique();

        // v120 — horaires saisis à la main (colonnes ajoutées par PlanningSchemaPatches.EnsureHorairesManuelsAsync).
        modelBuilder.Entity<ShiftAssignment>().Ignore(a => a.HorairesManuels);

        modelBuilder.Entity<ShiftAssignment>()
            .HasOne(a => a.User)
            .WithMany(u => u.ShiftAssignments)
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ShiftAssignment>()
            .HasOne(a => a.WeeklyPlanning)
            .WithMany(p => p.ShiftAssignments)
            .HasForeignKey(a => a.WeeklyPlanningId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ShiftAssignment>()
            .HasOne(a => a.SubServiceShiftConfig)
            .WithMany()
            .HasForeignKey(a => a.SubServiceShiftConfigId)
            .OnDelete(DeleteBehavior.SetNull)
            .IsRequired(false);

        modelBuilder.Entity<ShiftAssignment>()
            .HasOne(a => a.ShiftModeProfile)
            .WithMany()
            .HasForeignKey(a => a.ShiftModeProfileId)
            .OnDelete(DeleteBehavior.SetNull)
            .IsRequired(false);

        // ── ShiftModeProfile ──
        modelBuilder.Entity<ShiftModeProfile>(entity =>
        {
            entity.Property(e => e.Title).IsRequired().HasMaxLength(100);
            entity.HasIndex(e => new { e.SubServiceId, e.Title });
            entity.HasOne(e => e.SubService)
                .WithMany(s => s.ShiftModeProfiles)
                .HasForeignKey(e => e.SubServiceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WeeklyCellShiftModePlan>(entity =>
        {
            entity.Property(e => e.WeekCode).IsRequired().HasMaxLength(16);
            entity.HasIndex(e => new { e.SubServiceId, e.WeekCode }).IsUnique();
            entity.HasOne(e => e.SubService)
                .WithMany()
                .HasForeignKey(e => e.SubServiceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.ValidatedBy)
                .WithMany()
                .HasForeignKey(e => e.ValidatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<WeeklyEmployeeShiftMode>(entity =>
        {
            entity.HasIndex(e => new { e.WeeklyCellShiftModePlanId, e.UserId }).IsUnique();
            entity.HasOne(e => e.Plan)
                .WithMany(p => p.EmployeeModes)
                .HasForeignKey(e => e.WeeklyCellShiftModePlanId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.ShiftModeProfile)
                .WithMany()
                .HasForeignKey(e => e.ShiftModeProfileId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // ── WeeklyPlanning ──
        modelBuilder.Entity<WeeklyPlanning>()
            .HasOne(p => p.Validator)
            .WithMany()
            .HasForeignKey(p => p.ValidatedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<WeeklyPlanning>()
            .HasIndex(p => new { p.WeekCode, p.SubServiceId })
            .IsUnique();

        // ── Declaration ──
        modelBuilder.Entity<Declaration>()
            .HasOne(d => d.User)
            .WithMany(u => u.Declarations)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Declaration>()
            .HasOne(d => d.Resolver)
            .WithMany()
            .HasForeignKey(d => d.ResolverId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Reclamation>().HasMany(r => r.Historique)
        .WithOne(h => h.Reclamation)
        .HasForeignKey(h => h.ReclamationId)
        .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Proposition>().HasMany(p => p.Historique)
            .WithOne(h => h.Proposition)
            .HasForeignKey(h => h.PropositionId)
            .OnDelete(DeleteBehavior.Cascade);

        // ── Conge ──
        modelBuilder.Entity<Conge>(entity =>
        {
            entity.HasOne(c => c.User)
                  .WithMany()
                  .HasForeignKey(c => c.UserId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(c => new { c.UserId, c.StartDate, c.EndDate });
            entity.HasIndex(c => c.SourceDemandeId);
        });

        // ── SubServiceShiftConfig ──
        modelBuilder.Entity<SubServiceShiftConfig>(entity =>
        {
            entity.Property(e => e.Label).IsRequired().HasMaxLength(50);
            entity.Property(e => e.WeekCode).HasMaxLength(10);
            entity.Property(e => e.BreakSlotsJson).HasMaxLength(128);
            entity.Property(e => e.Percentage).HasPrecision(5, 2);
            entity.Property(e => e.ShiftKind).HasConversion<int>();
            entity.Ignore(e => e.EndTime);
            entity.HasOne(e => e.SubService)
                  .WithMany()
                  .HasForeignKey(e => e.SubServiceId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.ShiftModeProfile)
                  .WithMany(p => p.ShiftConfigs)
                  .HasForeignKey(e => e.ShiftModeProfileId)
                  .OnDelete(DeleteBehavior.SetNull)
                  .IsRequired(false);

            // Template: unique (SubServiceId, Mode, Saturday, Label) when IsTemplate
            entity.HasIndex(e => new { e.SubServiceId, e.ShiftModeProfileId, e.AppliesToSaturday, e.Label })
                .IsUnique()
                .HasFilter("\"IsTemplate\" = TRUE");

            // Snapshot: unique (SubServiceId, WeekCode, Mode, Saturday, Label) when not template
            entity.HasIndex(e => new { e.SubServiceId, e.WeekCode, e.ShiftModeProfileId, e.AppliesToSaturday, e.Label })
                .IsUnique()
                .HasFilter("\"IsTemplate\" = FALSE AND \"WeekCode\" IS NOT NULL");
        });

        modelBuilder.Entity<PlanningConsultation>(entity =>
        {
            entity.HasIndex(e => new { e.PlanningId, e.UserId }).IsUnique();
            entity.HasOne(e => e.Planning)
                .WithMany()
                .HasForeignKey(e => e.PlanningId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PlanningAutoGenerateSettings>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(32);
            entity.Property(e => e.TimeZone).HasMaxLength(64);
            entity.Property(e => e.Target).HasMaxLength(32);
            entity.Property(e => e.LastRunWeekCode).HasMaxLength(16);
            entity.Property(e => e.LastValidationReminderWeekCode).HasMaxLength(16);
            entity.Property(e => e.SenderFromEmail).HasMaxLength(256);
            entity.Property(e => e.SenderDisplayName).HasMaxLength(128);
            entity.Property(e => e.SmtpHost).HasMaxLength(256);
            entity.Property(e => e.SmtpUser).HasMaxLength(256);
            entity.Property(e => e.SmtpPassword).HasMaxLength(512);
            entity.Property(e => e.MailSendMode).HasMaxLength(16);
            entity.Property(e => e.MailApiProvider).HasMaxLength(32);
            entity.Property(e => e.MailApiKey).HasMaxLength(512);
        });

        modelBuilder.Entity<PlanningChangeRequest>(entity =>
        {
            entity.Property(e => e.WeekCode).IsRequired().HasMaxLength(16);
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.RejectionReason).HasMaxLength(1000);
            entity.Property(e => e.Status).HasConversion<int>();
            entity.HasIndex(e => new { e.RequesterUserId, e.WeekCode });
            entity.HasIndex(e => new { e.Status, e.WeekCode });
            entity.HasOne(e => e.Requester)
                .WithMany()
                .HasForeignKey(e => e.RequesterUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.CurrentAssignment)
                .WithMany()
                .HasForeignKey(e => e.CurrentAssignmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.ProposedSwapUser)
                .WithMany()
                .HasForeignKey(e => e.ProposedSwapUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.ProcessedBy)
                .WithMany()
                .HasForeignKey(e => e.ProcessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.SupervisorProcessedBy)
                .WithMany()
                .HasForeignKey(e => e.SupervisorProcessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // v219 — table créée par PlanningSchemaPatches.EnsureAgentsHorairesFixesAsync.
        modelBuilder.Entity<AgentHoraireFixe>(entity =>
        {
            entity.ToTable("AgentsHorairesFixes");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).ValueGeneratedNever();
            entity.HasIndex(e => e.SubServiceId);
        });

        modelBuilder.Entity<PlanningExceptionalRequest>(entity =>
        {
            entity.Property(e => e.WeekCode).IsRequired().HasMaxLength(16);
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.LibelleDemande).HasMaxLength(200);
            entity.Property(e => e.RejectionReason).HasMaxLength(1000);
            entity.Property(e => e.JustificationFileName).HasMaxLength(260);
            entity.Property(e => e.JustificationContentType).HasMaxLength(128);
            entity.Property(e => e.Status).HasConversion<int>();
            entity.HasIndex(e => new { e.WeekCode, e.SubServiceId, e.Status });
            entity.HasIndex(e => new { e.RequesterUserId, e.CreatedAt });
            entity.HasIndex(e => new { e.RequesterUserId, e.RequestedDate })
                .IsUnique()
                .HasFilter("\"Status\" IN (0, 1, 2)");
            entity.HasOne(e => e.Requester)
                .WithMany()
                .HasForeignKey(e => e.RequesterUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.SubService)
                .WithMany()
                .HasForeignKey(e => e.SubServiceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.RequestedShiftTemplate)
                .WithMany()
                .HasForeignKey(e => e.RequestedShiftTemplateId)
                .OnDelete(DeleteBehavior.SetNull)
                .IsRequired(false);
            entity.HasOne(e => e.SupervisorProcessedBy)
                .WithMany()
                .HasForeignKey(e => e.SupervisorProcessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.RhProcessedBy)
                .WithMany()
                .HasForeignKey(e => e.RhProcessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.ProcessedBy)
                .WithMany()
                .HasForeignKey(e => e.ProcessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PlanningReinforcementRequest>(entity =>
        {
            entity.Property(e => e.WeekCode).IsRequired().HasMaxLength(16);
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.Status).HasConversion<int>();
            entity.HasIndex(e => new { e.SubServiceId, e.SaturdayDate, e.Status });
            entity.HasIndex(e => new { e.WeekCode, e.SubServiceId });
            entity.HasOne(e => e.SubService)
                .WithMany()
                .HasForeignKey(e => e.SubServiceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.CreatedBy)
                .WithMany()
                .HasForeignKey(e => e.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.WeeklyPlanning)
                .WithMany()
                .HasForeignKey(e => e.WeeklyPlanningId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PlanningReinforcementVolunteer>(entity =>
        {
            entity.Property(e => e.Status).HasConversion<int>();
            entity.HasIndex(e => new { e.RequestId, e.UserId }).IsUnique();
            entity.HasOne(e => e.Request)
                .WithMany(r => r.Volunteers)
                .HasForeignKey(e => e.RequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.SelectedShiftConfig)
                .WithMany()
                .HasForeignKey(e => e.SelectedShiftConfigId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ── PlanningComment ──
        modelBuilder.Entity<PlanningComment>(entity =>
        {
            entity.HasIndex(e => new { e.WeeklyPlanningId, e.UserId }).IsUnique();
            entity.Property(e => e.Comment).IsRequired().HasMaxLength(500);
            entity.HasOne(e => e.WeeklyPlanning)
                  .WithMany()
                  .HasForeignKey(e => e.WeeklyPlanningId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.User)
                  .WithMany()
                  .HasForeignKey(e => e.UserId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // ✅ NOUVEAU — Newsletter ──────────────────────────────────────────────



        // ✅ CONFIGURATION CORRIGÉE — Newsletter
        modelBuilder.Entity<NewsletterCampaign>()
            .HasOne(c => c.Newsletter)
            .WithMany(n => n.Campaigns)
            .HasForeignKey(c => c.NewsletterId)
            .OnDelete(DeleteBehavior.Restrict);

        // ✅ À UTILISER
        modelBuilder.Entity<CampaignAnalytics>()
            .HasOne(a => a.Campaign)
            .WithMany(c => c.Analytics)
            .HasForeignKey(a => a.CampaignId);

        // On indique juste que UserId est requis, sans créer de relation complexe 
        // si ApplicationUser n'est pas géré par ce DbContext précis.
        modelBuilder.Entity<CampaignAnalytics>()
            .Property(a => a.UserId)
            .IsRequired();

        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox_messages");
            e.HasKey(x => x.Id);
            e.Property(x => x.MessageType).HasMaxLength(512);
            e.HasIndex(x => x.ProcessedAt);
        });

        // Table créée via PlanningSchemaPatches (DDL idempotent), pas via migration.
        modelBuilder.Entity<PlanningNotification>(e =>
        {
            e.ToTable("PlanningNotifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.WeekCode).HasMaxLength(64);
            e.Property(x => x.SubServiceName).HasMaxLength(200);
            e.Property(x => x.Lien).HasMaxLength(300);
            e.Property(x => x.Categorie).HasMaxLength(40);
            e.Property(x => x.AuteurNom).HasMaxLength(150);
            e.HasIndex(x => x.AuthUserId);
        });

        modelBuilder.Entity<EmployeeImportFieldConfig>(e =>
        {
            e.HasIndex(x => x.FieldKey).IsUnique();
            e.Property(x => x.AliasesJson).HasColumnType("jsonb");
            e.Property(x => x.DataType).HasMaxLength(32).HasDefaultValue("text");
        });

        modelBuilder.Entity<UserCustomFieldValue>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.FieldKey }).IsUnique();
            e.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.FieldKey).HasMaxLength(128);
        });

        modelBuilder.Entity<EmployeeImportJob>(e =>
        {
            e.HasMany(j => j.Lines)
                .WithOne(l => l.Job)
                .HasForeignKey(l => l.JobId)
                .OnDelete(DeleteBehavior.Cascade);
            e.Property(j => j.FileContent).HasColumnType("bytea");
            e.Property(j => j.ContentType).HasMaxLength(128);
            e.Property(j => j.Status).HasMaxLength(32);
            e.Property(j => j.ErrorMessage).HasMaxLength(2000);
        });

        modelBuilder.Entity<EmployeeImportJobLine>(e =>
        {
            e.HasIndex(l => new { l.JobId, l.LineNumber });
        });

        modelBuilder.Entity<EmployeeImportSession>(e =>
        {
            e.HasIndex(s => s.ExpiresAt);
            e.Property(s => s.FileContent).HasColumnType("bytea");
            e.Property(s => s.ContentType).HasMaxLength(128);
        });

        modelBuilder.Entity<UserHrProfile>(e =>
        {
            e.ToTable("user_hr_profiles");
            e.HasKey(x => x.UserId);
            e.Property(x => x.Poste).HasMaxLength(160);
            e.Property(x => x.TypeContrat).HasMaxLength(60);
            e.Property(x => x.NumeroBox).HasMaxLength(40);
            e.Property(x => x.TypeEmploye).HasMaxLength(20);
            e.Property(x => x.CarteImmatriculation).HasMaxLength(32);
            e.Property(x => x.NumeroPasseport).HasMaxLength(32);
            e.HasOne(x => x.User)
                .WithOne()
                .HasForeignKey<UserHrProfile>(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MediaAsset>(e =>
        {
            e.ToTable("MediaAssets");
            e.HasKey(x => x.Id);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.ContentType).HasMaxLength(128);
            e.Property(x => x.StoragePath).HasMaxLength(512);
            e.Property(x => x.UploadedByUserId).HasMaxLength(128);
            e.HasIndex(x => new { x.OwnerType, x.OwnerId });
        });

        modelBuilder.Entity<TicketComment>(e =>
        {
            e.ToTable("TicketComments");
            e.HasKey(x => x.Id);
            e.Property(x => x.AuthorId).HasMaxLength(128);
            e.Property(x => x.AuthorNom).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(4000);
            e.HasIndex(x => new { x.OwnerType, x.OwnerId });
        });

        // ── Espace Aide : guides de l'application ──
        modelBuilder.Entity<AppGuide>(e =>
        {
            e.ToTable("AppGuides");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.ExternalUrl).HasMaxLength(1000);
            e.Property(x => x.TargetRoles).HasMaxLength(1000);
            e.Property(x => x.CreatedBy).HasMaxLength(128);
            e.HasIndex(x => new { x.IsActive, x.SortOrder });
        });

        modelBuilder.Entity<AppGuideView>(e =>
        {
            e.ToTable("AppGuideViews");
            e.HasKey(x => x.Id);
            e.Property(x => x.UserKey).HasMaxLength(128).IsRequired();
            e.HasIndex(x => new { x.GuideId, x.UserKey }).IsUnique();
        });

        // ── E-mails : file d'envoi, préférences, curseur des notifications ──
        // Pointages ZKBio Time (lecture seule) : heures locales des pointeuses, sans fuseau.
        modelBuilder.Entity<PointageBrut>(e =>
        {
            e.ToTable("PointagesBruts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.EmpCode).HasMaxLength(32).IsRequired();
            e.Property(x => x.PunchTime).HasColumnType("timestamp without time zone");
            e.Property(x => x.UploadTime).HasColumnType("timestamp without time zone");
            e.Property(x => x.TerminalSn).HasMaxLength(64);
            e.Property(x => x.TerminalAlias).HasMaxLength(128);
            e.Property(x => x.NomBioTime).HasMaxLength(200);
            e.HasIndex(x => new { x.EmpCode, x.PunchTime });
            e.HasIndex(x => x.PunchTime);
            // v216 : supprimé dans ZKBio Time = invisible partout (écrans, présences, heures sup., paie).
            e.HasQueryFilter(x => x.RetireLe == null);
        });

        modelBuilder.Entity<PointageCorrespondance>(e =>
        {
            e.ToTable("PointageCorrespondances");
            e.HasKey(x => x.EmpCode);
            e.Property(x => x.EmpCode).HasMaxLength(32);
            e.Property(x => x.Statut).HasMaxLength(16).IsRequired();
            e.Property(x => x.NomBioTime).HasMaxLength(200);
            e.Property(x => x.DepartementBioTime).HasMaxLength(200);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.Statut);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PointageSyncState>(e =>
        {
            e.ToTable("PointageSyncStates");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(32);
            e.Property(x => x.DerniereErreur).HasMaxLength(1000);
        });

        // Régimes horaires (planning fixe par jour de semaine, défini par l'Admin).
        modelBuilder.Entity<RegimeHoraire>(e =>
        {
            e.ToTable("RegimesHoraires");
            e.HasKey(x => x.Id);
            e.Property(x => x.Nom).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Nom).IsUnique();
            e.HasMany(x => x.Jours).WithOne(x => x.RegimeHoraire).HasForeignKey(x => x.RegimeHoraireId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Affectations).WithOne(x => x.RegimeHoraire).HasForeignKey(x => x.RegimeHoraireId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RegimeHoraireJour>(e =>
        {
            e.ToTable("RegimeHoraireJours");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.RegimeHoraireId, x.JourSemaine }).IsUnique();
        });

        modelBuilder.Entity<RegimeHoraireAffectation>(e =>
        {
            e.ToTable("RegimeHoraireAffectations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Cible).HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.Cible, x.CibleId }).IsUnique();
            e.HasIndex(x => x.RegimeHoraireId);
        });

        modelBuilder.Entity<FicheReferenceModification>(e =>
        {
            e.ToTable("FichesReferenceModifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.Fichier).HasMaxLength(260);
            e.Property(x => x.Auteur).HasMaxLength(160);
            e.Property(x => x.Agent).HasMaxLength(200);
            e.Property(x => x.Champ).HasMaxLength(60);
            e.HasIndex(x => x.ImportId);
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<ReaffectationAgent>(e =>
        {
            e.ToTable("ReaffectationsAgents");
            e.HasKey(x => x.Id);
            e.Property(x => x.AncienLibelle).HasMaxLength(300);
            e.Property(x => x.NouveauLibelle).HasMaxLength(300);
            e.Property(x => x.Motif).HasMaxLength(500);
            e.Property(x => x.Origine).HasMaxLength(40);
            e.Property(x => x.CreatedByNom).HasMaxLength(160);
            e.Property(x => x.AncienRole).HasMaxLength(80);
            e.Property(x => x.NouveauRole).HasMaxLength(80);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<HeureSortieAcces>(e =>
        {
            e.ToTable("HeureSortieAcces");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.Property(x => x.ChoixProduction).HasMaxLength(16);
            e.Property(x => x.ProductionBase).HasMaxLength(4);
        });

        modelBuilder.Entity<HeureSortieChoixJour>(e =>
        {
            e.ToTable("HeureSortieChoixJours");
            e.HasKey(x => new { x.UserId, x.Jour });
            e.Property(x => x.Choix).HasMaxLength(4);
        });

        // Planning IT : horaires saisis par les membres de la cellule IT.
        modelBuilder.Entity<PresenceJour>(e =>
        {
            e.ToTable("PresenceJours");
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.MotifAutorisation).HasMaxLength(300);
            e.Property(x => x.Commentaire).HasMaxLength(1000);
            e.Property(x => x.UpdatedByNom).HasMaxLength(120);
            e.HasIndex(x => new { x.UserId, x.Jour }).IsUnique();
            e.HasIndex(x => x.Jour);
        });

        modelBuilder.Entity<Avertissement>(e =>
        {
            e.ToTable("Avertissements");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasMaxLength(60).IsRequired();
            e.Property(x => x.Commentaire).HasMaxLength(1000).IsRequired();
            e.Property(x => x.CreatedByNom).HasMaxLength(120);
            e.Property(x => x.Code).HasMaxLength(8);
            e.HasIndex(x => new { x.UserId, x.Date });
        });

        modelBuilder.Entity<PresenceTypePersonnalise>(e =>
        {
            e.ToTable("PresenceTypesPersonnalises");
            e.HasKey(x => x.Id);
            e.Property(x => x.Categorie).HasMaxLength(20).IsRequired();
            e.Property(x => x.Libelle).HasMaxLength(60).IsRequired();
            e.Property(x => x.CreatedByNom).HasMaxLength(120);
            e.HasIndex(x => x.Categorie);
        });

        modelBuilder.Entity<ElementVariablePaie>(e =>
        {
            e.ToTable("ElementsVariablesPaie");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasMaxLength(60).IsRequired();
            e.Property(x => x.Montant).HasPrecision(12, 2);
            e.Property(x => x.Heures).HasPrecision(6, 2);
            e.Property(x => x.Commentaire).HasMaxLength(1000).IsRequired();
            e.Property(x => x.CreatedByNom).HasMaxLength(120);
            e.HasIndex(x => new { x.UserId, x.Date });
        });

        modelBuilder.Entity<IndicateurAccueilJour>(e =>
        {
            e.ToTable("accueil_indicateurs_jour");
            e.HasKey(x => x.Id);
            e.Property(x => x.Cle).HasMaxLength(60).IsRequired();
            e.Property(x => x.Valeur).HasPrecision(14, 2);
            e.HasIndex(x => new { x.SubjectId, x.Jour, x.Cle }).IsUnique();
        });

        modelBuilder.Entity<JournalAction>(e =>
        {
            e.ToTable("journal_actions");
            e.HasKey(x => x.Id);
            e.Property(x => x.ActeurNom).HasMaxLength(160).IsRequired();
            e.Property(x => x.ActeurRole).HasMaxLength(60);
            e.Property(x => x.Module).HasMaxLength(60).IsRequired();
            e.Property(x => x.Operation).HasMaxLength(60).IsRequired();
            e.Property(x => x.Entite).HasMaxLength(60).IsRequired();
            e.Property(x => x.EntiteId).HasMaxLength(80);
            e.Property(x => x.Element).HasMaxLength(400).IsRequired();
            e.Property(x => x.Details).HasMaxLength(2000);
            e.Property(x => x.Source).HasMaxLength(200);
            e.HasIndex(x => x.Horodatage);
            e.HasIndex(x => new { x.Module, x.Horodatage });
            e.HasIndex(x => x.ActeurId);
            e.HasIndex(x => x.CibleUserId);
        });

        modelBuilder.Entity<PaiePeriodeValidation>(e =>
        {
            e.ToTable("PaiePeriodeValidations");
            e.HasKey(x => x.Id);
            e.Property(x => x.ValideParNom).HasMaxLength(160).IsRequired();
            e.Property(x => x.Commentaire).HasMaxLength(500);
            e.Property(x => x.RouvertParNom).HasMaxLength(160);
            e.HasIndex(x => new { x.PeriodeDu, x.PeriodeAu });
        });

        modelBuilder.Entity<DossierDocument>(e =>
        {
            e.ToTable("DossierDocuments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Categorie).HasMaxLength(60).IsRequired();
            e.Property(x => x.NomFichier).HasMaxLength(255).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
            e.Property(x => x.Commentaire).HasMaxLength(500);
            e.Property(x => x.CreatedByNom).HasMaxLength(120);
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<ProcessDocument>(e =>
        {
            e.ToTable("ProcessDocuments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Dossier).HasMaxLength(80).IsRequired();
            e.Property(x => x.Titre).HasMaxLength(200).IsRequired();
            e.Property(x => x.NomFichier).HasMaxLength(255).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
            e.Property(x => x.Commentaire).HasMaxLength(1000);
            e.Property(x => x.Activites).HasMaxLength(600).IsRequired();
            e.Property(x => x.Poles).HasMaxLength(2000).IsRequired();
            e.Property(x => x.CreatedByNom).HasMaxLength(120);
            e.HasIndex(x => x.Dossier);
        });

        modelBuilder.Entity<PlanningItHoraire>(e =>
        {
            e.ToTable("PlanningItHoraires");
            e.HasKey(x => x.Id);
            e.Property(x => x.Statut).HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.UserId, x.Jour }).IsUnique();
            e.HasIndex(x => x.Jour);
        });

        modelBuilder.Entity<PlanningItCommentaire>(e =>
        {
            e.ToTable("PlanningItCommentaires");
            e.HasKey(x => x.Id);
            e.Property(x => x.Texte).HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.UserId, x.Semaine }).IsUnique();
        });

        // v100 — Planning de l'encadrement (tables créées par PlanningSchemaPatches.EnsurePlanningEncadrementAsync).
        modelBuilder.Entity<EncadrementHoraire>(e =>
        {
            e.ToTable("EncadrementHoraires");
            e.HasKey(x => x.Id);
            e.Property(x => x.Libelle).HasMaxLength(60).IsRequired();
            e.Property(x => x.Activite).HasMaxLength(80);
            e.HasIndex(x => x.FloorId);
        });

        modelBuilder.Entity<EncadrementMembre>(e =>
        {
            e.ToTable("EncadrementMembres");
            e.HasKey(x => new { x.FloorId, x.UserId });
            e.Property(x => x.ModeSamedi).HasMaxLength(20).IsRequired();
            e.Property(x => x.ActivitePlanning).HasMaxLength(80);
        });

        // v116 — Responsables des plannings Formation / Qualité (PlanningSchemaPatches.EnsurePlanningManagerialV116Async).
        modelBuilder.Entity<EncadrementGestionnaire>(e =>
        {
            e.ToTable("EncadrementGestionnaires");
            e.HasKey(x => new { x.FloorId, x.UserId });
        });

        // v147 — Équipes managériales (PlanningSchemaPatches.EnsurePlanningManagerialV147Async).
        modelBuilder.Entity<EncadrementEquipe>(e =>
        {
            e.ToTable("EncadrementEquipes");
            e.HasKey(x => x.Numero);
            e.Property(x => x.Numero).ValueGeneratedNever();
            e.Property(x => x.Nom).HasMaxLength(80).IsRequired();
        });

        modelBuilder.Entity<EncadrementPlanning>(e =>
        {
            e.ToTable("EncadrementPlannings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Statut).HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.FloorId, x.Lundi }).IsUnique();
        });

        modelBuilder.Entity<EncadrementAffectation>(e =>
        {
            e.ToTable("EncadrementAffectations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Statut).HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.PlanningId, x.UserId, x.Jour }).IsUnique();
            e.HasIndex(x => new { x.UserId, x.Jour });
        });

        modelBuilder.Entity<EmailOutboxMessage>(e =>
        {
            e.ToTable("EmailOutboxMessages");
            e.HasKey(x => x.Id);
            e.Property(x => x.ToEmail).HasMaxLength(320).IsRequired();
            e.Property(x => x.Category).HasMaxLength(40).IsRequired();
            e.Property(x => x.Subject).HasMaxLength(300).IsRequired();
            e.Property(x => x.HtmlBody).IsRequired();
            e.Property(x => x.DedupKey).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => x.DedupKey).IsUnique().HasFilter("\"DedupKey\" IS NOT NULL");
        });

        modelBuilder.Entity<NotificationEmailPreference>(e =>
        {
            e.ToTable("NotificationEmailPreferences");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
        });

        modelBuilder.Entity<NotificationEmailCursor>(e =>
        {
            e.ToTable("NotificationEmailCursors");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(32);
        });
    }
}