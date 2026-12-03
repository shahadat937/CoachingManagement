using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coaching.Accounts.Infrastructure;

/// <summary>Additive local compatibility for Accounts databases created before personnel payroll.</summary>
public static class StaffSchemaInitializer
{
    public static void EnsureStaffSchema(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "StaffMembers" (
                "Id" uuid NOT NULL CONSTRAINT "PK_StaffMembers" PRIMARY KEY,
                "CreatedAt" timestamp with time zone NOT NULL,
                "StaffNo" character varying(32) NOT NULL,
                "FullName" character varying(256) NOT NULL,
                "StaffType" character varying(20) NOT NULL,
                "EmploymentType" character varying(20) NOT NULL,
                "PaymentType" character varying(20) NOT NULL,
                "Rate" numeric(12,2) NOT NULL,
                "Phone" character varying(32) NULL,
                "Designation" character varying(100) NULL,
                "JoinedOn" date NOT NULL,
                "IsActive" boolean NOT NULL DEFAULT TRUE,
                "DeactivatedAt" timestamp with time zone NULL,
                "Revision" integer NOT NULL DEFAULT 0,
                CONSTRAINT "CK_StaffMembers_Rate" CHECK ("Rate" > 0 AND "Rate" <= 10000000),
                CONSTRAINT "CK_StaffMembers_Types" CHECK ("StaffType" IN ('Teacher','OfficeStaff') AND "EmploymentType" IN ('FullTime','PartTime') AND "PaymentType" IN ('FixedSalary','PerClass'))
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_StaffMembers_StaffNo" ON "StaffMembers" ("StaffNo");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_StaffMembers_StaffNo_CaseInsensitive" ON "StaffMembers" (upper("StaffNo"));
            CREATE TABLE IF NOT EXISTS "StaffPayrolls" (
                "Id" uuid NOT NULL CONSTRAINT "PK_StaffPayrolls" PRIMARY KEY,
                "CreatedAt" timestamp with time zone NOT NULL,
                "StaffId" uuid NOT NULL,
                "RequestId" uuid NOT NULL,
                "StaffNo" character varying(32) NOT NULL,
                "StaffName" character varying(256) NOT NULL,
                "StaffType" character varying(20) NOT NULL,
                "EmploymentType" character varying(20) NOT NULL,
                "PaymentType" character varying(20) NOT NULL,
                "Month" date NOT NULL,
                "Rate" numeric(12,2) NOT NULL,
                "Units" integer NOT NULL,
                "OriginalUnits" integer NOT NULL,
                "IsAttendanceBased" boolean NOT NULL DEFAULT FALSE,
                "Amount" numeric(12,2) NOT NULL,
                "PaidAmount" numeric(12,2) NOT NULL DEFAULT 0,
                "Revision" integer NOT NULL DEFAULT 0,
                "AdjustmentReason" character varying(500) NULL,
                CONSTRAINT "FK_StaffPayrolls_StaffMembers_StaffId" FOREIGN KEY ("StaffId") REFERENCES "StaffMembers" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_StaffPayrolls_Balance" CHECK ("Rate" > 0 AND "Amount" = "Rate" * "Units" AND "Amount" <= 10000000 AND "PaidAmount" >= 0 AND "PaidAmount" <= "Amount"),
                CONSTRAINT "CK_StaffPayrolls_Units" CHECK ("Units" BETWEEN 1 AND 1000 AND "OriginalUnits" BETWEEN 0 AND 1000 AND ("IsAttendanceBased" OR "OriginalUnits" >= 1) AND ("PaymentType" <> 'FixedSalary' OR "Units" = 1) AND (NOT "IsAttendanceBased" OR ("StaffType" = 'Teacher' AND "PaymentType" = 'PerClass'))),
                CONSTRAINT "CK_StaffPayrolls_Month" CHECK (EXTRACT(DAY FROM "Month") = 1)
            );
            ALTER TABLE "StaffPayrolls" ADD COLUMN IF NOT EXISTS "IsAttendanceBased" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE "StaffPayrolls" DROP CONSTRAINT IF EXISTS "CK_StaffPayrolls_Units";
            ALTER TABLE "StaffPayrolls" ADD CONSTRAINT "CK_StaffPayrolls_Units"
                CHECK ("Units" BETWEEN 1 AND 1000 AND "OriginalUnits" BETWEEN 0 AND 1000
                    AND ("IsAttendanceBased" OR "OriginalUnits" >= 1)
                    AND ("PaymentType" <> 'FixedSalary' OR "Units" = 1)
                    AND (NOT "IsAttendanceBased" OR ("StaffType" = 'Teacher' AND "PaymentType" = 'PerClass')));
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_StaffPayrolls_StaffId_Month" ON "StaffPayrolls" ("StaffId","Month");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_StaffPayrolls_RequestId" ON "StaffPayrolls" ("RequestId");
            CREATE TABLE IF NOT EXISTS "StaffPayrollPayments" (
                "Id" uuid NOT NULL CONSTRAINT "PK_StaffPayrollPayments" PRIMARY KEY,
                "CreatedAt" timestamp with time zone NOT NULL,
                "PayrollId" uuid NOT NULL,
                "RequestId" uuid NOT NULL,
                "VoucherNo" character varying(64) NOT NULL,
                "Amount" numeric(12,2) NOT NULL,
                "PaidOn" date NOT NULL,
                "Method" character varying(20) NOT NULL,
                "Reference" character varying(100) NULL,
                "Notes" character varying(500) NULL,
                CONSTRAINT "FK_StaffPayrollPayments_StaffPayrolls_PayrollId" FOREIGN KEY ("PayrollId") REFERENCES "StaffPayrolls" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_StaffPayrollPayments_Amount" CHECK ("Amount" > 0)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_StaffPayrollPayments_RequestId" ON "StaffPayrollPayments" ("RequestId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_StaffPayrollPayments_VoucherNo" ON "StaffPayrollPayments" ("VoucherNo");
            CREATE INDEX IF NOT EXISTS "IX_StaffPayrollPayments_PayrollId" ON "StaffPayrollPayments" ("PayrollId");
            """);
    }
}
