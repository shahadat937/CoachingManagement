# Coaching Management System (Class 1-12)

.NET 9 microservices (Clean Architecture) + Angular/NgRx. Subject-wise attendance via fingerprint / RFID / face devices.

## Services
| Service | Port | DB | Responsibility |
|---|---|---|---|
| ApiGateway (YARP) | 5000 | - | Single entry point for the Angular app |
| Identity | 5001 | PostgreSQL | Login accounts, linked profiles, roles, JWT and refresh sessions |
| Academic | 5002 | PostgreSQL | Classes 1-12, subjects (routine/timetable next) |
| Students | 5003 | PostgreSQL | Students, guardians, device user id; publishes `StudentEnrolled` |
| Attendance | 5004 | PostgreSQL | Class sessions, subject-wise attendance; consumes punches |
| Devices | 5005 | MongoDB | Device registry, raw punch log; publishes `DevicePunchReceived` |
| Accounts | 5006 | PostgreSQL | Student fee collections, teacher/staff contracts, monthly payroll and payment vouchers |
| Exams | 5007 | PostgreSQL | Exams, marks, results (skeleton) |
| RabbitMQ / Redis | 5672 / 6379 | - | Async events (MassTransit) / caching |

Each service: `X.Domain` -> `X.Application` (MediatR, FluentValidation) -> `X.Infrastructure` (EF Core/Mongo, MassTransit) -> `X.Api`.
Dependencies point inward only. Shared kernel: `src/BuildingBlocks`.

## Attendance flow
Device -> `POST /api/devices/{serial}/punches` (X-Device-Key) -> Devices stores raw punch, publishes `DevicePunchReceived`
-> Attendance resolves student (by DeviceUserId) + class level + room + time to the open `ClassSession` (a subject period)
-> records Present/Late once per session -> publishes `AttendanceMarked` (for guardian SMS later).

## Run
```bash
# First time only: copy deploy/.env.example to deploy/.env and replace its secrets.
cd deploy && docker compose up --build        # everything
# or locally: docker compose up postgres mongo rabbitmq, then ./scripts/create-solution.sh and run the Api projects
```
Swagger: http://localhost:500X/swagger. Frontend: see `web/README.md`.

For Windows Server hosting, follow the [IIS publishing guide](deploy/IIS-PUBLISHING.md). Build a release folder and ZIP with [Publish-Iis.ps1](deploy/Publish-Iis.ps1). The guide covers all eight backend applications, the Angular frontend, production settings, databases, HTTPS, and deployment verification.

## Student details

The Students page includes optional Bangla student name, education session (for example, `2026-2027`), present address, and permanent address fields in both Add Student and Edit Student. Addresses support multiple lines. Limits are 256 characters for the Bangla name, 64 for the session, and 1,000 for each address; surrounding whitespace is trimmed and blank values are stored as `null`.

The student management create/update requests and responses use `fullNameBangla`, `educationSession`, `presentAddress`, and `permanentAddress`. Existing callers can omit them. On startup, the Students service adds the nullable database columns when missing, preserving existing records. Deploy the updated Students service together with the frontend to use these fields.

## Authentication and authorization

`POST /api/auth/login` authenticates an email/password pair and returns an access token, expiry, and safe user profile. It also sets an HttpOnly, `SameSite=Strict` refresh-token cookie; the raw refresh token is never returned in JSON or stored in the browser's web storage. Send the access token to protected endpoints as `Authorization: Bearer <accessToken>` (Swagger's **Authorize** dialog accepts the raw access token and adds the prefix automatically). Passwords are PBKDF2-hashed server-side and are never returned by the user APIs.

`POST /api/auth/refresh` uses that cookie to issue a new access token and rotates the refresh token. Refresh tokens are random 512-bit values, stored only as SHA-256 hashes on the server, and may be used once. Reuse of a rotated token revokes the user's remaining active refresh sessions. `POST /api/auth/logout` revokes the presented cookie session and clears the cookie, including when the access token has expired. The Angular overlay refreshes once after a protected `401` and retries the failed request. Configure the cookie lifetime with `RefreshToken:LifetimeDays` (1-90; default 7).

