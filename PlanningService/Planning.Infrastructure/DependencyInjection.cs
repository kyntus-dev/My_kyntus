using Kyntus.Caching;
using Kyntus.Iam;
using Kyntus.Messaging.Outbox;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Planning.Application.Abstractions;
using Planning.Application.Abstractions.EmployeeImport;
using Planning.Infrastructure.Messaging.Consumers;
using Planning.Infrastructure.Messaging.Publishers;
using Planning.Infrastructure.Persistence;
using Planning.Infrastructure.Services;
using Planning.Infrastructure.Services.EmployeeImport;
using Shared.Kernel.Push;
using Planning.Application.NotificationEmail;
using Planning.Infrastructure.Services.NotificationEmail;
using Planning.Application.Pointage;
using Planning.Infrastructure.Services.Pointage;
using Microsoft.Extensions.Options;
using PlanningServiceImpl = Planning.Infrastructure.Services.PlanningService;

namespace Planning.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPlanningInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isTesting)
    {
        services.AddSingleton<SlowQueryCommandInterceptor>();
        // v64 : journal d'actions (Audit et conformité).
        services.AddHttpContextAccessor();
        services.AddSingleton<Planning.Infrastructure.Persistence.JournalActions.JournalActionsInterceptor>();
        // v109 : auteur des notifications (personne connectée qui déclenche l'action).
        services.AddSingleton<Planning.Infrastructure.Services.Notifications.AuteurNotificationsInterceptor>();
        services.AddScoped<IJournalActionsService, JournalActionsService>();
        // v191 — Super Admin invisible pour les autres comptes.
        services.AddScoped<ISuperAdminsConnus, SuperAdminsConnus>();
        // v87 : historique personnel des indicateurs de l'accueil.
        services.AddScoped<IAccueilIndicateursService, AccueilIndicateursService>();
        if (isTesting)
        {
            services.AddDbContext<AppDbContext>((sp, options) =>
            {
                options.UseSqlite(configuration.GetConnectionString("DefaultConnection")
                    ?? "DataSource=planning_characterization_test.db");
                options.AddInterceptors(
                    sp.GetRequiredService<SlowQueryCommandInterceptor>(),
                    sp.GetRequiredService<Planning.Infrastructure.Services.Notifications.AuteurNotificationsInterceptor>());
            });
        }
        else
        {
            services.AddDbContext<AppDbContext>((sp, options) =>
            {
                options.UseNpgsql(configuration.GetConnectionString("DefaultConnection"));
                options.AddInterceptors(
                    sp.GetRequiredService<SlowQueryCommandInterceptor>(),
                    sp.GetRequiredService<Planning.Infrastructure.Persistence.JournalActions.JournalActionsInterceptor>(),
                    sp.GetRequiredService<Planning.Infrastructure.Services.Notifications.AuteurNotificationsInterceptor>());
            });
        }

        services.AddKyntusOutbox<AppDbContext>();
        services.AddKyntusCaching(configuration);
        // v60 — Appels Auth : signale le Super Admin (protection de son compte).
        services.AddHttpContextAccessor();
        services.AddTransient<ActingSuperAdminHeaderHandler>();
        services.AddKyntusIamViaDirectoryHttp(
            configuration["Directory:BaseUrl"] ?? "http://employee-directory-backend:8080");
        services.AddDesktopPushClient(configuration);
        services.AddHttpClient("PlanningMailApi", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<MailKitPlanningEmailSender>();
        services.AddScoped<IPlanningEmailSender>(sp => sp.GetRequiredService<MailKitPlanningEmailSender>());
        services.AddScoped<IPlanningEmailReadiness>(sp => sp.GetRequiredService<MailKitPlanningEmailSender>());
        services.AddScoped<Planning.Infrastructure.Services.HorairesFixesAgentsService>();
        services.AddScoped<IPilotPlanningPersonalEmailService, PilotPlanningPersonalEmailService>();
        // E-mails des plannings et des notifications : file d'envoi + boucle d'envoi à cadence limitée.
        services.Configure<NotificationEmailOptions>(configuration.GetSection(NotificationEmailOptions.SectionName));
        services.AddScoped<INotificationEmailQueue, NotificationEmailQueue>();
        // v62 : cloche de l'application (notification à la personne concernée après chaque action).
        services.AddScoped<IAppNotifier, Planning.Infrastructure.Services.Notifications.AppNotifier>();
        services.AddScoped<EmailOutboxProcessor>();
        services.AddScoped<INotificationEmailSettingsService, NotificationEmailSettingsService>();
        if (!isTesting)
            services.AddHostedService<NotificationEmailHostedService>();

        // Pointages ZKBio Time (lecture seule) : désactivé tant que Pointage__Enabled n'est pas à true.
        services.Configure<PointageOptions>(configuration.GetSection(PointageOptions.SectionName));
        services.AddHttpClient(BioTimeClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(sp =>
                BioTimeClient.CreateHandler(sp.GetRequiredService<IOptions<PointageOptions>>().Value));
        services.AddSingleton<BioTimeClient>();
        services.AddScoped<IPointageSyncService, PointageSyncService>();
        services.AddScoped<IPointageQueryService, PointageQueryService>();
        services.AddScoped<IRegimeHoraireService, RegimeHoraireService>();
        services.AddScoped<Planning.Application.PlanningIt.IPlanningItService, Planning.Infrastructure.Services.PlanningIt.PlanningItService>();
        // v131 — Planning saisi à la main (Facturation).
        services.AddScoped<Planning.Application.PlanningManuel.IPlanningManuelService, Planning.Infrastructure.Services.PlanningManuel.PlanningManuelService>();
        // v167 — Import d'un planning fait hors de l'application (fichier Excel de l'équipe).
        services.AddScoped<Planning.Application.PlanningImport.IPlanningImportService, Planning.Infrastructure.Services.PlanningImport.PlanningImportService>();
        // v100 : planning de l'encadrement (RP, superviseurs, référents techniques, formation, qualité), un par pôle.
        services.AddScoped<Planning.Infrastructure.Services.Encadrement.PlanningEncadrementService>();
        services.AddMemoryCache();
        services.AddScoped<Planning.Application.Presence.IPresenceService, Planning.Infrastructure.Services.Presence.PresenceService>();
        // v125 — reprise de l'historique du calendrier de présence HTEL (v2_api_commentaires.php).
        services.AddScoped<Planning.Infrastructure.Services.Presence.ImportPresencesHtelService>();
        services.AddHttpClient(Planning.Infrastructure.Services.Presence.ImportPresencesHtelService.ClientHttp,
            c => c.Timeout = TimeSpan.FromSeconds(120));
        services.AddScoped<Planning.Application.Presence.IPresenceSuiviService, Planning.Infrastructure.Services.Presence.PresenceSuiviService>();
        // v48 : bibliothèque Process Bytel (procédures partagées aux agents).
        services.AddScoped<Planning.Application.Presence.IProcessDocumentService, Planning.Infrastructure.Services.Presence.ProcessDocumentService>();
        services.AddScoped<Planning.Application.Presence.IPlanningExportService, Planning.Infrastructure.Services.PlanningExport.PlanningExportService>();
        if (!isTesting)
            services.AddHostedService<PointageSyncHostedService>();

        services.AddScoped<IFloorService, FloorService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<ICellulePlanningLookup, CellulePlanningLookup>();
        services.AddScoped<IPlanningCongeService, PlanningCongeService>();
        services.AddScoped<IUserLegacyExcelService, UserLegacyExcelService>();
        services.AddScoped<IServiceService, ServiceService>();
        services.AddScoped<ISubServiceService, SubServiceService>();
        services.AddHttpClient("DirectorySync");
        services.AddHttpClient("FormationSync");
        services.AddScoped<IDirectoryEmployeeEnsureClient, DirectoryEmployeeEnsureClient>();
        services.AddScoped<IDirectoryEmployeeWriteClient, DirectoryEmployeeWriteClient>();
        services.AddScoped<IFormationInitialTrainingClient, FormationInitialTrainingClient>();
        services.AddScoped<IDirectoryHierarchyClient, DirectoryHierarchyClient>();
        // Client interne vers Auth pour la gestion des rôles (même adresse et même clé que UserService).
        services.AddHttpClient(RoleService.AuthClient, (sp, client) =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var baseUrl = configuration["Auth:BaseUrl"] ?? "http://kyntus_auth_backend:8080/";
            client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
            client.Timeout = TimeSpan.FromSeconds(30);
            var apiKey = configuration["InternalServices:ApiKey"];
            if (!string.IsNullOrWhiteSpace(apiKey))
                client.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Service-Key", apiKey);
        }).AddHttpMessageHandler<ActingSuperAdminHeaderHandler>();
        // Réaffectations (v21) : implémentées par UserService (mêmes synchronisations que la fiche).
        services.AddScoped<IAgentReaffectation>(sp => (IAgentReaffectation)sp.GetRequiredService<IUserService>());
        // v67 : suppression définitive d'un compte (Admin et RH), implémentée par UserService.
        services.AddScoped<Planning.Application.Users.IUtilisateurSuppressionDefinitive>(
            sp => (Planning.Application.Users.IUtilisateurSuppressionDefinitive)sp.GetRequiredService<IUserService>());
        services.AddHttpClient<IUserService, UserService>((sp, client) =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var baseUrl = configuration["Auth:BaseUrl"] ?? "http://kyntus_auth_backend:8080/";
            client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
            client.Timeout = TimeSpan.FromSeconds(30);
            var apiKey = configuration["InternalServices:ApiKey"];
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                client.DefaultRequestHeaders.Remove("X-Internal-Service-Key");
                client.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Service-Key", apiKey);
            }
        }).AddHttpMessageHandler<ActingSuperAdminHeaderHandler>();
        // v56 : « mot de passe oublié » (écran de connexion) et API publique des employés.
        services.AddScoped<IMotDePasseOublieService, MotDePasseOublieService>();
        // v58 : validation du tableau de paie par les RH (verrouillage de la période).
        services.AddScoped<Planning.Infrastructure.Services.Presence.IPaieValidationService,
            Planning.Infrastructure.Services.Presence.PaieValidationService>();
        services.AddScoped<IPublicEmployesService, PublicEmployesService>();
        services.AddScoped<IContractService, ContractService>();
        services.AddScoped<IPlanningOrgMirrorService, PlanningOrgMirrorService>();
        services.AddScoped<IOrgReconciliationService, OrgReconciliationService>();
        services.AddScoped<IPlanningService, PlanningServiceImpl>();
        services.AddScoped<IPlanningLeaveImpactService, PlanningLeaveImpactService>();
        services.AddScoped<IPlanningPerimeterResolver, PlanningPerimeterResolver>();
        services.AddScoped<IPlanningChangeRequestService, PlanningChangeRequestService>();
        services.AddScoped<IPlanningExceptionalRequestService, PlanningExceptionalRequestService>();
        services.AddScoped<IPlanningReinforcementRequestService, PlanningReinforcementRequestService>();
        services.AddScoped<IPlanningPendingRequestsAlertService, PlanningPendingRequestsAlertService>();
        services.AddHostedService<WeeklyPlanningAutoGeneratorHostedService>();
        // v61 — Plannings alignés sur les agents réels (sortis retirés, arrivés ajoutés).
        services.AddHostedService<PlanningEffectifSyncHostedService>();
        // v193 — Plannings déjà générés : 1er janvier d'une semaine commencée en décembre → Férié.
        services.AddHostedService<CorrectionFerieNouvelAnHostedService>();
        services.AddHostedService<PendingRequestsReminderHostedService>();
        services.AddHostedService<Planning.Infrastructure.Services.Presence.AlerteJoursSansMotifHostedService>(); // v213
        services.AddScoped<IPlanningOrgMirrorService, PlanningOrgMirrorService>();
        services.AddScoped<IDirectoryOrgWriteClient, DirectoryOrgWriteClient>();

        services.AddScoped<IEmployeeFieldService, EmployeeFieldService>();
        services.AddSingleton<IEmployeeImportCredentialsStore, EmployeeImportCredentialsStore>();
        services.AddScoped<IEmployeeImportConfigService, EmployeeImportConfigService>();
        services.AddScoped<IEmployeeImportSessionStore, EmployeeImportSessionStore>();
        services.AddScoped<IEmployeeImportOrgResolver, EmployeeImportOrgResolver>();
        services.AddScoped<IEmployeeImportOrgGapAnalyzer, EmployeeImportOrgGapAnalyzer>();
        services.AddScoped<IEmployeeImportOrgProvisioner, EmployeeImportDirectoryOrgProvisioner>();
        services.AddScoped<IEmployeeImportStructureAssignmentService, EmployeeImportStructureAssignmentService>();
        services.AddScoped<IEmployeeImportExecutor, EmployeeImportExecutor>();
        services.AddScoped<IImportExecutionJournal, ImportExecutionJournal>();
        services.AddScoped<IEmployeeImportService, EmployeeImportService>();
        services.AddScoped<IEmployeeImportUserPersistence, EmployeeImportUserPersistence>();
        services.AddSingleton<IEmployeeImportExecuteQueue, EmployeeImportExecuteQueue>();
        services.AddHostedService<EmployeeImportExecuteHostedService>();
        services.AddSingleton<EmployeeImportFileParser>();
        services.AddSingleton<EmployeeImportColumnMatcher>();
        services.AddScoped<IEmployeeDocumentFieldQueryService, EmployeeDocumentFieldQueryService>();
        services.AddScoped<EmployeeImportTemplateBuilder>();
        // v63 — Fiches employés : fichier RH de référence + complétude.
        services.AddScoped<IFichesReferenceService, FichesReferenceService>();
        services.AddSingleton<FichesReferenceSuivi>();

        services.AddScoped<IReclamationService, ReclamationService>();
        services.AddScoped<IReclamationPerimetre, ReclamationPerimetre>(); // v152
        services.AddScoped<IPropositionService, PropositionService>();
        services.AddScoped<IReclamationNotificationService, ReclamationNotificationService>();
        services.AddScoped<INewsletterService, NewsletterService>();
        services.AddScoped<IMediaAssetService, MediaAssetService>();
        services.AddScoped<IAppGuideService, AppGuideService>();
        services.AddScoped<ITicketCommentService, TicketCommentService>();
        services.AddScoped<IEmployePublisher, EmployePublisher>();

        if (isTesting)
        {
            services.AddMassTransit(x => x.UsingInMemory((ctx, cfg) => cfg.ConfigureEndpoints(ctx)));
        }
        else
        {
            services.AddMassTransit(x =>
            {
                x.AddConsumer<CongeValideConsumer>();
                x.AddConsumer<CongeRefuseConsumer>();
                x.AddConsumer<CongeNotificationEmailConsumer>();
                x.AddConsumer<NotificationEmailRequestedConsumer>();
                x.AddConsumer<OrgStructureConsumer>();
                x.AddConsumer<DirectoryEmployeeProjectionConsumer>();
                x.AddConsumer<DirectoryEmployeeHrProfileProjectionConsumer>();
                x.AddConsumer<PlanningDirectoryOrgProjectionConsumer>();
                x.AddConsumer<InitialTrainingRejectedConsumer>();
                x.AddConsumer<InitialTrainingCompletedConsumer>();
                x.AddConsumer<TrainingSessionAssignedConsumer>();
                x.AddConsumer<TrainingSessionAnimatorAssignedConsumer>();
                x.AddConsumer<TrainingSessionStartedConsumer>();
                x.AddConsumer<InitialTrainingMissingDocumentsAlertConsumer>();
                x.AddConsumer<TrainingQuizPublishedConsumer>();
                x.AddConsumer<TrainingQuizAttemptSubmittedConsumer>();
                x.AddConsumer<TrainingQuizNeedsGradingConsumer>();
                x.AddConsumer<TrainingQuizValidatedConsumer>();
                x.AddConsumer<TrainingQuizRejectedConsumer>();
                x.AddConsumer<TrainingQuizResultReadyConsumer>();
                x.AddConsumer<CatalogEnrollmentDeadlineReminderConsumer>();
                x.AddConsumer<CatalogFormationAvailableConsumer>();
                x.AddConsumer<JournalActionConsumer>();

                x.UsingRabbitMq((ctx, cfg) =>
                {
                    cfg.Host(configuration["RabbitMQ:Host"] ?? "rabbitmq", "/", h =>
                    {
                        h.Username(configuration["RabbitMQ:Username"] ?? "guest");
                        h.Password(configuration["RabbitMQ:Password"] ?? "guest");
                    });

                    cfg.ReceiveEndpoint("planning-conge-valide", e =>
                        e.ConfigureConsumer<CongeValideConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-conge-refuse", e =>
                        e.ConfigureConsumer<CongeRefuseConsumer>(ctx));
                    // E-mails : files dédiées, indépendantes des traitements métier ci-dessus.
                    cfg.ReceiveEndpoint("planning-conge-email", e =>
                    {
                        e.UseMessageRetry(r => r.Intervals(1000, 5000, 15000));
                        e.ConfigureConsumer<CongeNotificationEmailConsumer>(ctx);
                    });
                    cfg.ReceiveEndpoint("planning-notification-email", e =>
                    {
                        e.UseMessageRetry(r => r.Intervals(1000, 5000, 15000));
                        e.ConfigureConsumer<NotificationEmailRequestedConsumer>(ctx);
                    });
                    // v64 : journal d'actions (droits d'accès publiés par l'annuaire…).
                    cfg.ReceiveEndpoint("planning-journal-actions", e =>
                    {
                        e.UseMessageRetry(r => r.Intervals(1000, 5000, 15000));
                        e.ConfigureConsumer<JournalActionConsumer>(ctx);
                    });
                    cfg.ReceiveEndpoint("planning-org-structure", e =>
                        e.ConfigureConsumer<OrgStructureConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-directory-employee", e =>
                        e.ConfigureConsumer<DirectoryEmployeeProjectionConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-directory-hr-profile", e =>
                        e.ConfigureConsumer<DirectoryEmployeeHrProfileProjectionConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-directory-org", e =>
                    {
                        // Les événements pôle → cellule → service arrivent en rafale : un traitement
                        // séquentiel respecte leur ordre, et les nouvelles tentatives couvrent le cas
                        // où un parent n'est pas encore projeté (sinon le message part en erreur et
                        // le service n'existe pas dans Planning).
                        e.ConcurrentMessageLimit = 1;
                        e.UseMessageRetry(r => r.Intervals(500, 2000, 5000, 15000, 30000));
                        e.ConfigureConsumer<PlanningDirectoryOrgProjectionConsumer>(ctx);
                    });
                    cfg.ReceiveEndpoint("planning-initial-training-rejected", e =>
                        e.ConfigureConsumer<InitialTrainingRejectedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-initial-training-completed", e =>
                        e.ConfigureConsumer<InitialTrainingCompletedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-session-assigned", e =>
                        e.ConfigureConsumer<TrainingSessionAssignedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-session-animator", e =>
                        e.ConfigureConsumer<TrainingSessionAnimatorAssignedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-session-started", e =>
                        e.ConfigureConsumer<TrainingSessionStartedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-initial-training-missing-docs", e =>
                        e.ConfigureConsumer<InitialTrainingMissingDocumentsAlertConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-quiz-published", e =>
                        e.ConfigureConsumer<TrainingQuizPublishedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-quiz-attempt-submitted", e =>
                        e.ConfigureConsumer<TrainingQuizAttemptSubmittedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-quiz-needs-grading", e =>
                        e.ConfigureConsumer<TrainingQuizNeedsGradingConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-quiz-validated", e =>
                        e.ConfigureConsumer<TrainingQuizValidatedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-quiz-rejected", e =>
                        e.ConfigureConsumer<TrainingQuizRejectedConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-training-quiz-result-ready", e =>
                        e.ConfigureConsumer<TrainingQuizResultReadyConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-catalog-enrollment-deadline", e =>
                        e.ConfigureConsumer<CatalogEnrollmentDeadlineReminderConsumer>(ctx));
                    cfg.ReceiveEndpoint("planning-catalog-formation-available", e =>
                        e.ConfigureConsumer<CatalogFormationAvailableConsumer>(ctx));

                    cfg.ConfigureEndpoints(ctx);
                });
            });
        }

        return services;
    }
}
