# MASTER database integration

## Local database

- SQL Server: `localhost`
- Database: `ContractManagement_Master`
- Authentication: Windows integrated authentication
- Configuration key: `ConnectionStrings:MasterDatabase`
- Schema: 60 tables and 659 columns, without seed data or physical foreign keys.

The local connection is configured in the ignored API `appsettings.Development.json`.
For another machine, set that key locally or supply the environment variable
`ConnectionStrings__MasterDatabase`. The tracked `appsettings.json` leaves it empty.
No SQL password is needed for this local connection.

## Source files

`MasterDB-Optimize_v1.sql` is the base schema (the final supplied version). A new database is
`MasterDB-Optimize_v1.sql` followed by every numbered script `001`…`028` in order; that set
produces exactly the schema of the current MasterDB.
The application connection name remains `ConnectionStrings:MasterDatabase`.

`Master_Database_HuongDan.docx` is the supplied reference document. Its proposed
workflows and example statuses are guidance, not seeded database values.

## Initialize a new database

From `Source` in PowerShell:

```powershell
.\scripts\Initialize-MasterDatabase.ps1
```

The importer creates a separate database if absent, refuses a database containing
tables, executes the DDL in one transaction, and verifies the 60-table count.
It neither upgrades an old database nor copies legacy data. A failed import rolls
back the schema transaction; a newly created empty database may remain.

## Application integration

- Domain entities: `ContractManagement.Domain/Entities/Master`.
- SQL mapping: `ContractManagement.Infrastructure/Persistence/Master/MasterDbContext.cs`.
- Registration: `AddMasterDatabase(builder.Configuration)` in API `Program.cs`.
- Design-time factory: `MasterDbContextFactory`.
- Readiness: `GET /health/master` returns 200 with `Ready`, or 503 with
  `Unavailable` when the configuration is absent or the checked schema is unavailable.
  It checks `CONTRACT_DOCUMENTS`, `EMPLOYEE` and `TENANT` without exposing credentials.

Mapping was reverse engineered from the initialized SQL Server database, with
no connection string embedded in generated code. The one keyless join table,
`EMPLOYEE_DEPARTMENT`, has a unique, non-null `(employee_id, department_id)` pair.
`MasterDbContext.cs` (`OnModelCreating`) uses that pair as its EF tracking key; it does not add a
physical primary key. No foreign-key relationships have been invented.

Do not run legacy migrations, `EnsureCreated` or `Migrate` against MASTER.
The supplied SQL is the schema baseline. Future schema changes need a deliberate
upgrade script or a separately reviewed migration baseline.

## Internal workspace