The first administrator is provisioned only from the three `BootstrapAdmin__*` settings. For Docker Compose, set `BOOTSTRAP_ADMIN_EMAIL`, `BOOTSTRAP_ADMIN_FULL_NAME`, and `BOOTSTRAP_ADMIN_PASSWORD` in `deploy/.env` before the first start. The password must be 12–128 characters. The seed runs only when the database has no `Admin` role, so the same explicit configuration can recover a legacy database that has users but no administrator. Remove the bootstrap password from deployed configuration after setup.

All APIs validate the same signed JWT. The checked-in key is development-only; non-Development environments refuse to start until `JWT_SIGNING_KEY` is supplied. Docker Compose forwards the signing configuration to every API service. Use a random secret of at least 32 bytes and keep `deploy/.env` out of source control.

The following table describes the initial role settings. Administrators can change feature access in Access Control; APIs enforce the saved permissions for each request.

| API area | Default authorized roles |
|---|---|
| `/api/users` | Admin |
| `GET /api/subjects` | Admin, Teacher, Staff |
| `POST /api/subjects` | Admin |
| `/api/students`, `/api/attendance` management | Admin, Teacher, Staff |
| `/api/exams` management | Admin, Teacher |
| `/api/students/me`, `/api/attendance/me`, `/api/exams/me`, `/api/fee-invoices/me` | Student; ownership comes from the signed, validated student profile link |
| `/api/devices` management | Admin |
| `/api/fee-invoices` management | Admin, Accountant, Staff |
| `/api/ledger` | Admin, Accountant |
| `/api/staff` management | Admin, Accountant |
| `/api/staff/account-lookup` | Admin (minimal employee identity for linking login accounts) |
| `/api/staff/organogram` | Admin and Accountant manage; Teacher and Staff view the organization chart without financial/contact fields |
| `/api/staff/class-register` | Admin, Accountant, and Teachers for batches they coordinate; no salary/contact data |
| `/api/academic/teaching-options` | Admin, Accountant (class and batch identities only) |
| `/api/academic/teacher-class-options` | Admin, Teacher, Accountant (class, batch/coordinator and subject identities) |
| `/api/students/finance-lookup` | Admin, Accountant, Staff (minimal active-student billing identity only) |
| `/api/devices/{serial}/punches` | Device key (`X-Device-Key`), not JWT |

Student accounts use a validated, unique link to an existing student profile. The personal endpoints derive the owner from the signed token and never accept a student ID chosen by the browser. Students cannot use the broad management APIs. Guardian accounts retain their existing limited workspace; guardian-to-learner ownership is not configured by this module.

## System users and role access

Open Administration → Team access (`/users`) as an Admin to create and manage login accounts. Student and employee records describe people and contracts; login accounts control access to the software. Create the student or employee profile first, then select it when creating the login. Student accounts link to student profiles, Teacher accounts to teacher profiles, and Office staff accounts (role code `Staff`) to office-staff profiles. One profile can be linked to only one account. Existing unlinked legacy accounts remain manageable; an unlinked Student must be linked before the personal portal can load records.

Admins can update names, roles and profile links, activate or deactivate accounts, and reset passwords. Email addresses remain the login identifier. Passwords require 12–128 characters, are stored as hashes, and are never returned by the user directory. Account updates use revisions, and access changes revoke refresh sessions in the same transaction. An administrator cannot deactivate or demote their own account; a shared administration revision protects against concurrent changes removing all active administrators.

Student users land at My student portal (`/portal`). They can read their own profile and photo, monthly attendance, published exam results, and invoices with payment history. Results exclude unpublished exams and other learners' marks. Fee summaries are calculated only from the signed-in learner's invoices. Student pages do not offer enrollment, mark entry, invoice collection, cancellation, or profile editing actions.

