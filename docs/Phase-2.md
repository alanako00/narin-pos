# Narin POS Phase 2 — modular architecture

**Review decision, 28 December 2026.** The local branch `development/phase-2-modular` is ready for a Phase 3 planning review. The Release suite passed 87 of 87 cases. The main release gaps are native Linux desktop testing, Windows ARM64 execution, hardware acceptance and the security items below. Phase 3 requires separate approval.

The branch starts at `phase1-stability-review`, commit `54b2175c44eae1d8f8b97f796321bd578dd4a002`. All database exercises used generated stores under a temporary test directory. Development and recovery checkpoints are local. The installed POS, customer database, GitHub and `main` were left alone. There are no schema, dependency, project format or installer changes. Work covers existing retail operations only.

## 1. Architecture

```mermaid
flowchart TB
    W["Windows WPF"] --> I["IStore / IRegister / IInventory"]
    L["Linux Photino + embedded UI"] --> D["DesktopSession"]
    W --> D
    D --> I
    B["Browser"] --> H["Local ASP.NET Core host"]
    H --> I
    I --> S["Shop · construction and delegation"]
    S --> M["Business modules · public use cases and internal posting contracts"]
    M --> V["Shared records, limits, money, validation and access checks"]
    M --> T["IStoreTransactions / StoreDatabase"]
    M --> A["Typed SQL adapters"]
    T --> C["StoreSession"]
    A --> C
    C --> Q[("Local SQLite store, schema 10")]
    S --> R["BackupService / restore"]
    T --> R
    R --> Q
    R --> F[("Verified snapshots")]
```

A single `Market.Core` assembly keeps each host self-contained. The existing `Shop` entry point constructs a graph for one store directory and a clock. Its public operations forward to the responsible module. The Windows and Linux clients operate locally. The web host uses the same operations through its existing local HTTP routes. The desktop bridge also handles authentication and session expiry.

The previous partial `Shop` implementation mixed business rules with queries. Each business area now has an internal class, an operation interface and a typed query adapter. Adapters use the provided session for parameter binding, SQL execution and row mapping. They share SQLite tables where queries need several domains, particularly reports. Modules own validation and business decisions. The host owns controls, navigation, translation, device access and presentation. This design uses normal .NET construction and the existing SQLite provider. Boundaries inside the assembly rely on tests and code review.

## 2. Folder structure

```text
src/
  Market.Core/
    Shop.cs                          composition and compatibility
    Models.cs, Ports.cs              records and public operations
    PostingContracts.cs              internal operations within a transaction
    StoreLimits.cs, Shared/           money, limits and common validation
    Modules/
      Customers/  Employees/  Finance/  Payments/
      Products/   Purchases/  Reporting/ Sales/
      Settings/   Setup/      Stock/     Suppliers/
    Infrastructure/
      Access.cs, FeaturePolicy.cs
      Connections.cs, Sql.cs, StoreDatabase.cs, StoreSession.cs
      Data/                           one typed adapter per area
      Validation.cs, BackupService.cs
    *.sql                             existing embedded schema and upgrade scripts
    CatalogExcel.cs, Workbook.cs       existing spreadsheet import and export
  Market.Windows/                      WPF register
  Market.Desktop/                      desktop session and Linux host
  Market.Web/                          HTTP handlers and shared browser UI
tests/
  Market.Tests/                        original tests plus architecture and integration
  browser.cjs, serial-browser.cjs, recovery.py, desktop-linux.sh
docs/
  architecture.md, Verification.md, Phase-1.md, Phase-2.md
```

## 3. Responsibilities and contracts

| Area | Interface | Responsibility |
|---|---|---|
| Sales and POS | `ISales` | Receipt history and details, prices, offers, discount allocation, returns pricing, held baskets, invoices and warranty rules |
| Inventory | `IStock` | Movements, stocktakes, revisions, serials, quantities, purchase cost averaging and receipts into stock |
| Products | `IProducts` | Catalog, expiry counts, products, prices, import previews, images and variants |
| Purchases | `IPurchases` | Orders, pending state, cancellation and coordination of receiving |
| Customers | `ICustomers` | Accounts, debt, credit postings, repayments and reminders |
| Suppliers | `ISuppliers` | Directory, adjustments, purchase ledger and balances |
| Payments | `IPayments` | Payment replay, tender checks, refund previews, cash/card/credit allocation and atomic posting |
| Financial operations | `IFinance` | Shifts, drawer amounts and expenses |
| Employees and permissions | `IEmployees` | Credentials, recovery, staff, activity and audit history. Shared `Access` checks the actor and role. |
| Reports | `IReporting` | Day and period summaries, stock valuation, dashboard and custom reports |
| Business settings | `ISettings` | Business details, existing switches, logo and receipt preferences |
| Backup and recovery | `IBackups`, `Shop.Restore` | Daily, automatic and manual backups, verification and recovery to a separate directory |
| Existing first-run setup | `ISetup` | Initial owner, store settings and optional sample products in one transaction |

