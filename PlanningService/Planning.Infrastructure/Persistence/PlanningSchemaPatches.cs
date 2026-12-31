using Microsoft.EntityFrameworkCore;

namespace Planning.Infrastructure.Persistence;

public static class PlanningSchemaPatches
{
    public static async Task EnsureOutboxTableAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS outbox_messages (
                "Id" uuid NOT NULL PRIMARY KEY,
                "MessageType" character varying(512) NOT NULL,
                "PayloadJson" text NOT NULL,
                "CorrelationId" text NULL,
                "AggregateId" text NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "ProcessedAt" timestamp with time zone NULL,
                "Error" text NULL,
                "RetryCount" integer NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS "IX_outbox_messages_ProcessedAt" ON outbox_messages ("ProcessedAt");
            """,
            ct);
    }

    public static async Task EnsurePlanningNotificationsTableAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PlanningNotifications" (
                "Id" serial PRIMARY KEY,
                "UserId" integer NOT NULL,
                "AuthUserId" integer NOT NULL,
                "WeeklyPlanningId" integer NULL,
                "WeekCode" character varying(64) NOT NULL DEFAULT '',
                "SubServiceName" character varying(200) NOT NULL DEFAULT '',
                "Message" text NOT NULL,
                "IsRead" boolean NOT NULL DEFAULT false,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "ReadAt" timestamp with time zone NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PlanningNotifications_AuthUserId" ON "PlanningNotifications" ("AuthUserId");
            ALTER TABLE "PlanningNotifications" ALTER COLUMN "WeekCode" TYPE character varying(64);
            ALTER TABLE "PlanningNotifications" ADD COLUMN IF NOT EXISTS "Lien" character varying(300) NULL;
            ALTER TABLE "PlanningNotifications" ADD COLUMN IF NOT EXISTS "Categorie" character varying(40) NULL;
            ALTER TABLE "PlanningNotifications" ADD COLUMN IF NOT EXISTS "AuteurNom" character varying(150) NULL;
            ALTER TABLE "PlanningNotifications" ADD COLUMN IF NOT EXISTS "AuteurAuthId" integer NULL;
            CREATE INDEX IF NOT EXISTS "IX_PlanningNotifications_AuthUserId_WeekCode" ON "PlanningNotifications" ("AuthUserId", "WeekCode");
            """,
            ct);
    }

    public static async Task EnsureUserHrProfilesTableAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS user_hr_profiles (
                "UserId" integer NOT NULL PRIMARY KEY,
                "ChefDeProjetId" uuid NULL,
                "SuperviseurId" uuid NULL,
                "ReferentTechniqueId" uuid NULL,
                "DateNaissance" date NULL,
                "VilleNaissance" character varying(200) NULL,
                "Nationalite" character varying(100) NULL,
                "Sexe" character varying(20) NULL,
                "SituationFamiliale" character varying(50) NULL,
                "NombreEnfants" integer NULL,
                "Cin" character varying(50) NULL,
                "Adresse" text NULL,
                "Telephone1" character varying(50) NULL,
                "TelephoneUrgence" character varying(50) NULL,
                "RelationUrgence" character varying(100) NULL,
                "Rib" character varying(34) NULL,
                "ImmatriculationInterne" character varying(50) NULL,
                "ImmatriculationCnss" character varying(50) NULL,
                "DateEntree" date NULL,
                "DateEmbauche" date NULL,
                "DateAnciennete" date NULL,
                "DateSortie" date NULL,
                "DateEvolutionPoste" date NULL,
                "AncienPoste" character varying(200) NULL,
                "AncienService" character varying(200) NULL,
                "NiveauScolaire" character varying(100) NULL,
                "IntitulesEtudes" text NULL,
                "EnFormation" boolean NOT NULL DEFAULT false,
                "DateDebutFormation" date NULL,
                "DateFinFormationPrevue" date NULL,
                "NiveauExpertiseMetier" integer NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            """,
            ct);
    }

    public static async Task EnsureDateDebutFormationColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "DateDebutFormation" date NULL;
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "ResponsablesSupplementaires" text NULL;
            """,
            ct);
    }

    /// <summary>
    /// v51 : raison du dernier échec de génération d'un planning (grille vide jamais muette).
    /// </summary>
    /// <summary>
    /// v125 : planning enregistré sans être envoyé (compte dans le « prévu » du tableau de présence).
    /// À la création de la colonne, les plannings déjà publiés — et les brouillons déjà envoyés une
    /// fois puis corrigés — sont marqués enregistrés : leurs corrections réapparaissent dans le prévu.
    /// </summary>
    public static async Task EnsurePlanningEnregistreAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'WeeklyPlannings' AND column_name = 'EnregistreLe') THEN
                ALTER TABLE "WeeklyPlannings" ADD COLUMN "EnregistreLe" timestamp with time zone NULL;
                -- Publiés, et brouillons déjà envoyés une fois puis corrigés (notifications existantes).
                UPDATE "WeeklyPlannings" w SET "EnregistreLe" = now()
                WHERE w."Status" = 1
                   OR (w."Status" = 0 AND EXISTS (SELECT 1 FROM "PlanningNotifications" n
                                                  WHERE n."WeeklyPlanningId" = w."Id"));
              END IF;
            END $$;
            ALTER TABLE "WeeklyPlannings" ADD COLUMN IF NOT EXISTS "EnregistrePar" integer NULL;
            DO $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                             WHERE table_name = 'WeeklyPlannings' AND column_name = 'EnvoyeLe') THEN
                ALTER TABLE "WeeklyPlannings" ADD COLUMN "EnvoyeLe" timestamp with time zone NULL;
                -- Déjà envoyés une fois (notifications existantes) : date du dernier envoi.
                UPDATE "WeeklyPlannings" w SET "EnvoyeLe" = n.dernier
                FROM (SELECT "WeeklyPlanningId", max("CreatedAt") AS dernier
                      FROM "PlanningNotifications" GROUP BY 1) n
                WHERE n."WeeklyPlanningId" = w."Id";
                -- Plannings validés et déjà envoyés : à jour (pas de « modifications non envoyées »).
                UPDATE "WeeklyPlannings" SET "EnregistreLe" = "EnvoyeLe"
                WHERE "Status" = 1 AND "EnvoyeLe" IS NOT NULL;
              END IF;
            END $$;
            """,
            ct);
    }

    public static async Task EnsurePlanningGenerationErreurAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "WeeklyPlannings" ADD COLUMN IF NOT EXISTS "GenerationErreur" character varying(500) NULL;
            ALTER TABLE "WeeklyPlannings" ADD COLUMN IF NOT EXISTS "GenerationErreurLe" timestamp with time zone NULL;
            """,
            ct);
    }

    /// <summary>
    /// v58 : validation du tableau de paie par les RH. La table garde qui a validé et quand ;
    /// tant qu'une période est validée et non rouverte, elle est verrouillée.
    /// </summary>
    public static async Task EnsurePaieValidationAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PaiePeriodeValidations" (
                "Id" bigserial PRIMARY KEY,
                "PeriodeDu" date NOT NULL,
                "PeriodeAu" date NOT NULL,
                "ValideParUserId" integer NOT NULL,
                "ValideParNom" character varying(160) NOT NULL,
                "ValideLe" timestamp with time zone NOT NULL DEFAULT now(),
                "Commentaire" character varying(500) NULL,
                "RouvertLe" timestamp with time zone NULL,
                "RouvertParUserId" integer NULL,
                "RouvertParNom" character varying(160) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PaiePeriodeValidations_Periode"
                ON "PaiePeriodeValidations" ("PeriodeDu", "PeriodeAu");
            """,
            ct);
    }

    /// <summary>v48 : type de formation (contractuel / non contractuel) et bibliothèque Process Bytel.</summary>
    public static async Task EnsureFormationEtProcessBytelAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "TypeFormation" character varying(32) NULL;

            CREATE TABLE IF NOT EXISTS "ProcessDocuments" (
                "Id" bigserial PRIMARY KEY,
                "Dossier" character varying(80) NOT NULL DEFAULT 'ITs',
                "Titre" character varying(200) NOT NULL,
                "NomFichier" character varying(255) NOT NULL,
                "ContentType" character varying(120) NOT NULL,
                "Taille" bigint NOT NULL,
                "Contenu" bytea NOT NULL,
                "Commentaire" character varying(1000) NULL,
                "PourTous" boolean NOT NULL DEFAULT true,
                "Activites" character varying(600) NOT NULL DEFAULT '',
                "Poles" character varying(2000) NOT NULL DEFAULT '',
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL,
                "CreatedByNom" character varying(120) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_ProcessDocuments_Dossier" ON "ProcessDocuments" ("Dossier");
            """,
            ct);
    }

    public static async Task EnsureNumeroCarteAutoentrepreneurColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "NumeroCarteAutoentrepreneur" character varying(64) NULL;
            """,
            ct);
    }

    public static async Task EnsureEmailPersonnelColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "EmailPersonnel" character varying(256) NULL;
            """,
            ct);
    }

    public static async Task EnsureCongeSourceDemandeIdColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "Conges" ADD COLUMN IF NOT EXISTS "SourceDemandeId" uuid NULL;
            CREATE INDEX IF NOT EXISTS "IX_Conges_SourceDemandeId" ON "Conges" ("SourceDemandeId");
            """,
            ct);
    }

    /// <summary>
    /// Template shifts + consultations + auto-generate settings (idempotent).
    /// </summary>
    public static async Task EnsureShiftTemplateAndValidationSchemaAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "SubServiceShiftConfigs" ADD COLUMN IF NOT EXISTS "IsTemplate" boolean NOT NULL DEFAULT false;

            ALTER TABLE "SubServiceShiftConfigs" ALTER COLUMN "WeekCode" DROP NOT NULL;
            ALTER TABLE "SubServiceShiftConfigs" ALTER COLUMN "WeekStartDate" DROP NOT NULL;

            -- Clone latest week configs into permanent templates (keep original rows as snapshots)
            INSERT INTO "SubServiceShiftConfigs" (
                "SubServiceId", "WeekCode", "WeekStartDate", "IsTemplate",
                "Label", "StartTime", "WorkHours",
                "BreakRangeStart", "BreakRangeEnd", "BreakDurationMinutes",
                "RequiredCount", "Percentage", "MinPresencePercent", "DisplayOrder", "CreatedAt"
            )
            SELECT
                c."SubServiceId", NULL, NULL, true,
                c."Label", c."StartTime", c."WorkHours",
                c."BreakRangeStart", c."BreakRangeEnd", c."BreakDurationMinutes",
                c."RequiredCount", c."Percentage", c."MinPresencePercent", c."DisplayOrder", now()
            FROM "SubServiceShiftConfigs" c
            INNER JOIN (
                SELECT "SubServiceId", MAX("WeekStartDate") AS max_start
                FROM "SubServiceShiftConfigs"
                WHERE "WeekCode" IS NOT NULL
                GROUP BY "SubServiceId"
            ) latest ON latest."SubServiceId" = c."SubServiceId" AND latest.max_start = c."WeekStartDate"
            WHERE COALESCE(c."IsTemplate", false) = false
              AND NOT EXISTS (
                SELECT 1 FROM "SubServiceShiftConfigs" t
                WHERE t."SubServiceId" = c."SubServiceId" AND t."IsTemplate" = true
              );
            DROP INDEX IF EXISTS "IX_SubServiceShiftConfigs_SubServiceId_WeekCode_Label";

            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SubServiceShiftConfigs_Template_SubServiceId_Label"
              ON "SubServiceShiftConfigs" ("SubServiceId", "Label")
              WHERE "IsTemplate" = TRUE;

            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SubServiceShiftConfigs_Snapshot_SubServiceId_WeekCode_Label"
              ON "SubServiceShiftConfigs" ("SubServiceId", "WeekCode", "Label")
              WHERE "IsTemplate" = FALSE AND "WeekCode" IS NOT NULL;

            CREATE TABLE IF NOT EXISTS "PlanningConsultations" (
                "Id" serial PRIMARY KEY,
                "PlanningId" integer NOT NULL,
                "UserId" integer NOT NULL,
                "ConsultedAt" timestamp with time zone NOT NULL DEFAULT now(),
                CONSTRAINT "FK_PlanningConsultations_WeeklyPlannings_PlanningId"
                    FOREIGN KEY ("PlanningId") REFERENCES "WeeklyPlannings" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PlanningConsultations_Users_UserId"
                    FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PlanningConsultations_PlanningId_UserId"
              ON "PlanningConsultations" ("PlanningId", "UserId");

            CREATE TABLE IF NOT EXISTS "PlanningAutoGenerateSettings" (
                "Id" character varying(32) NOT NULL PRIMARY KEY,
                "Enabled" boolean NOT NULL DEFAULT true,
                "DayOfWeek" integer NOT NULL DEFAULT 4,
                "HourLocal" integer NOT NULL DEFAULT 6,
                "MinuteLocal" integer NOT NULL DEFAULT 0,
                "TimeZone" character varying(64) NOT NULL DEFAULT 'Africa/Casablanca',
                "Target" character varying(32) NOT NULL DEFAULT 'NextWeek',
                "LastRunAt" timestamp with time zone NULL,
                "LastRunWeekCode" character varying(16) NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedByUserId" integer NULL
            );

            INSERT INTO "PlanningAutoGenerateSettings" ("Id", "Enabled", "DayOfWeek", "HourLocal", "MinuteLocal", "TimeZone", "Target", "UpdatedAt")
            VALUES ('default', true, 4, 6, 0, 'Africa/Casablanca', 'NextWeek', now())
            ON CONFLICT ("Id") DO NOTHING;
            """,
            ct);
    }

    /// <summary>Colonne ShiftKind sur SubServiceShiftConfigs (idempotent).</summary>
    public static async Task EnsureShiftKindColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "SubServiceShiftConfigs" ADD COLUMN IF NOT EXISTS "ShiftKind" integer NOT NULL DEFAULT 0;
            """,
            ct);
    }

    /// <summary>BreakSlotsJson + IsCriticalCell sur SubServiceShiftConfigs (idempotent).</summary>
    public static async Task EnsureBreakSlotsAndCriticalCellAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "SubServiceShiftConfigs" ADD COLUMN IF NOT EXISTS "BreakSlotsJson" character varying(128) NULL;
            ALTER TABLE "SubServiceShiftConfigs" ADD COLUMN IF NOT EXISTS "IsCriticalCell" boolean NOT NULL DEFAULT false;
            """,
            ct);
    }

    /// <summary>Table PlanningChangeRequests (idempotent) + colonnes workflow switch.</summary>
    public static async Task EnsurePlanningChangeRequestsTableAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PlanningChangeRequests" (
                "Id" serial PRIMARY KEY,
                "WeekCode" character varying(16) NOT NULL,
                "RequesterUserId" integer NOT NULL,
                "CurrentAssignmentId" integer NOT NULL,
                "Reason" character varying(1000) NOT NULL,
                "ProposedSwapUserId" integer NULL,
                "Status" integer NOT NULL DEFAULT 0,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "PartnerRespondedAt" timestamp with time zone NULL,
                "SupervisorProcessedByUserId" integer NULL,
                "ProcessedByUserId" integer NULL,
                "ProcessedAt" timestamp with time zone NULL,
                "RejectionReason" character varying(1000) NULL,
                CONSTRAINT "FK_PlanningChangeRequests_Users_Requester"
                    FOREIGN KEY ("RequesterUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningChangeRequests_ShiftAssignments"
                    FOREIGN KEY ("CurrentAssignmentId") REFERENCES "ShiftAssignments" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PlanningChangeRequests_Users_Proposed"
                    FOREIGN KEY ("ProposedSwapUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL,
                CONSTRAINT "FK_PlanningChangeRequests_Users_Processed"
                    FOREIGN KEY ("ProcessedByUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PlanningChangeRequests_Requester_WeekCode"
              ON "PlanningChangeRequests" ("RequesterUserId", "WeekCode");
            CREATE INDEX IF NOT EXISTS "IX_PlanningChangeRequests_Status_WeekCode"
              ON "PlanningChangeRequests" ("Status", "WeekCode");

            ALTER TABLE "PlanningChangeRequests"
              ADD COLUMN IF NOT EXISTS "PartnerRespondedAt" timestamp with time zone NULL;
            ALTER TABLE "PlanningChangeRequests"
              ADD COLUMN IF NOT EXISTS "SupervisorProcessedByUserId" integer NULL;
            ALTER TABLE "PlanningChangeRequests"
              ADD COLUMN IF NOT EXISTS "ProcessedByUserId" integer NULL;
            ALTER TABLE "PlanningChangeRequests"
              ADD COLUMN IF NOT EXISTS "ProcessedAt" timestamp with time zone NULL;
            """,
            ct);
    }

    public static async Task EnsureEmployeeImportSourceFileColumnsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "EmployeeImportSessions"
              ADD COLUMN IF NOT EXISTS "FileContent" bytea NULL;
            ALTER TABLE "EmployeeImportSessions"
              ADD COLUMN IF NOT EXISTS "ContentType" character varying(128) NULL;
            ALTER TABLE "EmployeeImportJobs"
              ADD COLUMN IF NOT EXISTS "FileContent" bytea NULL;
            ALTER TABLE "EmployeeImportJobs"
              ADD COLUMN IF NOT EXISTS "ContentType" character varying(128) NULL;
            ALTER TABLE "EmployeeImportJobs"
              ADD COLUMN IF NOT EXISTS "ProcessedLignes" integer NOT NULL DEFAULT 0;
            ALTER TABLE "EmployeeImportJobs"
              ADD COLUMN IF NOT EXISTS "Status" character varying(32) NOT NULL DEFAULT 'Completed';
            ALTER TABLE "EmployeeImportJobs"
              ADD COLUMN IF NOT EXISTS "ErrorMessage" text NULL;
            """,
            ct);
    }

    public static async Task EnsureUserHtelColumnsAsync(AppDbContext db, CancellationToken ct = default)
    {
        // Colonnes d'abord, seules : un échec d'index unique ne doit pas rollback l'ALTER
        // (PostgreSQL exécute un batch multi-statements dans une seule transaction).
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "IdTechnicien" integer NULL;
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "HtelCode" character varying(128) NULL;
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "HtelTechnicienName" character varying(256) NULL;
            """,
            ct);

        try
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_IdTechnicien"
                    ON "Users" ("IdTechnicien")
                    WHERE "IdTechnicien" IS NOT NULL;
                """,
                ct);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Index unique Users.IdTechnicien ignoré: {ex.Message}");
        }
    }

    /// <summary>Colonne Users.SaturdayWorkMode (null = défaut Niveau).</summary>
    public static async Task EnsureUserSaturdayWorkModeColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "SaturdayWorkMode" integer NULL;
            """,
            ct);
    }

    /// <summary>Colonnes cas particulier (exclusion pauses extrêmes +3h/+5h).</summary>
    public static async Task EnsureUserSpecialCaseColumnsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "IsSpecialCase" boolean NOT NULL DEFAULT false;
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "SpecialCaseDescription" character varying(500) NULL;
            """,
            ct);
    }

    /// <summary>Ticket formation plateau (jamais Opening/Closing).</summary>
    public static async Task EnsureUserPlateauTrainingColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "IsPlateauTraining" boolean NOT NULL DEFAULT false;
            """,
            ct);
    }

    /// <summary>Table PlanningExceptionalRequests (idempotent).</summary>
    public static async Task EnsurePlanningExceptionalRequestsTableAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PlanningExceptionalRequests" (
                "Id" serial PRIMARY KEY,
                "WeekCode" character varying(16) NOT NULL,
                "RequestedDate" date NOT NULL,
                "RequesterUserId" integer NOT NULL,
                "SubServiceId" integer NOT NULL,
                "RequestedShiftTemplateId" integer NOT NULL,
                "Reason" character varying(1000) NOT NULL,
                "Status" integer NOT NULL DEFAULT 0,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "JustificationRequired" boolean NOT NULL DEFAULT false,
                "JustificationFileName" character varying(260) NULL,
                "JustificationContentType" character varying(128) NULL,
                "JustificationContent" bytea NULL,
                "SupervisorProcessedByUserId" integer NULL,
                "SupervisorProcessedAt" timestamp with time zone NULL,
                "RhProcessedByUserId" integer NULL,
                "RhProcessedAt" timestamp with time zone NULL,
                "ProcessedByUserId" integer NULL,
                "ProcessedAt" timestamp with time zone NULL,
                "RejectionReason" character varying(1000) NULL,
                CONSTRAINT "FK_PlanningExceptionalRequests_Users_Requester"
                    FOREIGN KEY ("RequesterUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningExceptionalRequests_SubServices"
                    FOREIGN KEY ("SubServiceId") REFERENCES "SubServices" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningExceptionalRequests_ShiftTemplate"
                    FOREIGN KEY ("RequestedShiftTemplateId") REFERENCES "SubServiceShiftConfigs" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningExceptionalRequests_Users_Supervisor"
                    FOREIGN KEY ("SupervisorProcessedByUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL,
                CONSTRAINT "FK_PlanningExceptionalRequests_Users_Rh"
                    FOREIGN KEY ("RhProcessedByUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL,
                CONSTRAINT "FK_PlanningExceptionalRequests_Users_Processed"
                    FOREIGN KEY ("ProcessedByUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PlanningExceptionalRequests_Week_Sub_Status"
              ON "PlanningExceptionalRequests" ("WeekCode", "SubServiceId", "Status");
            CREATE INDEX IF NOT EXISTS "IX_PlanningExceptionalRequests_Requester_Created"
              ON "PlanningExceptionalRequests" ("RequesterUserId", "CreatedAt");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PlanningExceptionalRequests_Active_User_Date"
              ON "PlanningExceptionalRequests" ("RequesterUserId", "RequestedDate")
              WHERE "Status" IN (0, 1, 2);

            ALTER TABLE "PlanningExceptionalRequests"
              ADD COLUMN IF NOT EXISTS "ProcessedByUserId" integer NULL;
            ALTER TABLE "PlanningExceptionalRequests"
              ADD COLUMN IF NOT EXISTS "ProcessedAt" timestamp with time zone NULL;
            """,
            ct);

        // Séparé : si le changement de FK échoue, le DROP NOT NULL doit quand même rester.
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PlanningExceptionalRequests"
              ALTER COLUMN "RequestedShiftTemplateId" DROP NOT NULL;
            """,
            ct);

        await db.Database.ExecuteSqlRawAsync(
            """
            DO $$ BEGIN
              IF EXISTS (
                SELECT 1 FROM pg_constraint
                WHERE conname = 'FK_PlanningExceptionalRequests_ShiftTemplate'
              ) THEN
                ALTER TABLE "PlanningExceptionalRequests"
                  DROP CONSTRAINT "FK_PlanningExceptionalRequests_ShiftTemplate";
              END IF;
              IF EXISTS (
                SELECT 1 FROM pg_constraint
                WHERE conname = 'FK_PlanningExceptionalRequests_SubServiceShiftConfigs_RequestedShiftTemplateId'
              ) THEN
                ALTER TABLE "PlanningExceptionalRequests"
                  DROP CONSTRAINT "FK_PlanningExceptionalRequests_SubServiceShiftConfigs_RequestedShiftTemplateId";
              END IF;
            END $$;
            """,
            ct);

        await db.Database.ExecuteSqlRawAsync(
            """
            DO $$ BEGIN
              IF NOT EXISTS (
                SELECT 1 FROM pg_constraint
                WHERE conname = 'FK_PlanningExceptionalRequests_ShiftTemplate'
              ) THEN
                ALTER TABLE "PlanningExceptionalRequests"
                  ADD CONSTRAINT "FK_PlanningExceptionalRequests_ShiftTemplate"
                  FOREIGN KEY ("RequestedShiftTemplateId") REFERENCES "SubServiceShiftConfigs" ("Id")
                  ON DELETE SET NULL;
              END IF;
            END $$;
            """,
            ct);
    }

    /// <summary>v219 — Horaires fixes choisis par agent dans « Configuration des shifts ». Table créée vide.</summary>
    public static async Task EnsureAgentsHorairesFixesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "AgentsHorairesFixes" (
                "UserId" integer PRIMARY KEY REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "SubServiceId" integer NOT NULL REFERENCES "SubServices" ("Id") ON DELETE CASCADE,
                "HeureDebut" time without time zone NOT NULL,
                "HeureFin" time without time zone NOT NULL,
                "SamediDebut" time without time zone NULL,
                "SamediFin" time without time zone NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_AgentsHorairesFixes_SubServiceId" ON "AgentsHorairesFixes" ("SubServiceId");
            """,
            ct);
    }

    /// <summary>
    /// v218 — Heure et nom de l'horaire demandé, notés sur la demande. Les demandes existantes reprennent ceux de leur
    /// horaire actuel ; celles dont l'horaire a déjà été retiré restent vides (heure inconnue, rien n'est inventé).
    /// </summary>
    public static async Task EnsureDemandeExceptionnelleHoraireAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PlanningExceptionalRequests" ADD COLUMN IF NOT EXISTS "HeureDemandee" time without time zone NULL;
            ALTER TABLE "PlanningExceptionalRequests" ADD COLUMN IF NOT EXISTS "LibelleDemande" character varying(200) NULL;
            UPDATE "PlanningExceptionalRequests" r
              SET "HeureDemandee" = c."StartTime", "LibelleDemande" = left(c."Label", 200)
              FROM "SubServiceShiftConfigs" c
              WHERE c."Id" = r."RequestedShiftTemplateId" AND r."HeureDemandee" IS NULL;
            """,
            ct);
    }

    /// <summary>Colonne ShiftAssignments.IsExceptionalRequest (tag DE sur la grille).</summary>
    public static async Task EnsureShiftAssignmentExceptionalFlagAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "ShiftAssignments"
              ADD COLUMN IF NOT EXISTS "IsExceptionalRequest" boolean NOT NULL DEFAULT false;
            """,
            ct);
    }

    /// <summary>Tables renfort samedi + flag IsReinforcement (idempotent).</summary>
    public static async Task EnsurePlanningReinforcementRequestsTableAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PlanningReinforcementRequests" (
                "Id" serial PRIMARY KEY,
                "WeekCode" character varying(16) NOT NULL,
                "SaturdayDate" date NOT NULL,
                "SubServiceId" integer NOT NULL,
                "SlotsNeeded" integer NOT NULL DEFAULT 1,
                "Reason" character varying(1000) NOT NULL,
                "Status" integer NOT NULL DEFAULT 0,
                "CreatedByUserId" integer NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT NOW(),
                "ClosedAt" timestamp with time zone NULL,
                "WeeklyPlanningId" integer NULL,
                CONSTRAINT "FK_PlanningReinforcementRequests_SubServices"
                  FOREIGN KEY ("SubServiceId") REFERENCES "SubServices" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningReinforcementRequests_Users_CreatedBy"
                  FOREIGN KEY ("CreatedByUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningReinforcementRequests_WeeklyPlannings"
                  FOREIGN KEY ("WeeklyPlanningId") REFERENCES "WeeklyPlannings" ("Id") ON DELETE SET NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PlanningReinforcementRequests_Sub_Sat_Status"
              ON "PlanningReinforcementRequests" ("SubServiceId", "SaturdayDate", "Status");
            CREATE INDEX IF NOT EXISTS "IX_PlanningReinforcementRequests_Week_Sub"
              ON "PlanningReinforcementRequests" ("WeekCode", "SubServiceId");

            CREATE TABLE IF NOT EXISTS "PlanningReinforcementVolunteers" (
                "Id" serial PRIMARY KEY,
                "RequestId" integer NOT NULL,
                "UserId" integer NOT NULL,
                "Status" integer NOT NULL DEFAULT 0,
                "RespondedAt" timestamp with time zone NULL,
                "SelectedAt" timestamp with time zone NULL,
                "SelectedShiftConfigId" integer NULL,
                CONSTRAINT "FK_PlanningReinforcementVolunteers_Request"
                  FOREIGN KEY ("RequestId") REFERENCES "PlanningReinforcementRequests" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PlanningReinforcementVolunteers_Users"
                  FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PlanningReinforcementVolunteers_ShiftConfig"
                  FOREIGN KEY ("SelectedShiftConfigId") REFERENCES "SubServiceShiftConfigs" ("Id") ON DELETE SET NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PlanningReinforcementVolunteers_Request_User"
              ON "PlanningReinforcementVolunteers" ("RequestId", "UserId");

            ALTER TABLE "ShiftAssignments"
              ADD COLUMN IF NOT EXISTS "IsReinforcement" boolean NOT NULL DEFAULT false;

            ALTER TABLE "PlanningReinforcementRequests"
              ADD COLUMN IF NOT EXISTS "SelectedByUserId" integer NULL;
            ALTER TABLE "PlanningReinforcementRequests"
              ADD COLUMN IF NOT EXISTS "ClosedByUserId" integer NULL;
            ALTER TABLE "PlanningReinforcementRequests"
              ADD COLUMN IF NOT EXISTS "CancelledByUserId" integer NULL;
            """,
            ct);
    }

    /// <summary>Colonnes anti-doublon rappels demandes pending (idempotent).</summary>
    public static async Task EnsurePendingRequestReminderColumnsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "LastPendingJ1ReminderDate" date NULL;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "LastValidationReminderWeekCode" character varying(16) NULL;
            """,
            ct);
    }

    /// <summary>Email expéditeur admin (From + nom affiché) et connexion SMTP admin.</summary>
    public static async Task EnsurePlanningSenderFromColumnsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SenderFromEmail" character varying(256) NULL;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SenderDisplayName" character varying(128) NULL;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SmtpHost" character varying(256) NULL;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SmtpPort" integer NOT NULL DEFAULT 587;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SmtpUser" character varying(256) NULL;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SmtpPassword" character varying(512) NULL;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "SmtpEnableSsl" boolean NOT NULL DEFAULT TRUE;
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "MailSendMode" character varying(16) NOT NULL DEFAULT 'Smtp';
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "MailApiProvider" character varying(32) NOT NULL DEFAULT 'Brevo';
            ALTER TABLE "PlanningAutoGenerateSettings"
              ADD COLUMN IF NOT EXISTS "MailApiKey" character varying(512) NULL;
            """,
            ct);
    }

    /// <summary>
    /// Multi-modes de shifts : profils, flag cellule, FK mode, matrices hebdomadaires.
    /// Idempotent. Convertit le template existant en « Mode par défaut » si multi-mode activé plus tard.
    /// </summary>
    public static async Task EnsureShiftModeProfilesSchemaAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "SubServices"
              ADD COLUMN IF NOT EXISTS "MultiShiftModesEnabled" boolean NOT NULL DEFAULT false;

            CREATE TABLE IF NOT EXISTS "ShiftModeProfiles" (
                "Id" serial PRIMARY KEY,
                "SubServiceId" integer NOT NULL,
                "Title" character varying(100) NOT NULL,
                "DisplayOrder" integer NOT NULL DEFAULT 0,
                "IsDefault" boolean NOT NULL DEFAULT false,
                "IsActive" boolean NOT NULL DEFAULT true,
                "MinPresencePercent" integer NOT NULL DEFAULT 70,
                "IsCriticalCell" boolean NOT NULL DEFAULT false,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAt" timestamp with time zone NULL,
                "ArchivedAt" timestamp with time zone NULL,
                CONSTRAINT "FK_ShiftModeProfiles_SubServices"
                    FOREIGN KEY ("SubServiceId") REFERENCES "SubServices" ("Id") ON DELETE CASCADE
            );
            ALTER TABLE "ShiftModeProfiles"
              ADD COLUMN IF NOT EXISTS "IsCriticalCell" boolean NOT NULL DEFAULT false;
            CREATE INDEX IF NOT EXISTS "IX_ShiftModeProfiles_SubServiceId_Title"
              ON "ShiftModeProfiles" ("SubServiceId", "Title");

            ALTER TABLE "SubServiceShiftConfigs"
              ADD COLUMN IF NOT EXISTS "ShiftModeProfileId" integer NULL;
            DO $$ BEGIN
              IF NOT EXISTS (
                SELECT 1 FROM pg_constraint WHERE conname = 'FK_SubServiceShiftConfigs_ShiftModeProfiles'
              ) THEN
                ALTER TABLE "SubServiceShiftConfigs"
                  ADD CONSTRAINT "FK_SubServiceShiftConfigs_ShiftModeProfiles"
                  FOREIGN KEY ("ShiftModeProfileId") REFERENCES "ShiftModeProfiles" ("Id")
                  ON DELETE SET NULL;
              END IF;
            END $$;

            DROP INDEX IF EXISTS "IX_SubServiceShiftConfigs_Template_SubServiceId_Label";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SubServiceShiftConfigs_Template_SubService_Mode_Label"
              ON "SubServiceShiftConfigs" ("SubServiceId", "ShiftModeProfileId", "Label")
              WHERE "IsTemplate" = TRUE;

            DROP INDEX IF EXISTS "IX_SubServiceShiftConfigs_Snapshot_SubServiceId_WeekCode_Label";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SubServiceShiftConfigs_Snapshot_SubService_Week_Mode_Label"
              ON "SubServiceShiftConfigs" ("SubServiceId", "WeekCode", "ShiftModeProfileId", "Label")
              WHERE "IsTemplate" = FALSE AND "WeekCode" IS NOT NULL;

            CREATE TABLE IF NOT EXISTS "WeeklyCellShiftModePlans" (
                "Id" serial PRIMARY KEY,
                "SubServiceId" integer NOT NULL,
                "WeekCode" character varying(16) NOT NULL,
                "WeekStartDate" date NOT NULL,
                "IsValidated" boolean NOT NULL DEFAULT false,
                "ValidatedAt" timestamp with time zone NULL,
                "ValidatedByUserId" integer NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAt" timestamp with time zone NULL,
                CONSTRAINT "FK_WeeklyCellShiftModePlans_SubServices"
                    FOREIGN KEY ("SubServiceId") REFERENCES "SubServices" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_WeeklyCellShiftModePlans_Users"
                    FOREIGN KEY ("ValidatedByUserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_WeeklyCellShiftModePlans_SubService_Week"
              ON "WeeklyCellShiftModePlans" ("SubServiceId", "WeekCode");

            CREATE TABLE IF NOT EXISTS "WeeklyEmployeeShiftModes" (
                "Id" serial PRIMARY KEY,
                "WeeklyCellShiftModePlanId" integer NOT NULL,
                "UserId" integer NOT NULL,
                "ShiftModeProfileId" integer NOT NULL,
                CONSTRAINT "FK_WeeklyEmployeeShiftModes_Plan"
                    FOREIGN KEY ("WeeklyCellShiftModePlanId") REFERENCES "WeeklyCellShiftModePlans" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_WeeklyEmployeeShiftModes_Users"
                    FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_WeeklyEmployeeShiftModes_Profiles"
                    FOREIGN KEY ("ShiftModeProfileId") REFERENCES "ShiftModeProfiles" ("Id") ON DELETE RESTRICT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_WeeklyEmployeeShiftModes_Plan_User"
              ON "WeeklyEmployeeShiftModes" ("WeeklyCellShiftModePlanId", "UserId");

            ALTER TABLE "ShiftAssignments"
              ADD COLUMN IF NOT EXISTS "ShiftModeProfileId" integer NULL;
            ALTER TABLE "ShiftAssignments"
              ADD COLUMN IF NOT EXISTS "IsModeOverride" boolean NOT NULL DEFAULT false;
            DO $$ BEGIN
              IF NOT EXISTS (
                SELECT 1 FROM pg_constraint WHERE conname = 'FK_ShiftAssignments_ShiftModeProfiles'
              ) THEN
                ALTER TABLE "ShiftAssignments"
                  ADD CONSTRAINT "FK_ShiftAssignments_ShiftModeProfiles"
                  FOREIGN KEY ("ShiftModeProfileId") REFERENCES "ShiftModeProfiles" ("Id")
                  ON DELETE SET NULL;
              END IF;
            END $$;
            """,
            ct);
    }

    public static async Task EnsureMediaAndTicketCommentsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "MediaAssets" (
                "Id" serial PRIMARY KEY,
                "OwnerType" integer NOT NULL DEFAULT 0,
                "OwnerId" integer NULL,
                "Kind" integer NOT NULL DEFAULT 0,
                "FileName" character varying(260) NOT NULL,
                "ContentType" character varying(128) NOT NULL DEFAULT 'application/octet-stream',
                "StoragePath" character varying(512) NOT NULL,
                "SizeBytes" bigint NOT NULL DEFAULT 0,
                "SortOrder" integer NOT NULL DEFAULT 0,
                "UploadedByUserId" character varying(128) NOT NULL DEFAULT '',
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            CREATE INDEX IF NOT EXISTS "IX_MediaAssets_OwnerType_OwnerId"
              ON "MediaAssets" ("OwnerType", "OwnerId");

            CREATE TABLE IF NOT EXISTS "TicketComments" (
                "Id" serial PRIMARY KEY,
                "OwnerType" integer NOT NULL,
                "OwnerId" integer NOT NULL,
                "AuthorId" character varying(128) NOT NULL,
                "AuthorNom" character varying(200) NOT NULL DEFAULT '',
                "Text" character varying(4000) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            CREATE INDEX IF NOT EXISTS "IX_TicketComments_OwnerType_OwnerId"
              ON "TicketComments" ("OwnerType", "OwnerId");

            ALTER TABLE "NewsletterCampaigns"
              ADD COLUMN IF NOT EXISTS "RecipientUserIdsJson" text NULL;
            """,
            ct);
    }

    /// <summary>
    /// Nœuds d'organisation supprimés dans l'Organisation RH : masqués des listes Planning,
    /// conservés avec leurs plannings pour l'historique (colonnes additives, défaut = visible).
    /// </summary>
    public static async Task EnsureOrgMirrorArchiveColumnsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "Floors" ADD COLUMN IF NOT EXISTS "IsArchived" boolean NOT NULL DEFAULT false;
            ALTER TABLE "Services" ADD COLUMN IF NOT EXISTS "IsArchived" boolean NOT NULL DEFAULT false;
            ALTER TABLE "SubServices" ADD COLUMN IF NOT EXISTS "IsArchived" boolean NOT NULL DEFAULT false;
            """,
            ct);
    }

    /// <summary>Espace Aide : guides de l'application et suivi « consulté » (tables additives).</summary>
    public static async Task EnsureAppGuidesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "AppGuides" (
                "Id" serial PRIMARY KEY,
                "Title" character varying(200) NOT NULL,
                "Description" character varying(2000) NULL,
                "Kind" integer NOT NULL DEFAULT 0,
                "MediaAssetId" integer NULL,
                "ExternalUrl" character varying(1000) NULL,
                "TargetRoles" character varying(1000) NOT NULL DEFAULT '',
                "SortOrder" integer NOT NULL DEFAULT 0,
                "IsActive" boolean NOT NULL DEFAULT true,
                "CreatedBy" character varying(128) NOT NULL DEFAULT '',
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAt" timestamp with time zone NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_AppGuides_IsActive_SortOrder"
              ON "AppGuides" ("IsActive", "SortOrder");

            CREATE TABLE IF NOT EXISTS "AppGuideViews" (
                "Id" serial PRIMARY KEY,
                "GuideId" integer NOT NULL,
                "UserKey" character varying(128) NOT NULL,
                "ViewedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppGuideViews_GuideId_UserKey"
              ON "AppGuideViews" ("GuideId", "UserKey");
            """,
            ct);
    }

    /// <summary>File d'envoi des e-mails, préférences utilisateur et curseur des notifications.</summary>
    public static async Task EnsureNotificationEmailTablesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "EmailOutboxMessages" (
                "Id" bigserial PRIMARY KEY,
                "ToEmail" character varying(320) NOT NULL,
                "RecipientUserId" integer NULL,
                "Category" character varying(40) NOT NULL,
                "Subject" character varying(300) NOT NULL,
                "HtmlBody" text NOT NULL,
                "DedupKey" character varying(200) NULL,
                "Status" integer NOT NULL DEFAULT 0,
                "Attempts" integer NOT NULL DEFAULT 0,
                "NextAttemptAt" timestamp with time zone NOT NULL DEFAULT now(),
                "LastError" character varying(1000) NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "SentAt" timestamp with time zone NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_EmailOutboxMessages_Status_NextAttemptAt"
              ON "EmailOutboxMessages" ("Status", "NextAttemptAt");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_EmailOutboxMessages_DedupKey"
              ON "EmailOutboxMessages" ("DedupKey") WHERE "DedupKey" IS NOT NULL;

            CREATE TABLE IF NOT EXISTS "NotificationEmailPreferences" (
                "UserId" integer PRIMARY KEY,
                "EmailEnabled" boolean NOT NULL DEFAULT true,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS "NotificationEmailCursors" (
                "Id" character varying(32) PRIMARY KEY,
                "LastPlanningNotificationId" integer NOT NULL DEFAULT 0,
                "LastContractNotificationId" integer NOT NULL DEFAULT 0,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            """,
            ct);
    }

    /// <summary>
    /// Pointages ZKBio Time (lecture seule) : pointages bruts sans doublon, correspondances
    /// ID pointeuse → collaborateur, état de la synchronisation.
    /// </summary>
    public static async Task EnsurePointageTablesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PointagesBruts" (
                "Id" bigint PRIMARY KEY,
                "EmpCode" character varying(32) NOT NULL,
                "PunchTime" timestamp without time zone NOT NULL,
                "UploadTime" timestamp without time zone NULL,
                "TerminalSn" character varying(64) NULL,
                "TerminalAlias" character varying(128) NULL,
                "VerifyType" integer NULL,
                "NomBioTime" character varying(200) NULL,
                "ReceivedAt" timestamp with time zone NOT NULL DEFAULT now()
            );
            CREATE INDEX IF NOT EXISTS "IX_PointagesBruts_EmpCode_PunchTime"
              ON "PointagesBruts" ("EmpCode", "PunchTime");
            CREATE INDEX IF NOT EXISTS "IX_PointagesBruts_PunchTime"
              ON "PointagesBruts" ("PunchTime");

            CREATE TABLE IF NOT EXISTS "PointageCorrespondances" (
                "EmpCode" character varying(32) PRIMARY KEY,
                "UserId" integer NULL REFERENCES "Users" ("Id") ON DELETE SET NULL,
                "Statut" character varying(16) NOT NULL DEFAULT 'AValider',
                "NomBioTime" character varying(200) NULL,
                "DepartementBioTime" character varying(200) NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PointageCorrespondances_UserId"
              ON "PointageCorrespondances" ("UserId");
            CREATE INDEX IF NOT EXISTS "IX_PointageCorrespondances_Statut"
              ON "PointageCorrespondances" ("Statut");

            CREATE TABLE IF NOT EXISTS "PointageSyncStates" (
                "Id" character varying(32) PRIMARY KEY,
                "DerniereSynchro" timestamp with time zone NULL,
                "DerniereRelectureComplete" timestamp with time zone NULL,
                "DerniereSynchroCollaborateurs" timestamp with time zone NULL,
                "DerniersPointagesRecus" integer NOT NULL DEFAULT 0,
                "DerniereErreur" character varying(1000) NULL,
                "DerniereErreurAt" timestamp with time zone NULL
            );
            """,
            ct);
    }

    /// <summary>
    /// Régimes horaires (v11) : trois tables nouvelles, aucune donnée existante touchée.
    /// Le régime « 8 h 40 / 7 h 40 » de l'Excel est créé sans affectation : l'Admin choisit
    /// ensuite les pôles, cellules ou collaborateurs concernés.
    /// </summary>
    public static async Task EnsureRegimesHorairesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "RegimesHoraires" (
                "Id" serial PRIMARY KEY,
                "Nom" character varying(100) NOT NULL,
                "PauseAutoriseeMinutes" integer NOT NULL DEFAULT 80,
                "AccesCalculSortie" boolean NOT NULL DEFAULT true,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_RegimesHoraires_Nom" ON "RegimesHoraires" ("Nom");

            CREATE TABLE IF NOT EXISTS "RegimeHoraireJours" (
                "Id" serial PRIMARY KEY,
                "RegimeHoraireId" integer NOT NULL REFERENCES "RegimesHoraires" ("Id") ON DELETE CASCADE,
                "JourSemaine" integer NOT NULL CHECK ("JourSemaine" BETWEEN 1 AND 7),
                "Arrivee" time without time zone NOT NULL,
                "ProductionMinutes" integer NOT NULL CHECK ("ProductionMinutes" > 0)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_RegimeHoraireJours_RegimeHoraireId_JourSemaine"
              ON "RegimeHoraireJours" ("RegimeHoraireId", "JourSemaine");

            CREATE TABLE IF NOT EXISTS "RegimeHoraireAffectations" (
                "Id" serial PRIMARY KEY,
                "RegimeHoraireId" integer NOT NULL REFERENCES "RegimesHoraires" ("Id") ON DELETE RESTRICT,
                "Cible" character varying(16) NOT NULL,
                "CibleId" integer NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_RegimeHoraireAffectations_Cible_CibleId"
              ON "RegimeHoraireAffectations" ("Cible", "CibleId");
            CREATE INDEX IF NOT EXISTS "IX_RegimeHoraireAffectations_RegimeHoraireId"
              ON "RegimeHoraireAffectations" ("RegimeHoraireId");

            INSERT INTO "RegimesHoraires" ("Nom", "PauseAutoriseeMinutes", "AccesCalculSortie")
            SELECT 'Standard 8h40 / vendredi 7h40', 80, true
            WHERE NOT EXISTS (SELECT 1 FROM "RegimesHoraires");

            INSERT INTO "RegimeHoraireJours" ("RegimeHoraireId", "JourSemaine", "Arrivee", "ProductionMinutes")
            SELECT r."Id", j.jour, time '08:00', CASE WHEN j.jour = 5 THEN 460 ELSE 520 END
            FROM "RegimesHoraires" r
            CROSS JOIN (VALUES (1), (2), (3), (4), (5)) AS j(jour)
            WHERE r."Nom" = 'Standard 8h40 / vendredi 7h40'
              AND NOT EXISTS (SELECT 1 FROM "RegimeHoraireJours" x WHERE x."RegimeHoraireId" = r."Id");
            """,
            ct);
    }

    /// <summary>Accès « Heure de sortie » compte par compte (v11.4) : table nouvelle, vide au départ.</summary>
    public static async Task EnsureHeureSortieAccesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "HeureSortieAcces" (
                "UserId" integer PRIMARY KEY REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "GrantedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "GrantedBy" integer NULL
            );
            ALTER TABLE "HeureSortieAcces" ADD COLUMN IF NOT EXISTS "ChoixProduction" varchar(16) NULL;
            ALTER TABLE "HeureSortieAcces" ADD COLUMN IF NOT EXISTS "ChoixModifieLe" timestamp with time zone NULL;

            -- v43 : horaire de base (08h40 + une journée à 07h40 par semaine, ou 07h40 tous les jours).
            -- Reprise : 07h40 pour ceux dont le dernier choix était 07h40, sinon 08h40.
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                               WHERE table_name = 'HeureSortieAcces' AND column_name = 'ProductionBase') THEN
                    ALTER TABLE "HeureSortieAcces" ADD COLUMN "ProductionBase" varchar(4) NOT NULL DEFAULT '0840';
                    UPDATE "HeureSortieAcces" SET "ProductionBase" = '0740' WHERE "ChoixProduction" = '0740';
                END IF;
            END $$;

            -- v42 : choix de production jour par jour (solde des heures) ; reprise du dernier choix connu.
            CREATE TABLE IF NOT EXISTS "HeureSortieChoixJours" (
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Jour" date NOT NULL,
                "Choix" varchar(4) NOT NULL,
                "ModifieLe" timestamp with time zone NOT NULL DEFAULT now(),
                PRIMARY KEY ("UserId", "Jour")
            );
            INSERT INTO "HeureSortieChoixJours" ("UserId", "Jour", "Choix", "ModifieLe")
            SELECT a."UserId", (a."ChoixModifieLe" AT TIME ZONE 'Africa/Casablanca')::date, a."ChoixProduction", a."ChoixModifieLe"
            FROM "HeureSortieAcces" a
            WHERE a."ChoixProduction" IN ('0740', '0840') AND a."ChoixModifieLe" IS NOT NULL
            ON CONFLICT ("UserId", "Jour") DO NOTHING;
            """,
            ct);
    }

    /// <summary>Planning IT (v12) : deux tables nouvelles, vides au départ.</summary>
    public static async Task EnsurePlanningItAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PlanningItHoraires" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Jour" date NOT NULL,
                "Statut" character varying(16) NOT NULL DEFAULT 'Travail',
                "Arrivee" time without time zone NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PlanningItHoraires_UserId_Jour" ON "PlanningItHoraires" ("UserId", "Jour");
            CREATE INDEX IF NOT EXISTS "IX_PlanningItHoraires_Jour" ON "PlanningItHoraires" ("Jour");

            CREATE TABLE IF NOT EXISTS "PlanningItCommentaires" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Semaine" date NOT NULL,
                "Texte" character varying(500) NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PlanningItCommentaires_UserId_Semaine" ON "PlanningItCommentaires" ("UserId", "Semaine");
            """,
            ct);
    }

    /// <summary>
    /// v100 — Planning de l'encadrement (un par pôle) : quatre tables nouvelles, vides au départ.
    /// Aucune table existante n'est modifiée.
    /// </summary>
    public static async Task EnsurePlanningEncadrementAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "EncadrementHoraires" (
                "Id" serial PRIMARY KEY,
                "FloorId" integer NOT NULL REFERENCES "Floors" ("Id") ON DELETE CASCADE,
                "Libelle" character varying(60) NOT NULL,
                "Debut" time without time zone NOT NULL,
                "Fin" time without time zone NOT NULL,
                "MinSemaine" integer NOT NULL DEFAULT 0,
                "MinSamedi" integer NOT NULL DEFAULT 0,
                "Ordre" integer NOT NULL DEFAULT 0,
                "Actif" boolean NOT NULL DEFAULT true
            );
            CREATE INDEX IF NOT EXISTS "IX_EncadrementHoraires_FloorId" ON "EncadrementHoraires" ("FloorId");

            CREATE TABLE IF NOT EXISTS "EncadrementMembres" (
                "FloorId" integer NOT NULL REFERENCES "Floors" ("Id") ON DELETE CASCADE,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "GroupeSamedi" integer NOT NULL DEFAULT 1,
                "AjouteLe" timestamp with time zone NOT NULL DEFAULT now(),
                "AjoutePar" integer NULL,
                PRIMARY KEY ("FloorId", "UserId")
            );

            CREATE TABLE IF NOT EXISTS "EncadrementPlannings" (
                "Id" serial PRIMARY KEY,
                "FloorId" integer NOT NULL REFERENCES "Floors" ("Id") ON DELETE CASCADE,
                "Lundi" date NOT NULL,
                "Statut" character varying(16) NOT NULL DEFAULT 'Brouillon',
                "GenereLe" timestamp with time zone NULL,
                "GenerePar" integer NULL,
                "PublieLe" timestamp with time zone NULL,
                "PubliePar" integer NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_EncadrementPlannings_FloorId_Lundi" ON "EncadrementPlannings" ("FloorId", "Lundi");

            CREATE TABLE IF NOT EXISTS "EncadrementAffectations" (
                "Id" bigserial PRIMARY KEY,
                "PlanningId" integer NOT NULL REFERENCES "EncadrementPlannings" ("Id") ON DELETE CASCADE,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Jour" date NOT NULL,
                "HoraireId" integer NULL REFERENCES "EncadrementHoraires" ("Id") ON DELETE SET NULL,
                "Statut" character varying(16) NOT NULL DEFAULT 'Travail',
                "Manuel" boolean NOT NULL DEFAULT false,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_EncadrementAffectations_PlanningId_UserId_Jour" ON "EncadrementAffectations" ("PlanningId", "UserId", "Jour");
            CREATE INDEX IF NOT EXISTS "IX_EncadrementAffectations_UserId_Jour" ON "EncadrementAffectations" ("UserId", "Jour");
            -- v101 : heures saisies à la main dans une case (horaire ajusté ou horaire libre).
            ALTER TABLE "EncadrementAffectations" ADD COLUMN IF NOT EXISTS "Debut" time NULL;
            ALTER TABLE "EncadrementAffectations" ADD COLUMN IF NOT EXISTS "Fin" time NULL;
            """,
            ct);
    }

    /// <summary>
    /// v102 — Planning managérial commun (pôle n° 0, voir PlanningEncadrementService.Commun) :
    /// <list type="number">
    /// <item>les liens « pôle » des trois tables vers Floors sont retirés (le n° 0 n'est pas un pôle) ;
    /// les lignes existantes ne changent pas ;</item>
    /// <item>première fois seulement (rien encore sous le n° 0) : les membres déjà saisis par pôle sont
    /// repris dans le planning commun (une ligne par personne, son premier groupe du samedi), et les
    /// horaires actifs du pôle qui en a le plus sont recopiés comme horaires communs.</item>
    /// </list>
    /// Les anciens plannings par pôle restent en base, inutilisés.
    /// </summary>
    public static async Task EnsurePlanningManagerialCommunAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            DO $$
            DECLARE c record;
            BEGIN
              FOR c IN
                SELECT con.conname, rel.relname
                FROM pg_constraint con
                JOIN pg_class rel ON rel.oid = con.conrelid
                WHERE con.contype = 'f'
                  AND con.confrelid = '"Floors"'::regclass
                  AND rel.relname IN ('EncadrementHoraires', 'EncadrementMembres', 'EncadrementPlannings')
              LOOP
                EXECUTE format('ALTER TABLE %I DROP CONSTRAINT %I', c.relname, c.conname);
              END LOOP;
            END $$;

            INSERT INTO "EncadrementMembres" ("FloorId", "UserId", "GroupeSamedi", "AjouteLe", "AjoutePar")
            SELECT 0, m."UserId", (array_agg(m."GroupeSamedi" ORDER BY m."AjouteLe", m."FloorId"))[1], now(), NULL
            FROM "EncadrementMembres" m
            WHERE m."FloorId" <> 0
              AND NOT EXISTS (SELECT 1 FROM "EncadrementMembres" x WHERE x."FloorId" = 0)
            GROUP BY m."UserId";

            INSERT INTO "EncadrementHoraires" ("FloorId", "Libelle", "Debut", "Fin", "MinSemaine", "MinSamedi", "Ordre", "Actif")
            SELECT 0, h."Libelle", h."Debut", h."Fin", h."MinSemaine", h."MinSamedi", h."Ordre", true
            FROM "EncadrementHoraires" h
            WHERE h."Actif"
              AND NOT EXISTS (SELECT 1 FROM "EncadrementHoraires" x WHERE x."FloorId" = 0)
              AND h."FloorId" = (
                SELECT y."FloorId" FROM "EncadrementHoraires" y
                WHERE y."Actif" AND y."FloorId" <> 0
                GROUP BY y."FloorId" ORDER BY count(*) DESC, y."FloorId" LIMIT 1)
            ORDER BY h."Ordre", h."Id";
            """,
            ct);
    }

    /// <summary>
    /// v116 — Planning managérial par catégorie :
    /// <list type="number">
    /// <item>« Horaire fixe » d'un membre (superviseurs) et table des responsables des plannings
    /// Formation / Qualité (colonne et table nouvelles) ;</item>
    /// <item>une seule fois (marqueur « v116-formation-qualite ») : les formateurs, l'équipe formation et
    /// les qualiticiens du planning commun passent dans leur planning (n° -1 Formation, n° -2 Qualité), avec
    /// les horaires recopiés et leurs semaines déjà générées (mêmes cases, même état).</item>
    /// </list>
    /// </summary>
    /// <summary>
    /// v147 — Planning managérial par responsable : table des équipes, début de pause d'un horaire, samedi
    /// (groupe / tous / à tour de rôle / jamais) et alternance d'un membre. Ajouts seulement ; les membres
    /// existants gardent leur groupe G1 / G2 (mode « Groupe »).
    /// </summary>
    public static async Task EnsurePlanningManagerialV147Async(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "EncadrementEquipes" (
                "Numero" integer PRIMARY KEY,
                "Nom" character varying(80) NOT NULL,
                "Actif" boolean NOT NULL DEFAULT TRUE,
                "CreeLe" timestamp with time zone NOT NULL DEFAULT now(),
                "CreePar" integer NULL
            );
            ALTER TABLE "EncadrementHoraires" ADD COLUMN IF NOT EXISTS "DebutPause" time without time zone NULL;
            ALTER TABLE "EncadrementMembres" ADD COLUMN IF NOT EXISTS "ModeSamedi" character varying(20) NOT NULL DEFAULT 'Groupe';
            ALTER TABLE "EncadrementMembres" ADD COLUMN IF NOT EXISTS "AlterneAvecUserId" integer NULL;
            """,
            ct);
    }

    /// <summary>
    /// v204 — Planning managérial par activité : activité d'un horaire et d'un membre. Colonnes ajoutées vides :
    /// une équipe sans activité garde la rotation d'avant.
    /// </summary>
    public static async Task EnsurePlanningManagerialV204Async(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "EncadrementHoraires" ADD COLUMN IF NOT EXISTS "Activite" character varying(80) NULL;
            ALTER TABLE "EncadrementMembres" ADD COLUMN IF NOT EXISTS "ActivitePlanning" character varying(80) NULL;
            """,
            ct);
    }

    /// <summary>v216 — Pointages supprimés dans ZKBio Time. Colonne ajoutée vide : aucun pointage n'est modifié.</summary>
    public static async Task EnsurePointageRetraitsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "PointagesBruts" ADD COLUMN IF NOT EXISTS "RetireLe" timestamp with time zone NULL;
            """,
            ct);
    }

    /// <summary>v214 — Nombre d'heures d'un élément variable de paie. Colonne ajoutée vide : aucune saisie n'est modifiée.</summary>
    public static async Task EnsureEvpHeuresAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "ElementsVariablesPaie" ADD COLUMN IF NOT EXISTS "Heures" numeric(6,2) NULL;
            """,
            ct);
    }

    public static async Task EnsurePlanningManagerialV116Async(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "EncadrementMembres" ADD COLUMN IF NOT EXISTS "HoraireFixeId" integer NULL;

            CREATE TABLE IF NOT EXISTS "EncadrementGestionnaires" (
                "FloorId" integer NOT NULL,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "AjouteLe" timestamp with time zone NOT NULL DEFAULT now(),
                "AjoutePar" integer NULL,
                PRIMARY KEY ("FloorId", "UserId")
            );

            CREATE TABLE IF NOT EXISTS "EncadrementMigrations" (
                "Nom" character varying(80) PRIMARY KEY,
                "Le" timestamp with time zone NOT NULL DEFAULT now()
            );

            DO $$
            BEGIN
              IF EXISTS (SELECT 1 FROM "EncadrementMigrations" WHERE "Nom" = 'v116-formation-qualite') THEN
                RETURN;
              END IF;

              -- Personnes à déplacer : membres du planning commun (n° 0) dont le rôle relève de la Formation (-1)
              -- ou de la Qualité (-2).
              CREATE TEMP TABLE v116_deplaces ON COMMIT DROP AS
              SELECT m."UserId",
                     CASE WHEN lower(translate(r."Name", ' _-''', '')) IN ('formateur', 'equipeformation') THEN -1 ELSE -2 END AS "Cible"
              FROM "EncadrementMembres" m
              JOIN "Users" u ON u."Id" = m."UserId"
              JOIN "Roles" r ON r."Id" = u."RoleId"
              WHERE m."FloorId" = 0
                AND lower(translate(r."Name", ' _-''', '')) IN ('formateur', 'equipeformation', 'qualiticien');

              -- Horaires : chaque nouveau planning reprend les horaires du planning commun (actifs et anciens).
              CREATE TEMP TABLE v116_horaires ("Ancien" integer, "Cible" integer, "Nouveau" integer) ON COMMIT DROP;
              WITH cibles AS (SELECT unnest(ARRAY[-1, -2]) AS "Cible"),
              copies AS (
                INSERT INTO "EncadrementHoraires" ("FloorId", "Libelle", "Debut", "Fin", "MinSemaine", "MinSamedi", "Ordre", "Actif")
                SELECT c."Cible", h."Libelle", h."Debut", h."Fin", h."MinSemaine", h."MinSamedi", h."Ordre", h."Actif"
                FROM "EncadrementHoraires" h CROSS JOIN cibles c
                WHERE h."FloorId" = 0
                  AND NOT EXISTS (SELECT 1 FROM "EncadrementHoraires" x WHERE x."FloorId" = c."Cible")
                ORDER BY c."Cible", h."Ordre", h."Id"
                RETURNING "Id", "FloorId", "Libelle", "Debut", "Fin", "Ordre", "Actif"
              )
              INSERT INTO v116_horaires ("Ancien", "Cible", "Nouveau")
              SELECT h."Id", c."FloorId", c."Id"
              FROM copies c
              JOIN "EncadrementHoraires" h ON h."FloorId" = 0 AND h."Libelle" = c."Libelle" AND h."Debut" = c."Debut"
                   AND h."Fin" = c."Fin" AND h."Ordre" = c."Ordre" AND h."Actif" = c."Actif";

              -- Membres.
              INSERT INTO "EncadrementMembres" ("FloorId", "UserId", "GroupeSamedi", "AjouteLe", "AjoutePar")
              SELECT d."Cible", m."UserId", m."GroupeSamedi", m."AjouteLe", m."AjoutePar"
              FROM "EncadrementMembres" m JOIN v116_deplaces d ON d."UserId" = m."UserId"
              WHERE m."FloorId" = 0
              ON CONFLICT DO NOTHING;

              -- Semaines déjà générées : même semaine, même état, dans le nouveau planning.
              INSERT INTO "EncadrementPlannings" ("FloorId", "Lundi", "Statut", "GenereLe", "GenerePar", "PublieLe", "PubliePar")
              SELECT DISTINCT d."Cible", p."Lundi", p."Statut", p."GenereLe", p."GenerePar", p."PublieLe", p."PubliePar"
              FROM "EncadrementPlannings" p
              JOIN "EncadrementAffectations" a ON a."PlanningId" = p."Id"
              JOIN v116_deplaces d ON d."UserId" = a."UserId"
              WHERE p."FloorId" = 0
              ON CONFLICT DO NOTHING;

              -- Cases de ces personnes : rattachées à la semaine du nouveau planning et à l'horaire recopié.
              UPDATE "EncadrementAffectations" a
              SET "PlanningId" = np."Id",
                  "HoraireId" = (SELECT vh."Nouveau" FROM v116_horaires vh WHERE vh."Ancien" = a."HoraireId" AND vh."Cible" = d."Cible" LIMIT 1)
              FROM "EncadrementPlannings" p, v116_deplaces d, "EncadrementPlannings" np
              WHERE a."PlanningId" = p."Id" AND p."FloorId" = 0
                AND d."UserId" = a."UserId"
                AND np."FloorId" = d."Cible" AND np."Lundi" = p."Lundi";

              DELETE FROM "EncadrementMembres" m USING v116_deplaces d WHERE m."FloorId" = 0 AND m."UserId" = d."UserId";

              INSERT INTO "EncadrementMigrations" ("Nom") VALUES ('v116-formation-qualite');
            END $$;
            """,
            ct);
    }

    /// <summary>Tableau des présences : saisies des responsables (table vide à la création).</summary>
    public static async Task EnsurePresencesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PresenceJours" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Jour" date NOT NULL,
                "Code" character varying(10) NULL,
                "RetardAutorise" boolean NOT NULL DEFAULT false,
                "RetardPauseAutorise" boolean NOT NULL DEFAULT false,
                "MotifAutorisation" character varying(300) NULL,
                "Commentaire" character varying(1000) NULL,
                "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "UpdatedBy" integer NULL,
                "UpdatedByNom" character varying(120) NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PresenceJours_UserId_Jour" ON "PresenceJours" ("UserId", "Jour");
            CREATE INDEX IF NOT EXISTS "IX_PresenceJours_Jour" ON "PresenceJours" ("Jour");
            ALTER TABLE "PresenceJours" ADD COLUMN IF NOT EXISTS "AbsencePartielle" boolean NOT NULL DEFAULT false;

            CREATE TABLE IF NOT EXISTS "Avertissements" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Date" date NOT NULL,
                "Type" character varying(60) NOT NULL,
                "Commentaire" character varying(1000) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL,
                "CreatedByNom" character varying(120) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_Avertissements_UserId_Date" ON "Avertissements" ("UserId", "Date");

            CREATE TABLE IF NOT EXISTS "ElementsVariablesPaie" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Date" date NOT NULL,
                "Type" character varying(60) NOT NULL,
                "Montant" numeric(12,2) NOT NULL DEFAULT 0,
                "Commentaire" character varying(1000) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL,
                "CreatedByNom" character varying(120) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_ElementsVariablesPaie_UserId_Date" ON "ElementsVariablesPaie" ("UserId", "Date");

            CREATE TABLE IF NOT EXISTS "DossierDocuments" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "Categorie" character varying(60) NOT NULL,
                "NomFichier" character varying(255) NOT NULL,
                "ContentType" character varying(120) NOT NULL,
                "Taille" bigint NOT NULL,
                "Contenu" bytea NOT NULL,
                "Commentaire" character varying(500) NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL,
                "CreatedByNom" character varying(120) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_DossierDocuments_UserId" ON "DossierDocuments" ("UserId");
            """,
            ct);
    }

    /// <summary>Index lecture fréquents (grille, demandes exceptionnelles, users actifs).</summary>
    public static async Task EnsurePerfIndexesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE INDEX IF NOT EXISTS "IX_ShiftAssignments_WeeklyPlanningId_AssignedDate"
              ON "ShiftAssignments" ("WeeklyPlanningId", "AssignedDate");
            CREATE INDEX IF NOT EXISTS "IX_PlanningExceptionalRequests_Status"
              ON "PlanningExceptionalRequests" ("Status");
            DO $$ BEGIN
              IF EXISTS (
                SELECT 1 FROM information_schema.tables
                WHERE table_schema = 'public' AND table_name = 'Users'
              ) AND EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'IsActive'
              ) THEN
                CREATE INDEX IF NOT EXISTS "IX_Users_IsActive"
                  ON "Users" ("IsActive");
              END IF;
            END $$;
            """,
            ct);
    }

    /// <summary>
    /// Shifts samedi optionnels : même Label autorisé weekday + samedi
    /// (index unique étendu avec AppliesToSaturday).
    /// </summary>
    public static async Task EnsureSaturdayShiftConfigColumnAsync(AppDbContext db, CancellationToken ct = default)
    {
        // Colonne d'abord, seule : un échec d'index ne doit pas rollback l'ALTER
        // (PostgreSQL exécute un batch multi-statements dans une seule transaction).
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "SubServiceShiftConfigs"
              ADD COLUMN IF NOT EXISTS "AppliesToSaturday" boolean NOT NULL DEFAULT false;
            """,
            ct);

        try
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                DROP INDEX IF EXISTS "IX_SubServiceShiftConfigs_Template_SubService_Mode_Label";
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_SubServiceShiftConfigs_Template_SubService_Mode_Sat_Label"
                  ON "SubServiceShiftConfigs" ("SubServiceId", "ShiftModeProfileId", "AppliesToSaturday", "Label")
                  WHERE "IsTemplate" = TRUE;

                DROP INDEX IF EXISTS "IX_SubServiceShiftConfigs_Snapshot_SubService_Week_Mode_Label";
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_SubServiceShiftConfigs_Snapshot_SubService_Week_Mode_Sat_Label"
                  ON "SubServiceShiftConfigs" ("SubServiceId", "WeekCode", "ShiftModeProfileId", "AppliesToSaturday", "Label")
                  WHERE "IsTemplate" = FALSE AND "WeekCode" IS NOT NULL;
                """,
                ct);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Index unique AppliesToSaturday ignoré: {ex.Message}");
        }
    }

    /// <summary>Historique des réaffectations d'agents (v21) : table nouvelle, vide au départ.</summary>
    public static async Task EnsureReaffectationsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "ReaffectationsAgents" (
                "Id" bigserial PRIMARY KEY,
                "UserId" integer NOT NULL REFERENCES "Users" ("Id") ON DELETE CASCADE,
                "AncienSubServiceId" integer NULL,
                "NouveauSubServiceId" integer NOT NULL,
                "AncienLibelle" varchar(300) NULL,
                "NouveauLibelle" varchar(300) NOT NULL,
                "Motif" varchar(500) NULL,
                "Origine" varchar(40) NOT NULL DEFAULT 'Réaffectation',
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL,
                "CreatedByNom" varchar(160) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_ReaffectationsAgents_UserId_CreatedAt" ON "ReaffectationsAgents" ("UserId", "CreatedAt");
            CREATE INDEX IF NOT EXISTS "IX_ReaffectationsAgents_CreatedAt" ON "ReaffectationsAgents" ("CreatedAt");
            -- v26 : changement de poste et sortie de la production (aucun service).
            ALTER TABLE "ReaffectationsAgents" ADD COLUMN IF NOT EXISTS "AncienRole" varchar(80) NULL;
            ALTER TABLE "ReaffectationsAgents" ADD COLUMN IF NOT EXISTS "NouveauRole" varchar(80) NULL;
            ALTER TABLE "ReaffectationsAgents" ALTER COLUMN "NouveauSubServiceId" DROP NOT NULL;
            """,
            ct);
    }

    /// <summary>
    /// v30 : date d'intégration en production (fin de formation constatée) et code du référentiel
    /// des manquements (R01…Q13). Colonnes ajoutées seulement, aucune donnée modifiée.
    /// </summary>
    public static async Task EnsureFormationEtManquementsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "FormationTermineeLe" date NULL;
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "DateIntegrationProduction" date NULL;
            ALTER TABLE "Avertissements" ADD COLUMN IF NOT EXISTS "Code" character varying(8) NULL;
            """,
            ct);
    }

    /// <summary>
    /// v63 : champs du fichier RH de référence (poste, type de contrat, N° BOX) et historique des
    /// synchronisations de fiches (valeur avant / après, par champ). Colonnes et table ajoutées seulement.
    /// </summary>
    public static async Task EnsureFichesReferenceAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "Poste" character varying(160) NULL;
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "TypeContrat" character varying(60) NULL;
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "NumeroBox" character varying(40) NULL;
            CREATE TABLE IF NOT EXISTS "FichesReferenceModifications" (
                "Id" bigserial PRIMARY KEY,
                "ImportId" uuid NOT NULL,
                "ImportLe" timestamp with time zone NOT NULL DEFAULT now(),
                "Fichier" character varying(260) NULL,
                "Auteur" character varying(160) NULL,
                "UserId" integer NOT NULL,
                "Agent" character varying(200) NULL,
                "Champ" character varying(60) NOT NULL,
                "AncienneValeur" text NULL,
                "NouvelleValeur" text NULL,
                "AnnuleeLe" timestamp with time zone NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_FichesReferenceModifications_ImportId" ON "FichesReferenceModifications" ("ImportId");
            CREATE INDEX IF NOT EXISTS "IX_FichesReferenceModifications_UserId" ON "FichesReferenceModifications" ("UserId");
            """,
            ct);
    }

    /// <summary>
    /// v64 : type d'employé explicite (salarié / sous-traitant), carte d'immatriculation et passeport.
    /// Les fiches existantes reçoivent le type qu'elles affichaient déjà (sous-traitant si une carte
    /// d'auto-entrepreneur est renseignée) : rien ne change à l'écran, la règle devient explicite.
    /// </summary>
    public static async Task EnsureTypeEmployeAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "TypeEmploye" character varying(20) NULL;
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "CarteImmatriculation" character varying(32) NULL;
            ALTER TABLE user_hr_profiles ADD COLUMN IF NOT EXISTS "NumeroPasseport" character varying(32) NULL;
            UPDATE user_hr_profiles
               SET "TypeEmploye" = CASE WHEN coalesce(trim("NumeroCarteAutoentrepreneur"), '') <> ''
                                        THEN 'SOUS_TRAITANT' ELSE 'SALARIE' END
             WHERE "TypeEmploye" IS NULL;
            """,
            ct);
    }

    /// <summary>v64 : journal d'actions (Audit et conformité).</summary>
    public static async Task EnsureJournalActionsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS journal_actions (
                "Id" bigserial PRIMARY KEY,
                "Horodatage" timestamp with time zone NOT NULL DEFAULT now(),
                "ActeurId" integer NULL,
                "ActeurGuid" uuid NULL,
                "ActeurNom" character varying(160) NOT NULL DEFAULT '',
                "ActeurRole" character varying(60) NULL,
                "Module" character varying(60) NOT NULL,
                "Operation" character varying(60) NOT NULL,
                "Entite" character varying(60) NOT NULL,
                "EntiteId" character varying(80) NULL,
                "Element" character varying(400) NOT NULL DEFAULT '',
                "CibleUserId" integer NULL,
                "AnciennesValeurs" text NULL,
                "NouvellesValeurs" text NULL,
                "Details" character varying(2000) NULL,
                "Source" character varying(200) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_journal_actions_Horodatage" ON journal_actions ("Horodatage");
            CREATE INDEX IF NOT EXISTS "IX_journal_actions_Module_Horodatage" ON journal_actions ("Module", "Horodatage");
            CREATE INDEX IF NOT EXISTS "IX_journal_actions_ActeurId" ON journal_actions ("ActeurId");
            CREATE INDEX IF NOT EXISTS "IX_journal_actions_CibleUserId" ON journal_actions ("CibleUserId");
            """,
            ct);
    }

    /// <summary>v87 : historique personnel des indicateurs de l'accueil (tendances et courbes).</summary>
    public static async Task EnsureAccueilIndicateursAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS accueil_indicateurs_jour (
                "Id" bigserial PRIMARY KEY,
                "SubjectId" uuid NOT NULL,
                "Jour" date NOT NULL,
                "Cle" character varying(60) NOT NULL,
                "Valeur" numeric(14,2) NOT NULL,
                "MisAJourLe" timestamp with time zone NOT NULL DEFAULT now()
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_accueil_indicateurs_jour_SubjectId_Jour_Cle"
                ON accueil_indicateurs_jour ("SubjectId", "Jour", "Cle");
            """,
            ct);
    }

    /// <summary>v120 — Horaires saisis à la main sur une journée (samedi) : colonnes ajoutées, nulles par défaut.</summary>
    public static async Task EnsureHorairesManuelsAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "ShiftAssignments" ADD COLUMN IF NOT EXISTS "HeureDebutManuelle" time without time zone NULL;
            ALTER TABLE "ShiftAssignments" ADD COLUMN IF NOT EXISTS "HeureFinManuelle" time without time zone NULL;
            """,
            ct);
    }

    /// <summary>v167 — Journée importée du planning diffusé hors de l'application (faux par défaut).</summary>
    public static async Task EnsurePlanningImporteAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "ShiftAssignments" ADD COLUMN IF NOT EXISTS "CommuniqueHorsApplication" boolean NOT NULL DEFAULT false;
            """,
            ct);
    }

    /// <summary>v31 : types de manquement et d'élément variable de paie ajoutés à la main.</summary>
    public static async Task EnsurePresenceTypesAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PresenceTypesPersonnalises" (
                "Id" bigserial PRIMARY KEY,
                "Categorie" character varying(20) NOT NULL,
                "Libelle" character varying(60) NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                "CreatedBy" integer NULL,
                "CreatedByNom" character varying(120) NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_PresenceTypesPersonnalises_Categorie" ON "PresenceTypesPersonnalises" ("Categorie");
            """,
            ct);
    }
}