By default, Office staff can manage student records and student attendance, and create student invoices and record collections. They can read academic lookup data needed by these forms and the organization chart. They do not initially receive payroll, salary, organization-ledger, general-expense, exam-management, or user-administration permissions. Teachers initially receive academic, student, attendance and examination tools, with coordinator-scoped teacher class attendance. Access Control can adjust these feature grants.

Each protected API validates the token signature locally and checks the account's current role, active status, security version and exact profile links with Identity. Identity performs its own local validation, avoiding recursive HTTP calls. Deactivation, password resets, role changes and profile-link changes reject older access tokens on subsequent requests; refresh tokens also carry a security version. Own-account updates require signing in again. Legacy version-zero sessions remain compatible until their account access changes, and known legacy role spellings are normalized without changing their meaning.

Keep Identity available while other APIs serve authenticated traffic. Set `ServiceUrls:Identity` when it is not at `http://localhost:5001/` in Development or `http://identity-api:8080/` in Docker. Account-profile lookups use `ServiceUrls:Students` and `ServiceUrls:Accounts`. Startup adds user-access and refresh-token columns without resetting existing users or profiles. For isolated environments, messaging supports `RabbitMq:VirtualHost`, defaulting to `/`.

## Dynamic access control

Open Administration → Access Control (`/access-control`) to configure permissions separately from login accounts. Select an existing role or create a custom role, select its feature permissions, and save. View, Create, Edit, and Activate/Deactivate are independent capabilities; a mutation capability also requires View for that feature. Only supported actions are offered for read-only features and the organization ledger. The original role settings are seeded once and subsequent restarts preserve saved changes.

Custom roles have a unique name and a fixed account type. The account type determines profile linking and record scope: Teacher types retain coordinator restrictions, Office staff types link to office-staff profiles, and Student types can access only their own portal. Custom names do not expand these record scopes. The built-in Admin role always retains full access for recovery; other built-in roles retain their identities and can have their permissions adjusted. Custom roles can be deactivated and later reactivated. Assign a custom role to a login in Team access after creating it.

Permissions cover academics, students, student attendance, exams, fee collections, employees, payroll, teacher attendance, organogram, expense heads, expense vouchers, organization ledger, devices, team accounts, access control, audit logs, dashboard, and the personal student portal. Create includes recording a new student collection or salary payout; Edit includes marks, attendance registers, photo changes, and payroll corrections. Activate/Deactivate also covers cancellation, publishing/reopening exam results, confirmation of teacher sessions, and voiding expenses. Bulk organization-chart saves check each new, edited, and archived position independently.

`GET /api/access/me` supplies the signed-in account's current grants. `GET /api/access/roles`, `POST /api/access/roles`, and `PUT /api/access/roles/{name}` serve the management module. Updates use revision checks so concurrent edits cannot silently overwrite each other. The frontend filters routes, menus, and action controls using these grants. Every service resolves the current grants through Identity after validating the session, so permission revocation applies to existing access tokens without waiting for expiry. Deactivating a role also revokes its users' refresh sessions. Permission claims supplied in an old token are replaced with the current saved grants.

## Global search

Use the top-bar search or press Ctrl+K (Cmd+K on macOS). Enter at least two characters to search students, teachers and office staff, invoices, academic classes/batches/subjects, exams, and login accounts. Results are grouped by module and limited to five per group. Names can contain English or Bangla text; student, staff, invoice, and subject numbers/codes are searchable. Exact identifiers are ranked first where applicable. On mobile, the search icon opens the same search field.

Selecting a result opens its record directly, including records outside the current list page. Student selection opens a read-only detail card; it does not require Edit access. Academic results select their class and highlight the matching batch or subject. Use Arrow Up/Down and Enter to select results, and Escape to dismiss them.

`GET /api/search?q=...&limit=5` is an authenticated gateway aggregator. It validates the current session, selects sources using the current feature View permissions, forwards the caller's Bearer token, and lets each service enforce its own access rules. Each source executes a bounded database query and returns only record identifiers and display summaries. Student account types search only their own linked student profile and open their personal portal. Broader record-management searches remain unavailable to Student account types. Search responses are not cached, and the UI clears results on account or permission changes.

