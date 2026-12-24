using Conge.Domain.Entities;
using Conge.Domain.Interfaces;
using Conge.Infrastructure.Persistence;
using Conge.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Conge.Infrastructure.Persistence;

/// <summary>
/// Patches idempotents (colonnes / tables) + seed période interdite défaut mois 9–10.
/// Complète les migrations EF pour les déploiements existants.
/// </summary>
public static class CongeSchemaPatches
{
    public static async Task ApplyAsync(CongeDbContext db, ILogger logger, CancellationToken ct = default)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE demandes_conge ADD COLUMN IF NOT EXISTS "CommentaireRh" character varying(500);
                ALTER TABLE demandes_conge ADD COLUMN IF NOT EXISTS "DateValidationSuperviseur" timestamp with time zone;
                ALTER TABLE demandes_conge ADD COLUMN IF NOT EXISTS "ValidationNodeId" character varying(100);
                ALTER TABLE demandes_conge ADD COLUMN IF NOT EXISTS "ValidationNodeLevel" character varying(50);
                ALTER TABLE demandes_conge ADD COLUMN IF NOT EXISTS "SuperviseurDecideurId" uuid;
                ALTER TABLE demandes_conge ADD COLUMN IF NOT EXISTS "RhDecideurId" uuid;
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                CREATE INDEX IF NOT EXISTS "IX_demandes_conge_ValidationNodeId"
                    ON demandes_conge ("ValidationNodeId");
                CREATE INDEX IF NOT EXISTS "IX_demandes_conge_Employee_Status_Debut"
                    ON demandes_conge ("EmployeId", "Statut", "DateDebut");
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE employe_snapshots ADD COLUMN IF NOT EXISTS "PoleId" character varying(100);
                ALTER TABLE employe_snapshots ADD COLUMN IF NOT EXISTS "CelluleId" character varying(100);
                ALTER TABLE employe_snapshots ADD COLUMN IF NOT EXISTS "OrgServiceId" character varying(100);
                ALTER TABLE employe_snapshots ADD COLUMN IF NOT EXISTS "BusinessDepartmentId" uuid;
                ALTER TABLE employe_snapshots ADD COLUMN IF NOT EXISTS "IsArchived" boolean NOT NULL DEFAULT false;
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                CREATE INDEX IF NOT EXISTS "IX_employe_snapshots_CelluleId"
                    ON employe_snapshots ("CelluleId");
                CREATE INDEX IF NOT EXISTS "IX_employe_snapshots_OrgServiceId"
                    ON employe_snapshots ("OrgServiceId");
                CREATE INDEX IF NOT EXISTS "IX_employe_snapshots_PoleId"
                    ON employe_snapshots ("PoleId");
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS demande_conge_decisions (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "DemandeId" uuid NOT NULL,
                    "ActeurId" uuid NOT NULL,
                    "ActeurNom" character varying(200) NOT NULL,
                    "ActeurRole" character varying(100) NOT NULL,
                    "Action" character varying(50) NOT NULL,
                    "StatutAvant" character varying(50) NOT NULL,
                    "StatutApres" character varying(50) NOT NULL,
                    "Commentaire" character varying(500) NULL,
                    "At" timestamp with time zone NOT NULL,
                    CONSTRAINT "FK_demande_conge_decisions_DemandeId"
                        FOREIGN KEY ("DemandeId") REFERENCES demandes_conge ("Id") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS "IX_demande_conge_decisions_DemandeId"
                    ON demande_conge_decisions ("DemandeId");
                CREATE INDEX IF NOT EXISTS "IX_demande_conge_decisions_ActeurId"
                    ON demande_conge_decisions ("ActeurId");
                CREATE INDEX IF NOT EXISTS "IX_demande_conge_decisions_At"
                    ON demande_conge_decisions ("At");
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS periodes_interdites_conge (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "MoisInterditsJson" character varying(200) NOT NULL,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    "UpdatedBy" uuid NULL
                );
                ALTER TABLE periodes_interdites_conge
                    ADD COLUMN IF NOT EXISTS "ScopeKind" character varying(20) NOT NULL DEFAULT 'General';
                ALTER TABLE periodes_interdites_conge
                    ADD COLUMN IF NOT EXISTS "ScopeId" character varying(100) NOT NULL DEFAULT '';
                UPDATE periodes_interdites_conge
                    SET "ScopeKind" = 'General', "ScopeId" = ''
                    WHERE "Id" = 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeee0001';
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_periodes_interdites_conge_ScopeKind_ScopeId"
                    ON periodes_interdites_conge ("ScopeKind", "ScopeId");
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS quotas_conge_service (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "ServiceId" character varying(100) NOT NULL,
                    "ScopeKind" character varying(20) NOT NULL DEFAULT 'Service',
                    "MaxAbsentsSimultanes" integer NOT NULL,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    "UpdatedBy" uuid NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_quotas_conge_service_ServiceId"
                    ON quotas_conge_service ("ServiceId");
                ALTER TABLE quotas_conge_service
                    ADD COLUMN IF NOT EXISTS "ScopeKind" character varying(20) NOT NULL DEFAULT 'Service';
                """, ct);

            // Directory node ids are strings (cell-… / svc-…), not uuid.
            await db.Database.ExecuteSqlRawAsync("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_name = 'quotas_conge_service'
                          AND column_name = 'ServiceId'
                          AND data_type = 'uuid'
                    ) THEN
                        ALTER TABLE quotas_conge_service
                            ALTER COLUMN "ServiceId" TYPE character varying(100)
                            USING "ServiceId"::text;
                    END IF;
                END $$;
                """, ct);

            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS org_nodes_conge (
                    "Id" character varying(100) NOT NULL PRIMARY KEY,
                    "Name" character varying(200) NOT NULL,
                    "Level" character varying(20) NOT NULL,
                    "ParentId" character varying(100) NULL,
                    "IsDeleted" boolean NOT NULL DEFAULT false,
                    "UpdatedAt" timestamp with time zone NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_org_nodes_conge_Level"
                    ON org_nodes_conge ("Level");
                CREATE INDEX IF NOT EXISTS "IX_org_nodes_conge_ParentId"
                    ON org_nodes_conge ("ParentId");
                """, ct);

            // v9 : circuit de validation (ligne unique). Défaut : superviseur seul décideur.
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS conge_workflow_config (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "EtapeRhRequise" boolean NOT NULL DEFAULT false,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    "UpdatedBy" uuid NULL
                );
                """, ct);

            // v194 — Exceptions aux règles de congés par collaborateur.
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS conge_exceptions_employes (
                    "EmployeId" uuid NOT NULL PRIMARY KEY,
                    "SansPeriodesInterdites" boolean NOT NULL DEFAULT false,
                    "SansQuota" boolean NOT NULL DEFAULT false,
                    "ValideSesConges" boolean NOT NULL DEFAULT false,
                    "Motif" character varying(300) NULL,
                    "UpdatedAt" timestamp with time zone NOT NULL,
                    "UpdatedBy" uuid NULL
                );
                """, ct);

            if (!await db.PeriodesInterdites.AnyAsync(ct))
            {
                db.PeriodesInterdites.Add(PeriodeInterditeConge.CreerParDefaut());
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Seed période interdite congés (mois 9, 10).");
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CongeSchemaPatches : patch partiellement ignoré (SQLite tests ou DB non-Postgres).");
            await EnsureSeedForSqliteAsync(db, ct);
        }
        // v95 — Lien « période HTEL → congé MyKyntus » (historique repris de HTEL) : table ajoutée, aucune
        // table existante modifiée. Elle évite d'importer deux fois la même période et permet l'annulation.
        try
        {
            await db.Database.ExecuteSqlRawAsync(ImportCongesHtelSql.CreerTable, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CongeSchemaPatches : table conges_htel_importes non créée.");
        }
        // v105 — Compteur cumulé des congés : début de l'historique repris de l'API HTEL (table ajoutée,
        // aucune table existante modifiée). Première fois : la plus ancienne année déjà reprise.
        try
        {
            await db.Database.ExecuteSqlRawAsync(Conge.Infrastructure.Services.CompteurCongesParametres.CreerTable, ct);
            await db.Database.ExecuteSqlRawAsync(Conge.Infrastructure.Services.CompteurCongesParametres.InitialiserDepuisHistorique, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CongeSchemaPatches : table conges_parametres non créée.");
        }
        // v145 — Qualiticiens / formateurs : leurs demandes encore « en attente RH » sans décision d'un
        // superviseur sont rendues au superviseur désigné sur leur fiche (actif, rôle Superviseur). Une demande
        // déjà validée par un superviseur (deuxième étape RH) n'est pas touchée. Rejoué à chaque démarrage,
        // sans effet quand il n'y a rien à rendre. Une ligne d'historique trace le changement.
        try
        {
            var rendues = await db.Database.ExecuteSqlRawAsync(RendreAuSuperviseurDesigneSql, ct);
            if (rendues > 0)
                logger.LogInformation("v145 : {Nombre} demande(s) de qualiticiens / formateurs rendue(s) au superviseur désigné.", rendues);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CongeSchemaPatches : retour des demandes au superviseur désigné ignoré.");
        }
    }

    /// <summary>v145 — voir ApplyAsync. Renvoie le nombre de demandes rendues (lignes d'historique ajoutées).</summary>
    public const string RendreAuSuperviseurDesigneSql = """
        WITH rendues AS (
            UPDATE demandes_conge d
               SET "Statut" = 'EnAttente', "ManagerId" = s."ManagerId"
              FROM employe_snapshots s
              JOIN employe_snapshots m ON m."EmployeId" = s."ManagerId"
             WHERE s."EmployeId" = d."EmployeId"
               AND d."Statut" = 'EnAttenteRh'
               AND d."SuperviseurDecideurId" IS NULL
               AND lower(replace(replace(coalesce(s."Role", ''), ' ', ''), '_', '')) IN ('qualiticien', 'formateur', 'equipeformation')
               AND s."ManagerId" <> s."EmployeId"
               AND NOT m."IsArchived"
               AND lower(trim(coalesce(m."Role", ''))) = 'superviseur'
            RETURNING d."Id"
        )
        INSERT INTO demande_conge_decisions
            ("Id", "DemandeId", "ActeurId", "ActeurNom", "ActeurRole", "Action", "StatutAvant", "StatutApres", "Commentaire", "At")
        SELECT gen_random_uuid(), r."Id", '00000000-0000-0000-0000-000000000000', 'MyKyntus', 'Système', 'Modification',
               'EnAttenteRh', 'EnAttente', 'Rendue au superviseur désigné sur la fiche (qualiticien / formateur).', now()
          FROM rendues r;
        """;

    private static async Task EnsureSeedForSqliteAsync(CongeDbContext db, CancellationToken ct)
    {
        try
        {
            await db.Database.EnsureCreatedAsync(ct);
            if (!await db.PeriodesInterdites.AnyAsync(ct))
            {
                db.PeriodesInterdites.Add(PeriodeInterditeConge.CreerParDefaut());
                await db.SaveChangesAsync(ct);
            }
        }
        catch
        {
            /* ignore */
        }
    }
}
