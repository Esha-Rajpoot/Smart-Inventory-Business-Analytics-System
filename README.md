# Smart Inventory & Business Analytics System

A web-based inventory management and business analytics system developed as a university OOP project. It helps authorized staff manage catalog items, suppliers, purchases, stock batches and sales, while giving administrators operational and financial summaries.

## Technologies

- C# and ASP.NET Core MVC on .NET 10
- Entity Framework Core 10 with Microsoft SQL Server
- ASP.NET Core Identity for users, password hashing, cookies and roles
- Razor views with HTML, CSS, Bootstrap 5 and JavaScript
- xUnit v3 and ASP.NET Core MVC testing utilities
- .NET User Secrets for local SMTP and setup credentials

The project uses the SQL Server EF Core provider and Identity EF Core packages. It does not require a separate charting or email-provider package; the simple chart is rendered in the page, and SMTP uses the existing provider-neutral email abstraction.

## Features

- **Authentication:** public registration creates Staff accounts; Identity validates passwords and prevents duplicate email addresses. Accounts must verify email and receive approval before protected access.
- **Email OTP:** secure one-time verification codes are sent through configurable SMTP. Codes expire after 10 minutes, can be used once, and have failed-attempt and resend limits.
- **Staff approval:** Admin and Super Admin review pending Staff applications. Approval activates the account; email verification alone does not grant access.
- **Product and Category Management:** authorized administrators can list, search, add, edit and deactivate catalog records. Product names are unique within a category.
- **Supplier Management:** authorized administrators can search, filter, add, view, edit, deactivate and reactivate suppliers. Supplier names are normalized and protected by a database unique index, including inactive suppliers.
- **Purchase Management:** administrators record purchases from active suppliers and products. A recorded purchase creates purchase details and stock batches.
- **Inventory Management:** read-only product and batch stock views aggregate `StockBatch.QuantityAvailable`. Purchase details are not added a second time.
- **Sales Management:** approved users with sales permission record sales against selected stock batches. The system validates available quantities and deducts from the selected batch.
- **Dashboard:** operational summaries include product, supplier, stock and low-stock information. Financial dashboard data is protected by the analytics policy.
- **Business Analytics:** administrators view sales and purchase summaries, recent transactions, daily sales totals and product-level inventory information.
- **Reports:** administrators can filter sales and purchase reports by date and view current inventory status. Browser print styling is provided.
- **Alerts:** approved users with inventory access can view low-stock and out-of-stock products. Alerts are displayed in the application; this is not an email or scheduled notification service.
- **Audit logging:** selected administrative, catalog, supplier, purchase, sale and Staff approval changes are recorded with actor, action, record and timestamp information. Sensitive credentials and OTP values are excluded.
- **User Management:** Super Admin-only account and role administration, including activation controls and audit records.

## Roles and permissions

There are exactly three application roles: **Super Admin**, **Admin** and **Staff**. Server-side authorization policies protect controllers and actions; navigation visibility is only a convenience and is not the security boundary.

| Role | Main access |
| --- | --- |
| Super Admin | All implemented modules, user and role management, Staff approvals, and application administration. |
| Admin | Product/category and supplier management, purchases, sales, inventory, alerts, Staff approvals, analytics and reports. Cannot assign user roles or manage Super Admin accounts. |
| Staff | Dashboard, product and inventory viewing, sales recording and stock alerts. Cannot manage catalog, suppliers, purchases, users or administrative settings. Financial analytics and reports are restricted. |

Staff access to protected application areas requires the account to be approved. A newly registered Staff account remains inactive and pending after email verification until an administrator approves it.

## Database

The application uses SQL Server through `ApplicationDbContext` and EF Core migrations. The main business entities are:

- `Category` → many `Product` records
- `Product` → many `StockBatch` records
- `Supplier` → many `Purchase` records
- `Purchase` → many `PurchaseDetail` records
- `Sale` → many `SaleDetail` records
- `StockBatch` → purchase details and sale details
- Identity users → purchases, sales, audit logs and email verification OTP records
- ASP.NET Core Identity user and role tables

Historical purchase and sale references use restrictive delete behavior. Stock is read from batch quantities; sales reduce the quantity of the selected batch. Monetary fields use decimal precision configured in the EF model.

The repository contains these migration source files, in order:

1. `20261129130400_InitialDatabaseFoundation`
2. `20261129145655_AddOtpFailedAttemptLimit`
3. `20261130180835_EnforceProductNameUniqueWithinCategory`
4. `20261203142904_AddStaffApprovalWorkflow`
5. `20261203205656_AddSupplierNormalizedName`
6. `20261203221527_AddPurchaseSubmissionKey`

Migration files in the repository do not prove that a particular database has applied them. Verify the target database and take a backup before applying pending migrations. No migration was applied during this project verification. The current live migration history could not be checked because SQL Server at `localhost` was unreachable from the verification environment.

## Installation and local setup

### Prerequisites

- .NET 10 SDK
- Visual Studio 2022 with the ASP.NET and web development workload, or Visual Studio Code with the C# tooling
- A reachable Microsoft SQL Server instance and a database login (Windows Authentication is used by the current local Development configuration)
- Git, if cloning the repository

### Clone and open the project

Replace `YOUR_REPOSITORY_URL` with the URL for the group's GitHub repository:

```powershell
git clone YOUR_REPOSITORY_URL
cd "smart inventory"
code .
```

If the cloned folder has a different name, change to that folder instead. The main project is `smart inventory.csproj`.

### Configure the Development database