The gateway uses the same `Jwt` settings as the services; Docker Compose forwards the shared JWT environment to it. Search destinations use `ServiceUrls:{ServiceName}` when configured, otherwise the existing YARP cluster destination. A source timeout or outage preserves results from the remaining permitted sources and is shown in the search panel. Per-service search endpoints validate 2–100 characters, escape SQL wildcard characters, and cap results at five; the gateway never queries service databases directly.

## In-app notifications

The top-bar bell shows the signed-in user's unread count. Open it for recent alerts or choose View all to open `/notifications`. The inbox supports pagination, an unread-only filter, read/unread controls, and Mark all read. Counts refresh when the bell opens or the window gains focus, and every 30 seconds while the page is visible. English and Bangla labels are available.

New activity generates alerts for student creation, invoice creation, payment collection, exam publication/reopening, account/access changes, custom-role updates, expense creation/voiding, and salary payouts. Existing historical records are not backfilled. Alerts contain document references and safe record links; financial amounts, marks, passwords, phone numbers, and device data are excluded. Student recipients open their own portal. Own-account messages are generic and have no management link.

Identity hosts the persistent personal inbox and consumes `NotificationRaised` events through RabbitMQ. Students, Accounts, Exams, and Identity stage these events in a `NotificationOutbox` table inside the same transaction as their domain changes. The dispatcher retries committed events until broker acknowledgement. Stable event identities and a unique `(EventId, UserId)` recipient constraint make redelivery harmless and preserve read state.

Delivery considers active users and roles at processing time. Every inbox query, count, and read-state mutation checks the signed-in user, current feature permissions, and any saved Student-profile binding. Role revocation hides prior messages, and relinking a Student login hides alerts from the old profile. Read/unread state belongs to each recipient. Mark all read uses a server-issued sequence snapshot so alerts arriving afterward remain unread; notification insert transactions serialize sequence allocation to preserve commit order.

The personal API is `/api/notifications`: list, `GET /unread-count`, `PATCH /{id}/read` with `{ "isRead": true }`, and `POST /read-all` with `{ "through": "<snapshot>" }`. These authenticated endpoints return private, non-cacheable responses and accept no recipient user ID. Startup adds the notification and outbox tables without resetting existing records. RabbitMQ must be available for new alert delivery; pending source events remain stored during an outage.

## Audit log

Open Administration -> Audit log (`/audit-logs`; locally `http://localhost:4300/audit-logs`). The paginated history shows the actor, time, module, record reference, and Create, Update, Delete, Activate, or Deactivate action. Select a row for field-by-field before/after values, the record ID, source service, actor role, and correlation ID. Filter by module, action, date range, or a search matching the actor name, record reference/ID, or record type. Displayed times and inclusive date filters use `Asia/Dhaka`. English and Bangla labels are available.

Access requires `audit-log.view`. Admin receives it automatically; other eligible management roles can receive View access through Access Control. Student account types remain limited to their own portal. The API enforces this permission on both the list and individual details, independently of menu visibility. Audit history has no create, edit, or delete API.

Coverage includes academic classes, batches, subjects and routines; students and photo-change metadata; student sessions and attendance; exams and results; invoices and receipts; employees and teaching assignments; payroll and payouts; teacher class attendance; organization positions; expense heads and vouchers; ledger openings; login accounts and role permissions. Device registration is also recorded. Actual deletion records Delete; a record's `IsActive` transition records Activate or Deactivate. Other state changes, including publishing, cancellation, confirmation, and voiding, appear as Update with their changed fields.

