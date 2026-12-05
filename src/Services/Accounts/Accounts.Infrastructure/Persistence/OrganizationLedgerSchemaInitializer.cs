using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Accounts.Infrastructure;

public static class OrganizationLedgerSchemaInitializer
{
    public static void EnsureOrganizationLedgerSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "LedgerHeads" (
                "Id" uuid NOT NULL PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "RequestId" uuid NOT NULL,
                "Name" varchar(100) NOT NULL, "OriginalName" varchar(100) NOT NULL, "NormalizedName" varchar(100) NOT NULL,
                "Kind" varchar(10) NOT NULL, "Code" varchar(30) NOT NULL, "IsSystem" boolean NOT NULL,
                "IsActive" boolean NOT NULL, "Revision" integer NOT NULL,
                CONSTRAINT "CK_LedgerHeads_Type" CHECK (("IsSystem" AND (("Kind" = 'Income' AND "Code" = 'StudentPayments') OR ("Kind" = 'Expense' AND "Code" IN ('TeacherSalary','OfficeStaffSalary')))) OR (NOT "IsSystem" AND "Kind" = 'Expense' AND "Code" = 'Custom'))
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_LedgerHeads_RequestId" ON "LedgerHeads" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_LedgerHeads_NormalizedName" ON "LedgerHeads" ("NormalizedName");
            INSERT INTO "LedgerHeads" ("Id","CreatedAt","RequestId","Name","OriginalName","NormalizedName","Kind","Code","IsSystem","IsActive","Revision") VALUES
              ('71ed0000-0000-4000-8000-000000000001',now(),'71ed0000-0000-4000-8000-000000000001','Student payments','Student payments','STUDENT PAYMENTS','Income','StudentPayments',true,true,0),
              ('71ed0000-0000-4000-8000-000000000002',now(),'71ed0000-0000-4000-8000-000000000002','Teacher salary','Teacher salary','TEACHER SALARY','Expense','TeacherSalary',true,true,0),
              ('71ed0000-0000-4000-8000-000000000003',now(),'71ed0000-0000-4000-8000-000000000003','Office staff salary','Office staff salary','OFFICE STAFF SALARY','Expense','OfficeStaffSalary',true,true,0)
              ON CONFLICT DO NOTHING;
            CREATE TABLE IF NOT EXISTS "ExpenseVouchers" (
                "Id" uuid NOT NULL PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "RequestId" uuid NOT NULL,
                "VoucherNo" varchar(64) NOT NULL, "HeadId" uuid NOT NULL REFERENCES "LedgerHeads" ("Id") ON DELETE RESTRICT,
                "HeadName" varchar(100) NOT NULL, "Amount" numeric(12,2) NOT NULL, "PaidOn" date NOT NULL,
                "Method" varchar(20) NOT NULL, "Payee" varchar(200) NOT NULL, "Description" varchar(300) NOT NULL,
                "Reference" varchar(100) NULL, "Notes" varchar(500) NULL, "CreatedById" uuid NOT NULL,
                "CreatedByName" varchar(256) NOT NULL, "IsVoided" boolean NOT NULL, "VoidReason" varchar(500) NULL,
                "VoidedAt" timestamptz NULL, "VoidedById" uuid NULL, "VoidedByName" varchar(256) NULL, "Revision" integer NOT NULL,
                CONSTRAINT "CK_ExpenseVouchers_Amount" CHECK ("Amount" > 0 AND "Amount" <= 10000000),
                CONSTRAINT "CK_ExpenseVouchers_Method" CHECK ("Method" IN ('Cash','Bank','bKash','Nagad')),
                CONSTRAINT "CK_ExpenseVouchers_Void" CHECK (NOT "IsVoided" OR ("VoidReason" IS NOT NULL AND "VoidedAt" IS NOT NULL AND "VoidedById" IS NOT NULL))
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ExpenseVouchers_RequestId" ON "ExpenseVouchers" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ExpenseVouchers_VoucherNo" ON "ExpenseVouchers" ("VoucherNo");
            CREATE INDEX IF NOT EXISTS "IX_ExpenseVouchers_PaidOn_HeadId" ON "ExpenseVouchers" ("PaidOn", "HeadId");
            CREATE TABLE IF NOT EXISTS "LedgerOpenings" (
                "Id" uuid NOT NULL PRIMARY KEY, "CreatedAt" timestamptz NOT NULL, "RequestId" uuid NOT NULL,
                "Revision" integer NOT NULL, "AsOf" date NOT NULL, "Cash" numeric(14,2) NOT NULL,
                "Bank" numeric(14,2) NOT NULL, "BKash" numeric(14,2) NOT NULL, "Nagad" numeric(14,2) NOT NULL,
                "Reason" varchar(500) NOT NULL, "CreatedById" uuid NOT NULL, "CreatedByName" varchar(256) NOT NULL,
                CONSTRAINT "CK_LedgerOpenings_Revision" CHECK ("Revision" > 0),
                CONSTRAINT "CK_LedgerOpenings_Amounts" CHECK (abs("Cash") <= 1000000000 AND abs("Bank") <= 1000000000 AND abs("BKash") <= 1000000000 AND abs("Nagad") <= 1000000000)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_LedgerOpenings_RequestId" ON "LedgerOpenings" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_LedgerOpenings_Revision" ON "LedgerOpenings" ("Revision");
            CREATE INDEX IF NOT EXISTS "IX_FeePayments_PaidOn" ON "FeePayments" ("PaidOn");
            CREATE INDEX IF NOT EXISTS "IX_StaffPayrollPayments_PaidOn" ON "StaffPayrollPayments" ("PaidOn");
            """);
    }
}