## 4. Dependencies and transaction boundaries

An arrow points from a caller to the module that implements the indicated interface. Shared infrastructure is shown in the first diagram. Setup coordinates the existing first-run operations. Backup and recovery sit in infrastructure.

```mermaid
flowchart LR
    Payments -->|ISalePosting| Sales
    Payments -->|IStockPosting| Stock
    Payments -->|ICustomerPosting| Customers
    Payments -->|IShiftPosting| Finance
    Customers -->|IShiftPosting| Finance
    Reporting -->|IShiftPosting| Finance
    Purchases -->|IStockPosting| Stock
    Purchases -->|ISupplierPosting| Suppliers
    Products -->|IStockPosting| Stock
    Products -->|IEmployees| Employees
    Products -->|ISettings| Settings
    Products -->|ISuppliers| Suppliers
    Setup -->|IProductSetup| Products
    Setup -->|ISettingsSetup| Settings
    Setup -->|IEmployeeSetup| Employees
```

- `StoreDatabase.Write` opens a session, checks the daily backup for configured stores, begins a SQLite transaction, calls the operation and commits only on success. Disposal rolls back an exception. Each participating posting receives the same session. Single-statement sign-in and sign-out audit entries retain their existing autocommit behavior.
- Checkout authorizes the employee and checks the request ID before posting. Pricing, shift creation, stock, serials, warranty issuance, credit, basket removal and audit all complete together. Retrying the same operator, request and ID returns the recorded receipt. The write rechecks prices and balances.
- Purchase receiving changes a pending order once, then updates stock, serials, weighted cost, movements, supplier balance and audit in one transaction.
- A read snapshot keeps the settings and catalog queries consistent. Overview, dashboard and price previews also use snapshots. Full backup verification uses a connection-local 16 MiB SQLite cache target. Normal checkout connections retain their existing durability settings.
- `MoneyMath.LineValue` provides common unit and weight rounding. The browser, embedded UI and Windows register use core quotes for sale pricing and refund splits. The web UI ignores superseded discount replies and disables submission while refreshing. Posting always makes the final decision.
- `IFeaturePolicy` is an internal injection point at construction. Its default implementation reads the existing variant, warranty and debt reminder switches with the caller's session and checks manager authorization. It does not assign customer entitlements. Customer-specific policies, licensing, Narin Admin and additional business types remain outside Phase 2.

## 5. File inventory

Against `phase1-stability-review`, `git diff --name-status --no-renames` identifies 39 additions, 12 edits and 18 previous source paths split across the new structure. The old paths include behavior now in several files. The table includes this report. Build output and test databases are excluded.

