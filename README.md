<div align="center">

# البركة · Al Baraka

**An Arabic-first online store for groceries and pharmacy requests, built with ASP.NET Core MVC.**

A backend-focused project: safe checkout, weight-based pricing, promotions, refunds, role-based staff tools and strong security defaults.

![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet&logoColor=white)
![ASP.NET Core MVC](https://img.shields.io/badge/ASP.NET%20Core-MVC-512BD4)
![EF Core 9](https://img.shields.io/badge/EF%20Core-9.0-512BD4)
![SQL Server](https://img.shields.io/badge/SQL%20Server-CC2927?logo=microsoftsqlserver&logoColor=white)
![Identity](https://img.shields.io/badge/ASP.NET%20Core-Identity-512BD4)
![xUnit](https://img.shields.io/badge/tests-xUnit-5C2D91)
![Arabic RTL](https://img.shields.io/badge/UI-Arabic%20RTL-146b49)

[Highlights](#highlights) · [Features](#features) · [Architecture](#architecture) · [Security](#security) · [Run locally](#run-locally)

</div>

---

## Overview

Al Baraka is a right-to-left storefront for everyday products. Customers browse and search the catalog, buy items by piece or by weight, check out with cash on delivery, download an Arabic PDF invoice, and send pharmacy requests with a prescription photo. Staff run orders, payments, refunds, promotions and reports from an admin area with fine-grained roles.

## Highlights

- **Checkout that never double-charges.** Serializable transaction, prices re-checked on the server, checked decimal math, and a per-user idempotency key so a retried request creates one order.
- **Weight-based pricing.** Minimum, maximum and step per product, price tiers that never overlap, and an optional cutting fee stored on the order line.
- **Money flows you can audit.** Cash-on-delivery collection, refunds, coupons and student discounts share one promotion engine; every sensitive action goes to an audit log.
- **Layered roles.** Customer, order operations, operations admin, admin and super admin, each mapped to permission policies.
- **Security by default.** CSP with per-request nonces, `__Host-` cookies, rate limits, anti-forgery, ownership checks, and private storage for prescriptions.

## Features

| For | What they can do |
|---|---|
| **Customers** | Browse featured products and categories, search, keep favorites (guest favorites merge on sign-in), cart, saved addresses, cash-on-delivery checkout, order history and PDF invoices |
| **Pharmacy** | Send up to 25 medicine lines or a prescription (JPEG, PNG, WebP or PDF), as a guest or signed in; follow request status |
| **Students** | Private student verification with a limited number of discounted uses |
| **Order staff** | Order inbox with notifications, allowed status transitions, payment collection |
| **Admins** | Products, images, weight settings and tiers, categories, coupons, refunds, reports by Cairo business day, pharmacy requests, audit log |
| **Super admin** | Create staff accounts (temporary password must be changed on first sign-in), lock and unlock them |

## Architecture

One ASP.NET Core MVC application plus an xUnit test project.

```mermaid
flowchart LR
    B[Browser] --> C[Controllers<br/>public + Admin area]
    C --> S[Services<br/>checkout, pricing, promotions,<br/>refunds, reports, uploads]
    S --> D[AppDbContext<br/>EF Core 9]
    D --> DB[(SQL Server)]
    S --> P[QuestPDF<br/>Arabic invoices]
    C -.-> R[(Redis<br/>optional sessions)]
```

| Folder | Content |
|---|---|
| `Controllers/` | Storefront, account, cart, checkout, orders, favorites, addresses, notifications, pharmacy, students |
| `Areas/Admin/` | 13 admin controllers: orders, products, weight tiers, categories, coupons, refunds, reports, students, audit, staff accounts |
| `Services/` | Business logic: checkout, cart, pricing, promotions, refunds, order lifecycle, reports, file uploads, email, PDF |
| `Data/`, `Models/`, `Migrations/` | DbContext with indexes and check constraints, entities, EF Core migrations |
| `tests/EcommerceApp.Tests/` | xUnit tests |

## Security

- ASP.NET Core Identity with password rules, lockout, unique emails, email confirmation, password recovery and email two-factor sign-in.
- Ownership checks on addresses, carts, orders, invoices, notifications and pharmacy files; another user's attachment returns `404`.
- Anti-forgery on every form and AJAX call; `__Host-` cookies that are `HttpOnly`, `Secure` and `SameSite=Lax`.
- Rate limits for the whole site, sign-in and uploads, partitioned by user or IP.
- HTTPS, HSTS in production, CSP with nonces, and strict referrer, framing and permissions policies.
- Uploads checked for size, extension and file signature, saved under generated names outside `wwwroot`, with optional malware scanning.
- Database constraints, unique and filtered indexes, and row-version concurrency on records staff edit.
- No credentials in the repository: secrets come from User Secrets or environment variables.

## Tech stack

| Area | Technology |
|---|---|
| Runtime | .NET 9 (SDK pinned in `global.json`) |
| Web | ASP.NET Core MVC, Razor, Areas, rate limiting, health checks (`/health/ready`) |
| Data | Entity Framework Core 9, SQL Server, optional Redis for sessions |
| Identity | ASP.NET Core Identity, SMTP email |
| Front end | Bootstrap 5.3 RTL, Bootstrap Icons, jQuery validation, local Cairo font |
| Documents | QuestPDF |
| Tests and CI | xUnit, `WebApplicationFactory`, EF Core InMemory, SQL tests on LocalDB, GitHub Actions, Dependabot |

## Run locally

**Requirements:** .NET 9 SDK, SQL Server or LocalDB, and a trusted dev certificate (`dotnet dev-certs https --trust`).

```bash
git clone https://github.com/Ahmed15109/SOUQ-Ecommerce.git
cd SOUQ-Ecommerce
dotnet tool restore
dotnet restore EcommerceApp.sln --locked-mode

dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your local connection string>"
dotnet ef database update --project EcommerceApp.csproj

dotnet run --project EcommerceApp.csproj --launch-profile https
```

Open `https://localhost:7038`.

<details>
<summary>Optional settings</summary>

| Key | Purpose |
|---|---|
| `SuperAdmin:Email`, `SuperAdmin:Password` | Create the first super admin (Development seeds roles on startup) |
| `Email:*` | SMTP for confirmation, recovery and two-factor email |
| `ConnectionStrings:Redis` | Store sessions in Redis |
| `Uploads:RequireMalwareScan` and scanner command | Scan uploads with an external tool |
| `Students:FingerprintKey` | Required in Production: a persistent 32-byte base64 key for student data |

There are no default admin credentials in the repository.

</details>

## Testing

```bash
dotnet test EcommerceApp.sln --configuration Release
```

About 110 test methods cover application smoke tests (security headers, private file paths, rate-limit partitions), pricing and weight tiers, EF Core model rules such as cart uniqueness and idempotency indexes, validation, pagination and Arabic PDF output. SQL tests create randomly named LocalDB databases on Windows.

## Next steps

- Load and failover tests on production-sized SQL Server and Redis.
- Containerized local setup and a documented deployment path.
- Metrics and tracing next to the readiness check.
- Move the remaining UI text into resource files, and add accessibility and RTL regression tests.

## License and contact

No open-source license is included, so all rights are reserved. Bundled libraries and fonts keep their own licenses.

Designed and built by **Ahmed Abdelmonem**: [GitHub](https://github.com/Ahmed15109) · [LinkedIn](https://www.linkedin.com/in/ahmed-abdelmonem-2a43b824a)
