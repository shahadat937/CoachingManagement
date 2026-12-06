using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Identity.Infrastructure.Persistence;

public static class AuditLogSchemaInitializer
{
    public static void EnsureAuditLogSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "AuditLogs" (
                "Id" uuid NOT NULL PRIMARY KEY,
                "Service" character varying(32) NOT NULL,
                "Module" character varying(64) NOT NULL,
                "EntityType" character varying(128) NOT NULL,
                "RecordId" character varying(128) NOT NULL,
                "Reference" character varying(256) NULL,
                "Action" character varying(16) NOT NULL,
                "OccurredAt" timestamp with time zone NOT NULL,
                "ActorId" uuid NULL,
                "ActorName" character varying(200) NOT NULL,
                "ActorRole" character varying(32) NULL,
                "CorrelationId" character varying(128) NOT NULL,
                "ChangesJson" text NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_AuditLogs_OccurredAt_Id" ON "AuditLogs" ("OccurredAt" DESC,"Id" DESC);
            CREATE INDEX IF NOT EXISTS "IX_AuditLogs_Module_OccurredAt" ON "AuditLogs" ("Module","OccurredAt" DESC);
            CREATE INDEX IF NOT EXISTS "IX_AuditLogs_Action_OccurredAt" ON "AuditLogs" ("Action","OccurredAt" DESC);
            CREATE INDEX IF NOT EXISTS "IX_AuditLogs_ActorId_OccurredAt" ON "AuditLogs" ("ActorId","OccurredAt" DESC);
            CREATE INDEX IF NOT EXISTS "IX_AuditLogs_Service_EntityType_RecordId" ON "AuditLogs" ("Service","EntityType","RecordId");
            CREATE OR REPLACE FUNCTION care_reject_audit_log_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'Audit log records are append only.' USING ERRCODE = '55000';
            END;
            $$;
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = '"AuditLogs"'::regclass AND tgname = 'AuditLogs_AppendOnly') THEN
                    CREATE TRIGGER "AuditLogs_AppendOnly" BEFORE UPDATE OR DELETE ON "AuditLogs"
                        FOR EACH ROW EXECUTE FUNCTION care_reject_audit_log_mutation();
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = '"AuditLogs"'::regclass AND tgname = 'AuditLogs_NoTruncate') THEN
                    CREATE TRIGGER "AuditLogs_NoTruncate" BEFORE TRUNCATE ON "AuditLogs"
                        FOR EACH STATEMENT EXECUTE FUNCTION care_reject_audit_log_mutation();
                END IF;
            END $$;
            """);
    }
}