| Change | Directory | Files |
|---|---|---|
| Added | `docs/` | `Phase-2.md` |
| Added | `src/Market.Core/` | `GlobalUsings.cs`, `PostingContracts.cs`, `Shop.cs` |
| Added | `src/Market.Core/Infrastructure/` | `Access.cs`, `BackupService.cs`, `Connections.cs`, `FeaturePolicy.cs`, `Sql.cs`, `StoreDatabase.cs`, `StoreSession.cs`, `Validation.cs` |
| Added | `src/Market.Core/Infrastructure/Data/` | `CustomersData.cs`, `EmployeesData.cs`, `FinanceData.cs`, `PaymentsData.cs`, `ProductsData.cs`, `PurchasesData.cs`, `ReportingData.cs`, `SalesData.cs`, `SettingsData.cs`, `SetupData.cs`, `StockData.cs`, `SuppliersData.cs` |
| Added | `src/Market.Core/Modules/` | `Customers/CustomersModule.cs`, `Employees/EmployeesModule.cs`, `Finance/FinanceModule.cs`, `Payments/PaymentsModule.cs`, `Products/ProductsModule.cs`, `Purchases/PurchasesModule.cs`, `Reporting/ReportingModule.cs`, `Sales/SalesModule.cs`, `Settings/SettingsModule.cs`, `Setup/SetupModule.cs`, `Stock/StockModule.cs`, `Suppliers/SuppliersModule.cs` |
| Added | `src/Market.Core/Shared/` | `StoreValues.cs` |
| Added | `tests/Market.Tests/` | `ArchitectureTests.cs`, `ModuleIntegrationTests.cs` |
| Split and relocated | `src/Market.Core/` | `Accounts.cs`, `Business.cs`, `Catalog.cs`, `Customers.cs`, `Database.cs`, `DebtReminders.cs`, `Insights.cs`, `Inventory.cs`, `InventoryBatch.cs`, `Invoices.cs`, `Operations.cs`, `ReceiptSettings.cs`, `Reports.cs`, `Sales.cs`, `Serials.cs`, `Shifts.cs`, `Variants.cs`, `Warranties.cs` |
| Edited | `docs/` | `architecture.md`, `Verification.md` |
| Edited | `src/Market.Core/` | `Models.cs`, `Ports.cs`, `StoreLimits.cs` |
| Edited | `src/Market.Desktop/` | `DesktopSession.cs` |
| Edited | `src/Market.Web/` | `Program.cs` |
| Edited | `src/Market.Web/wwwroot/` | `register.js` |
| Edited | `src/Market.Windows/` | `Checkout.cs`, `Register.cs`, `RegisterInput.cs`, `Views.cs` |

## 6. Regression and integration evidence

Tests ran in Release mode on Windows x64 build 26300 with 12 logical processors, the local .NET 10.0.405 SDK, Node 24.24.0 and Python 3.12.16. Builds used the local package cache and locked project dependencies. The 77 original .NET cases passed at the baseline and after each major extraction. Comparing TRX results by name confirmed every original case in the final suite. The original seven test sources are unchanged.

| Check | Result |
|---|---|
| Phase 1 tag, infrastructure, modules, SQL adapters, shared postings and catalog/backup change | Six runs of 77/77. Each performance fixture ran separately. |
| First architecture and integration run | 84/85. A new test expected the original revision after linking a variant. The link correctly increments the revision. The corrected assertion checks both the increment and its preservation when variants are hidden. |
| Rerun, serialized-item lookup, adapter cleanup | 85/85, then 86/86 and 86/86 |
| Final Release suite | **87 passed, 0 failed, 0 skipped**, 26 s reported by VSTest. The runner printed an artifacts-directory fallback notice. The TRX files were produced and parsed. |
| Web publish and browser | Passed. `tests/browser.cjs` and `tests/serial-browser.cjs` both exited 0. Covered checkout, returns, report exports, RTL layouts, signed-out access, serials, invoices, warranties, variants, credit, repayments and navigation switches. |
| Process interruption | `tests/recovery.py` exited 0. It stopped the server after checkout, abruptly exited a SQLite writer with uncommitted changes, restarted the store and replayed the payment. It also checked session revocation, role gates, restore and integrity. The occupied-folder rejection in the output is expected. |
| Windows | WPF Release build completed with 0 warnings and 0 errors. Self-contained builds succeeded for x64, x86 and ARM64. PE headers matched the requested processor for NarinPOS.exe, coreclr.dll and e_sqlite3.dll on each target. x64 and x86 executed the restore tests on the Windows x64 host. ARM64 execution is outstanding. |
| Windows controls | A separate hidden WPF harness exercised the actual register's login, grid, cell formatting, search filter and Enter/Tab scan handlers. Two scans of 1003 gave 2 units and 4,500 IQD. Stock stayed at 24 before payment. The first harness attempt failed during resource initialization. Embedding the existing icon resource in the temporary harness fixed the setup and the rerun passed. |
| Linux | `Market.Desktop` cross-built for linux-x64 with 0 warnings and 0 errors. The desktop bundler used the locked esbuild version in temporary tooling. Bash syntax passed. WSL reports it is unavailable and the host lacks Xvfb. The Ubuntu Photino runtime test in `tests/desktop-linux.sh` is **unverified**. |