The six PostgreSQL services stage sanitized audit events in an `AuditOutbox` within the business transaction. Failed or rolled-back writes leave no committed audit event, and unchanged records produce no event. Devices embeds its registration envelope in the same MongoDB document, keeping the registration and event atomic on standalone MongoDB. Background dispatchers send to a durable Identity queue through RabbitMQ, retaining events even when a source starts before the audit receiver. Identity stores each event ID once. Delivery is asynchronous; refresh the history after a change. Pending events survive service or broker outages and retry when delivery is available.

Audit rows retain the actor snapshot and record identity independently of current users and source records. PostgreSQL triggers reject updates, deletion, and truncation of the central history. Startup adds the audit schema without resetting existing data. Recording starts with new application writes after deployment; existing records are not backfilled, and there is no automatic history purge. Direct database administration writes are outside this application audit pipeline.

Passwords and hashes, tokens, keys, raw photo/image content, and structured contact/identity fields such as phone numbers, email addresses and postal addresses are redacted before leaving the source service and checked again by the central consumer. Names, business references, financial values and exam values remain available to authorized auditors; long field values are limited to 2,000 characters. Free-text notes are retained, so avoid entering credentials there. Session/refresh-token activity, notification read state, outbox delivery state, replicated lookup records, device heartbeats/raw punches, and technical revision-only changes are excluded. Attendance produced from device punches is recorded as a business attendance change with a System actor.

The gateway forwards `GET /api/audit-logs` and `GET /api/audit-logs/{id}` to Identity. List parameters are `page`, `pageSize` (1-100), `from`/`to` (`YYYY-MM-DD`, inclusive Dhaka days), `module`, `action`, `search` (up to 200 characters), and optional `actorId`. List responses omit field values; the detail response contains the sanitized changes. Both endpoints return private, non-cacheable responses.

## Finance

Open `/finance` as an Admin, Accountant, or Office staff user. Search for an active learner by name or student number, select the learner, and create an invoice with an amount in BDT and a due date. The Accounts service verifies the learner with the Students service and keeps a billing identity snapshot. Accountant access to this lookup does not grant access to student contact details, photos, or student management.

Invoices support partial collections by Cash, bKash, Nagad, or Bank. Each payment creates an immutable receipt; resubmitting the same payment request ID and values returns the existing receipt. Overpayments are rejected, and concurrent collections are checked against the invoice revision. Unpaid invoices can be cancelled with a reason; invoices that already have payments retain their payment history and cannot be cancelled.

Use the search, status filter, and pagination to review invoices. Summary amounts cover all matching invoices, exclude cancelled amounts, and retain two decimal places. An invoice with an unpaid balance becomes overdue after its due date in `Asia/Dhaka`. Print an invoice with its collection history or an individual receipt from the selected invoice.

The API remains under `/api/fee-invoices`: list/create, `GET /{id}`, `POST /{id}/payments`, `POST /{id}/cancel`, and `GET /students?search=...`. Configure `ServiceUrls:Students` on Accounts if the Students service is not at the standard development or Docker address. Accounts startup adds the finance schema to an existing local database without deleting invoices. Apply managed migrations before a production rollout.

## Organization income and expense ledger

Finance contains Expense heads (`/finance/expense-heads`), Expense vouchers (`/finance/expenses`), and Organization ledger (`/finance/ledger`). Admin and Accountant users can use these pages. Student payment receipts supply the Student payments income head automatically. Actual salary payout vouchers supply Teacher salary and Office staff salary using the payroll's saved staff type. Invoice amounts and prepared salaries do not create cash movements.

Create custom expense heads such as Rent, Electricity, Internet, Printing, and Maintenance. Record a paid expense with its payment date, head, payee, amount, payment method, description, and optional reference/notes. Student and salary heads are automatic and cannot be used for manual vouchers. Heads can be renamed or deactivated; saved expense vouchers retain their original head name. Incorrect expense vouchers can be voided with a reason, preserving the voucher and who voided it. Voided vouchers are excluded from cash totals. These actions record payments already made; they do not transfer funds.

