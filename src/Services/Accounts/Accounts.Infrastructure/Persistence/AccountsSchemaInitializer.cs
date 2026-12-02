using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Accounts.Infrastructure;

/// <summary>Non-destructive compatibility for databases created with the original invoice skeleton.</summary>
public static class AccountsSchemaInitializer
{
    public static void EnsureAccountsSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "InvoiceNo" character varying(64) NOT NULL DEFAULT '';
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "StudentNo" character varying(64) NOT NULL DEFAULT '';
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "StudentName" character varying(256) NOT NULL DEFAULT '';
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "ClassLevel" integer NOT NULL DEFAULT 0;
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "BatchId" uuid NULL;
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "BatchName" character varying(100) NULL;
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "IsCancelled" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "CancelReason" character varying(500) NULL;
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "CancelledAt" timestamp with time zone NULL;
            ALTER TABLE "FeeInvoices" ADD COLUMN IF NOT EXISTS "Revision" integer NOT NULL DEFAULT 0;
            UPDATE "FeeInvoices" SET "InvoiceNo" = 'INV-' || replace("Id"::text, '-', '') WHERE "InvoiceNo" = '';
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_FeeInvoices_InvoiceNo" ON "FeeInvoices" ("InvoiceNo");
            CREATE INDEX IF NOT EXISTS "IX_FeeInvoices_StudentId_DueDate" ON "FeeInvoices" ("StudentId", "DueDate");
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_FeeInvoices_Balance' AND conrelid = '"FeeInvoices"'::regclass) THEN
                    ALTER TABLE "FeeInvoices" ADD CONSTRAINT "CK_FeeInvoices_Balance"
                        CHECK ("Amount" > 0 AND "PaidAmount" >= 0 AND "PaidAmount" <= "Amount") NOT VALID;
                END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS "FeePayments" (
                "Id" uuid NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "InvoiceId" uuid NOT NULL,
                "RequestId" uuid NOT NULL,
                "ReceiptNo" character varying(64) NOT NULL,
                "Amount" numeric(12,2) NOT NULL,
                "PaidOn" date NOT NULL,
                "Method" character varying(20) NOT NULL,
                "Reference" character varying(100) NULL,
                "Notes" character varying(500) NULL,
                CONSTRAINT "PK_FeePayments" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_FeePayments_FeeInvoices_InvoiceId" FOREIGN KEY ("InvoiceId") REFERENCES "FeeInvoices" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_FeePayments_Amount" CHECK ("Amount" > 0)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_FeePayments_RequestId" ON "FeePayments" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_FeePayments_ReceiptNo" ON "FeePayments" ("ReceiptNo");
            CREATE INDEX IF NOT EXISTS "IX_FeePayments_InvoiceId" ON "FeePayments" ("InvoiceId");
            """);
    }
}