The three architecture tests check public ownership, constructor dependencies and cycles, and source-level boundaries around SQL, validation and transactions. The seven integration tests cover late sale and receiving failures, cashier tracking visibility, mixed-tender refunds following repayment, desktop quotes and stale offer rejection, expiry boundaries and customer-store isolation with optional metadata. Source inspection in the architecture tests requires a checkout of the sources. It cannot prove arbitrary runtime behavior or prevent every possible dependency hidden inside one assembly.

## 7. Performance and the large inventory regression

### Matched runs

For each size, Phase 1 created a synthetic database with 1,000 five-line sales and expiry dates on 1% of products. Four fresh copies began with identical file hashes. The order was Phase 1, Phase 2, Phase 2, Phase 1. The same temporary Release harness loaded each core. One warm-up per operation preceded the samples. Results combine both runs per build, in **milliseconds, median / p95**. The check for serialized products used five current items. Expiry and serial measurements compare the prior full-catalog approach with the new core queries. They exclude window rendering and physical devices.

| Operation | Samples per size per version | 10k Phase 1 | 10k Phase 2 | 100k Phase 1 | 100k Phase 2 |
|---|---:|---:|---:|---:|---:|
| Catalog | 22 | 20.668 / 28.094 | 19.419 / 27.775 | 212.792 / 259.908 | 167.857 / 196.657 |
| Checkout | 202 | 19.284 / 24.933 | 19.681 / 25.448 | 17.778 / 24.247 | 16.827 / 18.917 |
| Dashboard | 34 | 10.932 / 13.044 | 10.774 / 13.049 | 22.730 / 40.750 | 18.608 / 34.233 |
| Overview | 22 | 28.961 / 38.226 | 26.479 / 34.730 | 131.190 / 191.251 | 127.551 / 148.975 |
| Serial tracking lookup | 18 | 21.813 / 39.509 | 2.356 / 2.923 | 221.706 / 356.286 | 1.776 / 2.562 |
| Expiry count | 18 | 19.670 / 35.649 | 2.700 / 3.372 | 199.906 / 272.293 | 6.299 / 7.537 |

**Checkout follow-up.** The above 10k median rose by 0.397 ms. To control for timing drift, a second process loaded both core versions in separate assembly contexts. It used independent copies of the same fixture, warmed up with 15 sales each, and alternated which version posted first for each of 500 paired sales. Both versions ended with revenue of 7,575,000 IQD and 485 units of the first product at both sizes.

| Checkout sample | Phase 1 median / p95, ms | Phase 2 median / p95, ms | Median of paired differences, ms |
|---|---:|---:|---:|
| 10k products | 16.152 / 18.212 | 16.169 / 18.125 | +0.070 |
| 100k products | 18.335 / 21.258 | 18.325 / 21.201 | −0.017 |

The alternating measurements show very similar checkout times. Phase 2 was faster in 237 of 500 pairs at 10k and 251 of 500 at 100k. The earlier 0.397 ms difference was smaller in this repeat. No durable checkout speedup or material slowdown is established.

### Original benchmark with new stores