The ledger offers daily, monthly, yearly, and custom date ranges, payment-method and head filters, running balances, head and method totals, printing, and CSV export. Payments are ordered by payment date with a stable order for entries on the same day. Totals cover the entire matching period, and the running balance includes earlier pages. Printing and exporting include every matching page; if the underlying records change during the export, reload the report and try again.

Opening balance setup records Cash, Bank, bKash, and Nagad balances at the **start** of the chosen date. Those figures replace all earlier cash movements; payments on and after that date are counted once. Choose an opening date and reconciled balances that match the records you want to maintain. Corrections require a reason and the current revision, and the full opening-balance history is retained. Without setup, reports assume a zero starting balance and show recorded movements rather than a reconciled cash position.

For an organization report, closing balance equals opening balance plus receipts minus paid expenses. A payment-method filter uses that method's opening balance. A head-filtered report shows the selected head's income, expenses, and net movement; it does not claim an organization cash balance. Business dates use `Asia/Dhaka`, and amounts retain two decimal places.

Older invoice or payroll paid totals may have no corresponding dated receipt or payout voucher. The report shows these unreconciled amounts separately and never invents dates or counts both the aggregate and its vouchers. Reconcile older amounts into the opening figures or an audited import before using the report as a complete cash position. Cash, Bank, bKash, and Nagad are the existing payment-method buckets; this module is a management cash ledger, not a double-entry general ledger or bank reconciliation system.

The Accounts service owns `/api/ledger/heads`, `/expenses`, `/opening`, and `/report`, forwarded through the existing gateway. Startup adds the ledger schema and automatic heads without replacing existing finance, staff, or attendance records. Financial creation requests use idempotency keys, and concurrent updates are checked against revisions.

## Teachers, office staff and payroll

Open `/staff` as an Admin or Accountant. Register a teacher or office staff member with a staff number, joining date, designation and contact number. Employment type (full-time or part-time) and payment type (fixed monthly salary or per-class/work-session rate) are independent choices for both kinds of staff. These personnel records do not create sign-in accounts; login access is managed through Team access.

Prepare payroll for a selected month. Fixed salary uses the full monthly rate, without automatic proration. Office staff paid per work session use a manually entered count. New per-class teacher payrolls use the server's count of verified completed classes from the teacher class register, and can be prepared after the month ends. The amount is the saved rate multiplied by the eligible count. There is one payroll per person per month; existing manual payrolls retain their original figures.

Prepared payroll keeps the person's name and contract snapshot, so later profile or rate changes do not rewrite payroll history. Before the first payment, an incorrect rate can be corrected with a reason. Counts on manual payrolls can also be corrected; counts sourced from verified classes stay tied to their register records. Once a payment exists, those amounts are locked. Record partial or full payouts using Cash, bKash, Nagad or Bank, and print the saved payslip or an individual payment voucher. Retry IDs and concurrency checks prevent duplicate payouts and overpayment.

Deactivate staff instead of deleting them. Their payroll and payment history remains available, including settlement of existing balances. Payroll payouts are expenses and do not increase the student fee collection totals. Accounts startup adds the staff and payroll tables to the existing database, and the gateway forwards `/api/staff` to the Accounts service.

A teacher can cover multiple class levels and multiple batches within each class. Select the teacher, open Teaching assignments, choose the class levels and their batches, then save all assignments together. Custom academic class names are supported. A selected class with no batches records only the class assignment; it does not assign every batch. Office staff do not have teaching assignments, and a teacher's assignments must be cleared before changing their profile to office staff.

Assignment changes are validated against Academic and saved atomically with the teacher's revision. Existing assignments remain readable for inactive teachers. Assignments describe teaching responsibility; actual classes are recorded and verified separately. The Accounts service forwards the caller's token to the minimal Academic teaching-options endpoint, allowing Accountants to manage assignments without broader Academic management access. Set `ServiceUrls:Academic` on Accounts when using a nonstandard Academic service address.

## Organization organogram

Open Teachers & staff → Organization organogram (`/staff/organogram`) to view reporting positions and their assigned employees. Admin and Accountant users can add positions, choose departments and managers, assign existing staff, and save all structure changes together. Teacher and Office staff users have a read-only view with position information, staff names and staff numbers, without salaries, phone numbers, or payroll data.