The project already has a `UserSecretsId`, so `dotnet user-secrets init` is not needed. From the project directory, store the local connection string outside the repository (adjust the server and database if your local SQL Server differs):

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Database=SmartInventoryDB;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true"
```

Alternatively, configure `ConnectionStrings:DefaultConnection` in your own local `appsettings.Development.json`. Do not commit machine-specific Development settings. Use Windows Authentication where available; do not put database passwords in source files.

Restore dependencies and the repository's local EF command-line tool:

```powershell
dotnet restore
dotnet tool restore
```

Check migration state and back up the target database before applying migrations. When the database is confirmed to be the intended Development database and pending migrations are approved, apply them with:

```powershell
dotnet ef database update -- --environment Development
```

This command changes the database schema. Do not run it against a shared or production database without authorization and a verified backup.

### Configure SMTP using .NET User Secrets

SMTP settings use the `EmailSmtp` configuration section. For Gmail, the current recommended settings are host `smtp.gmail.com`, port `587`, TLS enabled, and the Gmail address plus an App Password. Set each value locally; never add credentials to `appsettings*.json`, source control, or this README.

```powershell
dotnet user-secrets set "EmailSmtp:Host" "smtp.gmail.com"
dotnet user-secrets set "EmailSmtp:Port" "587"
dotnet user-secrets set "EmailSmtp:UserName" "YOUR_GMAIL_ADDRESS"
dotnet user-secrets set "EmailSmtp:Password" "YOUR_GMAIL_APP_PASSWORD"
dotnet user-secrets set "EmailSmtp:FromAddress" "YOUR_GMAIL_ADDRESS"
dotnet user-secrets set "EmailSmtp:FromName" "Smart Inventory"
dotnet user-secrets set "EmailSmtp:UseSsl" "true"
```

Replace the sample values in your local terminal. Do not paste an App Password into chat or commit it. Gmail may require two-step verification and an App Password. Other SMTP providers can be used by changing the configuration values; OTP logic uses the `IEmailSender` abstraction.

### Initialize the first Super Admin

Public registration cannot create elevated roles. A designated operator can configure the one-time setup values locally, then run the controlled initialization command:

```powershell
dotnet user-secrets set "SuperAdminSetup:Email" "ADMIN_EMAIL"
dotnet user-secrets set "SuperAdminSetup:FullName" "ADMIN_NAME"
dotnet user-secrets set "SuperAdminSetup:Password" "A_STRONG_LOCAL_PASSWORD"
dotnet run -- --initialize-super-admin
```

Use a unique password that meets the Identity policy (at least 12 characters with uppercase, lowercase, numeric and symbol characters). The initializer is designed to reuse an account matching the configured email when appropriate, preserve that account's password, and avoid modifying unrelated accounts. Keep setup credentials in User Secrets and remove them when no longer needed.

### Run the application

From the project directory:

```powershell
dotnet run
```

Open the HTTP or HTTPS address printed by ASP.NET Core. On a fresh database, role seeding and the approved database migrations must be completed before using authenticated features. Registering publicly creates a Staff account; complete email verification and wait for administrator approval before testing protected Staff access.

## Tests and verification

The automated test project is `Tests/SmartInventory.Authentication.Tests.csproj`. It covers authentication and authorization, role and Staff approval workflows, catalog and supplier management, purchases, sales, inventory, dashboard analytics, reports, alerts, and SMTP sender behavior. Most database-backed service tests use EF Core InMemory and a fake SMTP transport. These tests do **not** replace integration tests against SQL Server or a real SMTP inbox.

Most recent verification in this workspace (December 4, 2026):

- Automated tests: **81 passed, 0 failed, 0 skipped** from a fresh isolated test build.
- EF model snapshot: **no pending model changes**.
- Build: isolated output build **succeeded with 0 warnings and 0 errors**. The regular build output was locked because an application process was already using the generated executable; stop that process and rerun `dotnet build` for a standard local build. The isolated test-project build had 45 xUnit analyzer warnings and 0 errors.
- Live SQL Server: **not verified** in this run. Both SQLCMD and EF Core reported that `localhost` could not be reached, so the applied migration history and live data were not confirmed.
- No migrations or database updates were run as part of this verification.

To run the automated suite:

```powershell
dotnet test Tests\SmartInventory.Authentication.Tests.csproj
```

## Known limitations and remaining setup

- The Settings navigation destination is still a placeholder; settings administration is not implemented as a separate module.
- SQL Server connectivity and applied migration history depend on the local machine and were unavailable during the latest verification.
- Real SMTP delivery depends on valid provider credentials configured locally. The automated tests use a fake transport; this final verification did not send a live email. A prior project check reported successful real Gmail delivery, but it was not repeated in this audit.
- Current automated service tests do not prove every workflow against a live SQL Server instance. Manually exercise registration/OTP, Staff approval, role restrictions, catalog and supplier operations, purchase-to-stock creation, sales-to-stock deduction, filters, and report printing in a configured Development environment.

## Project structure

- `Controllers` — MVC controllers for account, catalog, purchase, sales, inventory, Staff approvals and workspace pages.
- `Models/Entities` — catalog, supplier, stock, transaction, audit and OTP entities.
- `Models/Identity` — custom Identity user and Staff approval status.
- `ViewModels` — validated form and page display models.
- `Views` — Razor pages and shared layouts.
- `Data` — `ApplicationDbContext` and database configuration.
- `Migrations` — EF Core schema migration source and model snapshot.
- `Services` — Identity, email, catalog, supplier, purchase, sales, inventory, dashboard, report and alert workflows.
- `Authorization` — role names, policy names and Staff approval authorization requirement.
- `Configuration` — SMTP options and application role configuration.
- `wwwroot/css`, `wwwroot/js`, `wwwroot/images` — frontend assets.
- `Tests` — automated authentication, authorization and module tests.