The [Phase 1 measurements](Phase-1.md#performance) recorded 100k catalog medians of 287.177 and 333.673 ms, checkout medians of 22.110 and 18.458 ms, verified backups of 8.484 and 9.113 s and restores of 18.302 and 14.409 s. The same Phase 1 code ran at different speeds during this review. Use the matched results above for the closest comparison.

The original `PerformanceTests` generates a fresh catalog and transaction history each time. It checks revenue of 5,105,000 IQD after 1,021 sales, verifies recovery and checks 979 remaining units of the first item. Times for repeated operations are median / p95 across 21 samples in milliseconds. Backup and restore are single observations in seconds. A and B are separate runs of the baseline and the initial Phase 2 optimization. Final includes the last core changes. The Phase 1 B large run overlapped test work, so it is particularly sensitive to load. The last-barcode test still measures a linear search in the already loaded list. It does not exercise the Windows barcode dictionary.

| Products | Run | Last barcode | Catalog | Checkout | Dashboard | Overview | Backup, s | Restore, s |
|---:|---|---:|---:|---:|---:|---:|---:|---:|
| 10,000 | Phase 1 A | 0.067 / 0.122 | 20.436 / 29.593 | 17.028 / 22.334 | 9.527 / 10.993 | 23.197 / 32.969 | 0.295 | 0.696 |
| 10,000 | Phase 2 A | 0.078 / 0.097 | 22.913 / 36.357 | 15.881 / 18.473 | 7.628 / 8.782 | 19.966 / 24.692 | 0.204 | 0.381 |
| 10,000 | Phase 2 B | 0.082 / 0.267 | 19.730 / 31.628 | 17.542 / 22.122 | 10.019 / 11.242 | 23.913 / 29.257 | 0.303 | 0.508 |
| 10,000 | Phase 1 B | 0.052 / 0.275 | 21.226 / 32.837 | 17.276 / 19.509 | 10.147 / 10.983 | 24.953 / 31.229 | 0.315 | 0.629 |
| 10,000 | Phase 2 final | 0.059 / 0.160 | 24.734 / 48.739 | 19.066 / 22.718 | 8.927 / 13.229 | 28.435 / 39.116 | 0.291 | 0.643 |
| 100,000 | Phase 1 A | 1.020 / 2.043 | 168.591 / 189.072 | 15.025 / 15.973 | 14.890 / 16.342 | 104.371 / 122.754 | 4.849 | 10.477 |
| 100,000 | Phase 2 A | 1.661 / 2.304 | 156.031 / 191.208 | 16.011 / 27.884 | 15.314 / 16.173 | 118.215 / 136.175 | 2.097 | 4.534 |
| 100,000 | Phase 2 B | 2.600 / 3.494 | 184.801 / 212.540 | 16.969 / 19.132 | 19.683 / 22.357 | 136.560 / 205.085 | 2.897 | 6.512 |
| 100,000 | Phase 1 B | 4.107 / 5.777 | 253.714 / 460.586 | 33.965 / 41.236 | 19.903 / 26.265 | 134.383 / 153.460 | 5.776 | 11.375 |
| 100,000 | Phase 2 final | 1.729 / 2.391 | 200.328 / 227.688 | 18.872 / 20.714 | 19.996 / 25.753 | 143.221 / 187.735 | 2.990 | 5.909 |

**Investigation.** On 100k products the full SQLite integrity scan took about 2.46–2.69 s at a 2,000 KiB cache target and 0.93–1.05 s at 16,384 KiB. The foreign-key check fell from about 391–456 ms to 111–134 ms. On the clean fixture, counting mismatches and checking for existence both took roughly 540–591 ms with the smaller cache. That difference alone cannot explain the historical slowdown. The new cache setting applies only to full verification connections. It keeps both snapshot verification passes and trades additional temporary memory for less page churn.

Catalog reads now omit the optional joins when both features are off. When enabled, their original metadata and cashier cost masking are preserved. Windows reuses one expiry summary for navigation, formats checkout grid cells on demand, uses a barcode dictionary and queries serial tracking by current product IDs. The catalog still materializes in memory, and text filtering can scan all products. The benchmark varies with load and random IDs. Some individual fresh-store timings were slower, including the final overview compared with the fastest baseline. The exact cause of the earlier machine-wide variation is unresolved. These fixtures do not establish maximum capacity.

To rerun the standard benchmark, run the following from the repository root in a configured development shell with the locked dependencies available. Run it separately on each revision.

```powershell
dotnet test tests/Market.Tests -c Release
foreach ($count in '10000','100000') {
    $env:NARIN_BENCHMARK = $count
    dotnet test tests/Market.Tests -c Release --no-build --filter FullyQualifiedName~PerformanceTests --logger "console;verbosity=detailed"
}
Remove-Item Env:NARIN_BENCHMARK
```

## 8. Database integrity and financial verification

- The embedded SQL scripts compare byte-for-byte with the Phase 1 Git tree. The schema remains version 10. Tests restored versions 1 through 10 to new folders, preserved source bytes, checked the pre-upgrade backup where applicable and reopened the recovered stores. The suite also exercises missing stores, invalid owners, bad stock, broken links, incompatible versions and invalid refund allocations.
- The Windows restore commands used the same synthetic Phase 1 daily backup. Both x64 and x86 returned 0 on a fresh destination and 1 for an occupied destination. A separate Python SQLite reader confirmed `integrity_check = ok`, zero foreign-key violations and schema 10 in the source and each copy. Every row in all 30 tables other than audit matched. Audit preserved all prior records and appended one restore event. Hash checks confirmed the source stayed intact and the rejected retry left the destination intact.
- The Windows copies contained 100,000 products, 199,995,000 units and 1,000 receipts totaling 5,000,000 IQD. The interrupted server test preserved a single 2,900 IQD receipt and exactly two units of stock reduction. The uncommitted writer's modifications disappeared after restart.
- An injected final audit failure rolled back stock, movements, serials, warranty, shift, credit, receipt and removal of a held basket. Retrying recorded a single sale with 300 IQD in the drawer and 700 IQD owed. The same payment identity still replayed once after restoration.
- A failed receiving transaction kept the order pending. Successful retry added three units costing 600 IQD each to two units costing 400 each. The result was five units at 520 IQD average cost and a single 1,800 IQD supplier entry. A second receive was refused.
- A 2,000 IQD sale with 10% off used 300 cash, 500 card and 1,000 credit. After 650 cash repayment, the refund preview and posting both returned 950 cash, 500 card and 350 credit reduction. Debt, expected cash and profit returned to zero and stock returned to two. A separate desktop test rejected a stale 900 IQD quote and accepted the updated 720 IQD total after an offer change.

## 9. Open issues and security

| Issue | Current exposure and follow-up |
|---|---|
| Store preferences | Some existing controls such as purchase orders, held sales and stocktaking rely on UI visibility plus role checks. A hidden feature is insufficient to restrict a customer. Future entitlement work requires authoritative checks on each operation. |
| File access | SQLite databases and backups are unencrypted. A local file reader can see business records and credential verifiers. Audit triggers provide limited protection against privileged file changes. Restrict file and removable-media access. |
| Interrupted checkout | Payment IDs survive in posted records, while an unsaved basket and a pending retry ID live in memory. A retry with a new ID can create a second sale. Reconcile the last receipt and terminal after interruption. |
| Backups | Snapshots accumulate and a failed first daily backup can block writing. Confirm free space, restore location, store identity and snapshot time. Sales since the latest snapshot require independent reconciliation. |
| Scale | Whole-IQD arithmetic, bounded storage and whole-period aggregates retain their existing limits. Large catalogs with both optional joins, long histories and real devices need further measurements. The historical timing variance has no single confirmed cause. |
| Release security | Phase 1 recorded an unsigned installer. Phase 2 built temporary application binaries only. The offline build disabled NuGet advisory lookup. Current dependency advisories, independent security review, publisher signing and installer testing remain release work. |
| Runtime acceptance | Test the Ubuntu Photino window under Xvfb, an ARM64 device, real printer, camera, scanner, cash drawer and removable drive. The Windows checks covered selected in-process controls and restore commands. Full visible desktop workflows, hardware power loss and physical device behavior remain unverified. |

## 10. Local Git recovery

| Checkpoint | Purpose |
|---|---|
| `phase1-stability-review` · `54b2175` | Verified Phase 1 base |
| `59600d5` | Infrastructure, backup checks and public contracts |
| `bdbaea2` | Internal business modules and construction |
| `8301fd3` | Typed SQL adapters and session lifetimes |
| `2018347` | Shared quotes and inventory posting |
| `3558b5e` | Catalog, Windows navigation and verification performance |
| `2fb88c1` | Architecture and rollback tests |
| `fcb7f4a` | Receipt-specific serial lookup |
| `2e2204e` | Business validation and shared valuation |
| `acac92e` | Desktop integration coverage |
| `phase2-modular-review` | Phase 2 source, tests and report |

The recovery bundle is `.cli/phase2-recovery/phase2.bundle`. Detailed test results and local comparison harnesses are under `.cli/phase2-recovery/results/`. These files are local, outside the tracked tree. A Git checkpoint recovers source code only. Business records require a verified store backup.

To inspect the previous or current implementation without overwriting a checkout, use a fresh destination for each clone.

```powershell
git bundle verify .cli/phase2-recovery/phase2.bundle
git clone --branch development/phase-2-modular .cli/phase2-recovery/phase2.bundle ../narin-phase2-review
git clone --branch phase1-stability-review .cli/phase2-recovery/phase2.bundle ../narin-phase1-review
```

## 11. Phase 3 readiness

The modular core is ready for review. Checkout, receiving, account balances, reporting, restore checks and the existing schema have regression coverage. The Linux desktop and remaining device checks are open before cross-platform release acceptance. The existing settings policy offers a place to begin later permission design. Phase 3 has not started.