Add positions manually or load the editable starting template. The template is a draft until Save all changes is used; it does not create employees or assume the organization's real reporting relationships. A position can be vacant, and an employee may hold more than one position. Search and branch controls help navigate the chart. Printing includes the complete saved active hierarchy, regardless of collapsed branches.

Archive saved positions instead of deleting them. Reassign or archive active children before archiving their manager's position. An existing assignment to an inactive employee remains visible with an inactive label, while new assignments require active staff. Position titles and reporting lines are independent of payroll contracts and Academic's batch-coordinator assignments.

The server validates the complete hierarchy, rejecting missing parents, reporting cycles, excessive depth, and omitted existing positions. All changes commit atomically against one organization revision. A saved request key can be retried safely, and a later edit is preserved when an earlier request is replayed. Each successful change records who saved it and when. Schema initialization adds the chart tables without replacing staff or financial records.

## Teacher class attendance

Open `/staff/attendance` from Teacher class attendance, or follow its link from the Staff page. Schedule a dated class with an active teacher, an explicitly assigned batch, its class level and subject, and local start/end times. Class and batch names come from Academic. Recurring routines currently contain teacher names rather than staff IDs, so dated register entries are scheduled explicitly.

A coordinator records Present, Late, Absent or Cancelled and may enter the arrival time and notes. Present/Late alone records attendance. After the scheduled class ends, use Confirm completed to verify that teaching was delivered. The register keeps who scheduled, marked, confirmed or reopened the entry and when. Classes on future dates cannot be marked present/absent, and completion can only be confirmed after the scheduled end time. Unmarked classes remain pending instead of becoming absent automatically.

Admin and Accountant users can manage the register. Teacher users can manage only batches for which Academic names them as coordinator. Their directory, options and register responses contain no salary or contact fields. Student attendance and its existing permissions remain separate. Use month, teacher, batch and status filters to view history and print a monthly register.

For a per-class teacher, payroll preview shows verified completed classes and pending entries. Finish attendance and confirmations before preparing a past month's payroll. Only audited Present/Late entries confirmed as completed are counted. Preparing payroll claims those classes and locks that teacher's register month in the same transaction, preventing duplicate pay or later changes to the count. Fixed-salary payroll and office work-session counts keep their existing rules. Inactive teachers retain their class history and earned balances.

Before payroll preparation, a confirmed entry can be reopened with a reason for correction. Teacher profiles with register history keep their teacher type and joining date so that earned classes remain attributable to the same employment record. Staff, attendance and payroll revisions protect simultaneous editing and preparation. All business dates and class times use `Asia/Dhaka`.

> The development database lifecycle uses `EnsureCreated`, not EF migrations. Startup compatibility steps add user-access columns, linked-profile indexes, administration revisions and refresh-token schema to an existing local `identity_db`; they do not replace managed schema migrations or add unrelated changes such as the unique email index. Reset a disposable local database or apply proper EF migrations before upgrading a persistent deployment.

## Status / next steps
Fully worked: Attendance, Devices, Students->Attendance event sync, gateway, compose, Angular attendance feature.
Finance supports student invoices, partial payments, immutable receipts, overdue balances and cancellation of unpaid invoices.
Teacher and office staff management supports independent employment/payment types, monthly payroll, payouts and printable vouchers.
Not done yet: FluentValidation pipeline behavior (validators exist but are not wired into MediatR),
EF migrations (dev uses EnsureCreated), transactional delivery for remaining legacy integration events (notifications and audit logs already use durable outboxes), Academic timetable -> auto-generate ClassSessions,
Payment reversals for student receipts and salary payouts, Notification service (SMS to guardians), absent-marking job at session end,
real device adapters (ZKTeco ADMS push / SDK bridge). Run `scripts/create-solution.sh` to regenerate the solution, restore, build, and test it.