The internal draft workflow now runs directly on MASTER. See
[INTERNAL-WORKSPACE.md](../../../INTERNAL-WORKSPACE.md) for initialization,
credentials, run commands, permissions, storage and verification.
`001-internal-drafts.sql` upgrades the version pointer to BIGINT, adds a unique
employee username index, and filters the unique customer email index to non-null values.
`002-contract-review.sql` adds the customer review flow (CONTRACT_REVIEW_REQUEST, SMS_OUTBOX,
SMS_PROVIDER_CALLBACK, review columns, document status 0..7 and foreign keys); 63 tables / 724 columns after it.
`003-template-fields.sql` (owned by Hoang) adds CONTRACT_TEMPLATE_FIELDS when missing. CONTRACT_DOCUMENT_ITEMS and CONTRACT_DYNAMIC_VALUES
are created by `001-internal-drafts.sql`.
`004-employee-admin.sql` makes employee email / phone / personal identifier filtered-unique, drops the
display-name unique constraint, adds `employee_must_change_password`, and adds the `employee.manage`
permission with the `INTERNAL_ADMIN` role for account administration.
`005-department-roles.sql` seeds the 5 departments of `Artifacts/Sql/seed-masterdb.sql` (same codes and ids), adds
`DEPARTMENT.department_staff_role_id` / `department_manager_role_id` / `department_manager_employee_id` (one manager per
department, one department per employee), the per-page permissions and a staff + manager role per department, and moves
the `CONTRACT_INTERNAL_CHECK` step from the retired `INTERNAL_OFFICE` role to Ban Giám Đốc (`INTERNAL_ADMIN`).
`010-demo-template.sql` inserts the demo template `INTERNAL_DEMO_V1` (Hoang's former `--seed-internal` bootstrap content):
CONTRACT_TEMPLATE plus 18 fields and 3 empty terms in CONTRACT_TEMPLATE_FIELDS (data type `TERM`, label = title,
extra_options = default content). A template with no stored files is read straight from these rows.
`011-customer-electronic-signing-otp.sql` (Nhat's branch, formerly `003-customer-electronic-signing-otp.sql`) adds
CONTRACT_CUSTOMER_OTP_CHALLENGE, the OTP a customer confirms when signing a contract electronically.
`012-comment-sections.sql` adds `CONTRACT_NEGOTIATION_COMMENT.contract_negotiation_comment_section`: a customer comment / change
request is about one term (`..._termid`, as before) or one other section (PARTIES, DATES, ITEMS, PAYMENT); neither is a general comment.
`013-scan-hardening.sql` clears the full OCR text kept in OCR_JOB.ocr_text (only search keywords are kept) and allows
keyword type 5 (Email) in CONTRACT_SCAN_KEYWORD. Run it after 006-009.
`014-self-service-file-keys.sql` renames the file-key permission: employees now set, change and reset their own key
("Key của tôi": login password and an emailed code), and `system.encryption_key.manage` only lists, reopens old files
for and revokes keys. No schema change. Run it after 007 and 008.
`015-seed-employee-roles.sql` gives the seeded accounts their roles (EMPLOYEE_ROLE): `seed-masterdb.sql` only places
them in departments, so on a new database nobody, not even sysadmin, has a permission or can open "Nhân viên & phân quyền".
Managers (sysadmin, test.manager, head.*) get their department's manager role, the others its staff role; employees
who already have an active role are left alone. It also migrates assignments to retired roles such as `INTERNAL_OFFICE`.
Run it after the seed, 005, and 006.
`016-customer-owner.sql` adds the sale who looks after each customer (`CUSTOMER.customer_owner_employee_id`) and the
permission `customer.manage.all` (HCNS, Ban Giám Đốc): sales manage their own customers, HCNS and BGD all of them. Run after 005.
`017-customer-file-keys.sql` adds CUSTOMER_ENCRYPTION_KEY and CUSTOMER_FILE_KEY: a customer sets their own key on the portal
and opens the scans of their contracts (accepted paper-signing evidence, and old paper scans confirmed for them or whose
OCR tax code, phone or email match theirs). Run after 008.
Two optional helpers, not part of the schema: `demo-scan-contracts.sql` adds 4 demo customers and contracts (1001-1004)
to try the paper-signing scan flow, on a test database only (it stops if those ids hold other data);
`report-scan-duplicates.sql` lists scans stored more than once before 013 refused duplicates (read only).
The schema is database first: the application never applies these scripts. Run them manually and
idempotently (SSMS, or `sqlcmd -I` so QUOTED_IDENTIFIER is on for the filtered indexes).
Employees, roles, permissions, customers and the `CONTRACT_INTERNAL_CHECK` approval workflow
are also inserted directly in the database.

## Legacy scope

Existing legacy controllers,
services, login/RBAC, central database and tenant provisioning still use their
legacy contexts and schema. They are not compatible merely by changing their
connection strings. Their migration requires implementing the new workflows,
including document/version handling, permissions and tenant database resolution.
Legacy data has not been migrated.

MASTER currently contains sensitive records for multiple business areas and has
no database foreign keys. New endpoints must enforce authorization and data scope
explicitly; entity mapping alone supplies neither.

`026-remove-quotation-workflow.sql` retires the standalone quotation tables. Quotes now use Excel files saved as shared documents, versions, review links and comments. Run after backing up any quotation data that must be retained. It does not remove legacy `tbl_Quotation` tables.
`027-quotation-draft-customer-optional.sql` makes the quotation document's customer optional for drafts and adds hidden internal document type 99 for Hành chính-managed Excel quotation templates. Run after `020-document-categories.sql` and before using the quotation-template screens.

## Verification

From `Source/Backend`:

```powershell
$env:CONTRACK_MASTER_TEST_CONNECTION = 'Server=localhost;Database=ContractManagement_Master;Integrated Security=True;TrustServerCertificate=True'
dotnet test ContractManagement.Tests/ContractManagement.Tests.csproj --filter FullyQualifiedName~MasterDatabaseTests
```

Tests verify the 60-table/659-column EF model, missing configuration behavior,
live column names, SQL reads for every table and a department insert with database
defaults followed by rollback. Without the environment variable, the live test is
explicitly skipped. The live test was executed locally and all three tests passed.
The running API also returned `{"status":"Ready"}` from `/health/master`.
`018-contract-number-rules.sql` adds per-owner contract number formatting rules and counters, plus `AllocateFormattedContractNumber`. Run after 008.
`019-template-parent.sql` adds `CONTRACT_TEMPLATE.parent_template_id`: a child template (appendix, handover, receipt, payment request) attached to a contract template. Run after MasterDB-Optimize_v1.sql and 001.
Run the numbered scripts with `sqlcmd ... -f 65001 -i <file>`: without `-f 65001` sqlcmd reads these UTF-8 files as Windows-1252 and stores Vietnamese text garbled ("Táº¡o" instead of "Tạo").
`020-document-categories.sql` adds `DOCUMENT_CATEGORY`: the document types (contract, appendix, handover…) with their own sending rules; Hành chính adds more on the Loại văn bản page. Run after 019.
`021-contract-format.sql` adds `CONTRACT_FORMAT_SETTING`: one row with the company contract print format (font, sizes, margins, line spacing) set on the Định dạng hợp đồng page. Run after 020.
`025-remove-accounting.sql` removes the accounting department (KTTC), its two roles (INTERNAL_FINANCE, INTERNAL_FINANCE_MANAGER), the permissions only they had (finance.manage, payment.approve) and the accounting accounts; their support tickets move to Hành chính - Pháp chế. Payment tracking is not part of it and stays. Run last; safe to run again.
`026-document-number-code.sql` adds `DOCUMENT_CATEGORY.number_code` (KD, PL, BB, BL, DN, CV) and `CONTRACT_NUMBER_COUNTER.document_type` (key: year + type; old rows stay as type 0); company contract numbers become `DTC-{type}-{yyyyMMdd}-{nn}`, counted per type and year; company and customer numbers both have at least two digits (01, 02… 10, 100). Run after 018 and 020; the backend needs the column. Safe to run again.
`027-payment-due-backfill.sql` fills the due date of payments counted from the signing date, for contracts signed by both sides before the backend calculated it (screen Theo dõi sau ký). Only updates rows without an anchor date; no new table or column. Run after 026. Safe to run again.
`028-paper-copies.sql` adds six columns to `CONTRACT_DOCUMENTS` for contracts signed on paper: copies printed, copies the customer must return, copies sent and returned with their dates (totals only, no history). The backend needs the columns. Run after 027. Safe to run again.
`029-paper-return-deadline.sql` adds two columns to `CONTRACT_DOCUMENTS`: the days Hành chính expects the paper copies back after sending them (empty = 7; overdue contracts are flagged on Bản ký giấy and notified to Hành chính) and the papers sent with the contract (JSON list). The backend needs the columns. Run after 028. Safe to run again.
`030-document-number-vietnamese-code.sql` changes the type codes in company contract numbers to Vietnamese ones: HĐKT (contract), PLHĐ (appendix), BBBG (handover record), BLTT (receipt), ĐNTT (payment request), CVXP (penalty letter), e.g. `DTC-HĐKT-20261223-01`. `CONTRACT_DOCUMENTS.contract_document_code` and `DOCUMENT_CATEGORY.number_code` become `nvarchar` to keep the Đ, and the numbering procedure is recreated with Unicode codes. Numbers already issued keep theirs; each type's counter carries on. Only the codes 026 set are changed. Run with `sqlcmd -I -f 65001` after 026; the backend needs it (without it a new number is saved as `DTC-H?KT-…`). Safe to run again.
`031-director-permissions.sql` gives Ban Giám Đốc (`INTERNAL_ADMIN`) Hành chính's screens: signed paper copies (view, file, review), scanned contracts (view, upload, confirm), contract search, templates and document types, the contract audit, products and every draft. It leaves out `legal.manage` (switches to Hành chính's menu), `contract.check` and `draft.write` (both change the director's own contract flow). Run after 005 and 016; the director signs in again to get them. Safe to run again.

`032-customer-contact-group.sql` adds `customer_party_type` (PERSON, BUSINESS, GROUP), `customer_group_name` and `customer_contact_title` to `CUSTOMER`. The customer account is the contact person (Người liên hệ): it signs in to the portal and gets the review link and the OTP, but is never written into a contract. Bên A names the chosen company (`CUSTOMER_BUSINESS`) and its representative. A GROUP (Tổng công ty) has a group name and its companies are its legal entities. Existing customers become BUSINESS when they have a legal entity, PERSON otherwise. Run it before starting a backend that maps these columns: without them every customer query fails.

`033-customer-business-bank-details.sql` adds the rest of the Bên A block to `CUSTOMER_BUSINESS`: the representative's title, fax, bank account number and bank name (all optional). They fill `{{CUSTOMER_CONTACT_TITLE}}`, `{{CUSTOMER_FAX}}`, `{{CUSTOMER_BANK_ACCOUNT_NUMBER}}` and `{{CUSTOMER_BANK_NAME}}` when a company is chosen for a contract. Run it before starting the backend.

`034-customer-person-holder.sql` splits a person customer like a company: the account (name, login phone, email, `customer_contact_title`) is the contact person who gets the review link and OTP, and the new `customer_holder_*` columns (name, phone, email, bank account, bank) are who Bên A names in the contract; address and personal tax code stay in their columns. Empty columns (older customers) mean the contact person is also the holder. Run it before starting the backend.

`035-director-tickets.sql` adds the permission `ticket.oversee` and gives it to Ban Giám Đốc (`INTERNAL_ADMIN`): the Ticket khách hàng screens, with every ticket customers sent, the right to assign, handle and transfer it like a department head, and to delete it (status `Deleted`, who and when in `TICKET_HISTORY`; no row is removed). No new table or column. Run after 031, and again whenever 005 is run again (005 removes permissions it does not list); the director signs in again to get it. Safe to run again.

`036-acceptance-record-type.sql` adds the document type "Biên bản nghiệm thu" (number code BBNT, e.g. `DTC-BBNT-20261207-01`), a document that follows a signed contract like an appendix, a handover record or a payment request. A signed contract's "Tạo văn bản phụ thuộc" lists every active template of a type other than Hợp đồng and Báo giá; the document it makes prints the contract's number, name, signing date, value and items (`{{PARENT_CONTRACT_NUMBER}}`, `{{PARENT_CONTRACT_NAME}}`, `{{PARENT_SIGN_DATE}}`, `{{PARENT_SIGN_DATE_TEXT}}`, `{{PARENT_TOTAL_AMOUNT}}`, `{{PARENT_TOTAL_AMOUNT_WORDS}}`, `{{PARENT_ITEM_LIST}}`), a payment request also its instalment (`{{MILESTONE_TITLE}}`, `{{MILESTONE_PERCENT}}`), and every document its own date in words (`{{EFFECTIVE_DATE_TEXT}}`). These are stored in the draft's content; no table or column. Safe to run again.

`038-notes-4000.sql` widens every column that holds a note, reason or message (ticket history, final-version approval, customer review, version change note, customer vault, replaced signed copy, old paper contract) to 4000 characters. The version change note becomes `NVARCHAR(MAX)` because the backend puts a `[WORKING]` marker in front of it. Data is not changed. Run it before starting the new backend: a longer note would otherwise make the action fail.
