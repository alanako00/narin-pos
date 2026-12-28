# Narin POS Phase 3 — Universal Configuration

**Review date 28 December 2026.** The source checkpoint is `2aa0ad7` on `development/phase-3-configuration`. It descends from `phase2-modular-review` at `a3031d22f4b0f66dbd200ae02cd49cb20b3619a9`. The branch is for review. No installed application, customer database or installer was replaced. No Phase 4 work was started.

## 1. Completed functionality

One executable can open independent stores and apply different offline grants, business rules and employee roles. The owner has a Configuration page in WPF and the shared web/Linux interface. It provides store identity, request export, signed file import, revision history, roles and assignments. Existing retail workflows remain in the same modular monolith. There is no network requirement for checkout, configuration verification or restoring backups.

The main implementation uses C# and .NET 10, SQLite, Windows WPF and ASP.NET Core. Linux Photino embeds the HTML, CSS and JavaScript UI. English, Arabic and Sorani Kurdish remain available. Raw feature, rule and permission IDs are still shown in English.

## 2. Feature registry

`Market.Core/Configuration/Registry.cs` defines the schema, public records, feature identifiers, required entries, dependencies, conflicts and the nine presets. The signed list is exact. Its order has no effect on permissions.

| Group | Stable identifiers |
| --- | --- |
| Required | `checkout`, `products`, `inventory`, `payments`, `returns`, `shifts`, `employees`, `settings`, `backups` |
| Customer accounts and purchases | `customers`, `debtReminders`, `purchasing` |
| Register | `heldSales`, `promotions`, `invoices`, `receiptsOnly`, `cashDrawer` |
| Products | `stocktaking`, `expiryAlerts`, `productVariants`, `serialTracking`, `warrantyTracking`, `barcodeLabels`, `productImages`, `catalogImport`, `bulkPrices` |
| Finance and analysis | `expenses`, `dashboard`, `reports`, `customReports` |

Validation rejects missing core entries, unknown or repeated identifiers, conflicting receipts-only and invoice options, and missing dependencies. Examples include reminders requiring customers and custom reports requiring reports. A required store capability can still be restricted for a particular employee.

## 3. Package presets

| Package ID | Scope in this version |
| --- | --- |
| `supermarket` | Weight-based retail, offers, credit, expiry alerts and reporting. One expiry per product. |
| `grocery` | Mini-market retail with receipts, offers and expiry alerts. Batch inventory remains unavailable. |
| `mobile` | Device serials, warranty, invoices and customer accounts. No carrier activation. |
| `electronics` | Computer and electronics sales with serials, options and warranty. No repair workflow. |
| `clothing` | Clothing and shoes using separate variant products, images and offers. |
| `jewelry` | Basic retail, serials and invoicing. No metal rates, purity or making charges. |
| `furniture` | Retail sales, purchasing, variants, credit and warranties. No delivery scheduling. |
| `retail` | General retail with optional customer accounts, offers and reporting. |
| `custom` | Core features only as a starting point. |

The issuer can edit any draft's feature list and rules before signing. A package name never grants extra access by itself. Restaurant, pharmacy, service-specific expansion, installments, wholesale tiers and new inventory functionality are outside this work.

## 4. Customer configuration and offline workflow

```mermaid
flowchart LR
  A[Store owner] -->|Identity and revision| B[Publisher workstation]
  B --> C[Narin.Issuer]
  K[Windows CNG signing key] --> C
  C -->|Signed JSON file| D[Owner import]
  D --> E[Public key, schema, grants, revision and identity checks]
  E --> F[SQLite transaction]
  F --> G[History, active revision, local settings and audit]
  G --> H[AccessFor and module checks]
  H --> I[Windows, Linux and web]
```

The request uses a random customer ID, existing store branch ID, random installation ID and active revision. Each database is independent. The signed document carries schema version 1, these three identities, a strictly newer positive revision, package ID, feature list, business rules and an optional rollback reference. Malformed, oversized, altered, duplicate-property, unknown-field, wrong-store and stale inputs are refused. The accepted document remains available after restart. Rejected transactions leave the previous state intact.

**Publisher workflow.** Use a separate, trusted Windows account with the provisioned signing key. Keep the issuer project and all publisher credentials off customer computers. The web page shows a copyable request. Windows exports it to a JSON file. Confirm the store identity against your records before signing. The request itself is unsigned.

```powershell
dotnet build tools/Narin.Issuer -c Release
$issuer = "tools/Narin.Issuer/bin/Release/net10.0-windows/Narin.Issuer.dll"
dotnet $issuer packages
dotnet $issuer draft store-request.json mobile draft.json
# Review the features and business rules in draft.json before signing.
dotnet $issuer sign draft.json signed.json
dotnet $issuer verify signed.json
```

Transfer just the signed JSON to the intended store. Sign in as owner and choose **Configuration → Import signed file**. Import sets the store switches to the signed list, so review any local preferences after every change. Keep signed versions in the publisher archive. For a rollback, obtain a fresh request and run the following command with the earlier signed file.

```powershell
dotnet $issuer rollback earlier-signed.json current-request.json rollback.json
```

Import the resulting file in the same way. A rollback creates a newer revision. The store checks the package, grants and rules against the original entry. It preserves intervening business data and local employee assignments. The issuer creates new output files and refuses to overwrite existing ones. `IConfigurationOperations` provides the store boundary for future administration. No online service or full Narin Admin app was built.

## 5. Permissions and business rules

The signed feature list is the ceiling. Local switches can narrow it. Employee permissions narrow it further. The shared access view drives navigation, and module operations recheck access on the server or desktop using the active store session. Database writes, authorization and audit use the same transaction. Custom role assignments replace former supervisor privileges and invalidate sessions through employee epochs. The owner alone can authorize roles and configuration. Owner access cannot be assigned through the custom permission list.

Historical receipts, movements, warranties and ledger entries survive feature removal. Limited settlement actions permit repayment of existing debts, receipt or cancellation of pending orders, payment of supplier balances and resumption of the employee's held baskets. Account statements in settlement mode are restricted to outstanding accounts. Existing serial-tracked units keep their tracking requirements for sale, receiving and return. Enrolling new serials and placing new orders for disabled tracked products are restricted.

Cashier discount limits apply to the combined manual discount after offers. Credit checks include existing balances. Refund approval uses owner-only posting when required. Return periods use calendar dates. Other supported rules include the expiry notification window, default warranty months, automatic printing preference and the Windows drawer switch. Negative stock and expired sales remain blocked. Currency is IQD. Unsupported relaxations and other currencies are rejected. Authorization to view financial reports includes their historical aggregates. Custom roles still have baseline receipt history and their personal shift.

## 6. Database migration

The SQLite schema advances from version 10 to 11 with `Configuration.sql`. It adds `installation`, append-only `configuration_history`, `employee_role`, `role_assignment`, an assignment index and revision guards. No existing business tables are dropped. Existing owner, supervisor and cashier flags continue to work. Unsigned revision zero is reserved for compatibility mode, with existing local switches in force until the first signed import.

Before applying the schema transaction, versions 1–9 receive a verified `before-upgrade` snapshot, and version 10 receives a verified `before-configuration` snapshot. Version 11 checks the active signed identity and revision, role data and foreign keys. Full verification includes historical signatures, financial and stock reconciliation. Recovery requires a separate empty folder. A Phase 2 executable needs its pre-upgrade data copy. Never open a live upgraded database with an older build or overwrite a working store with a test restore.

## 7. Modified files

The 63 source, project and test files below are relative to the repository root. This report is the additional documentation file.

```text
src/Market.Core/Configuration.sql
src/Market.Core/Configuration/AccessView.cs
src/Market.Core/Configuration/Registry.cs
src/Market.Core/Configuration/Signature.cs
src/Market.Core/Infrastructure/Access.cs
src/Market.Core/Infrastructure/BackupService.cs
src/Market.Core/Infrastructure/ConfigurationReader.cs
src/Market.Core/Infrastructure/ConfigurationService.cs
src/Market.Core/Infrastructure/Data/ProductsData.cs
src/Market.Core/Infrastructure/Data/PurchasesData.cs
src/Market.Core/Infrastructure/Data/SalesData.cs
src/Market.Core/Infrastructure/FeaturePolicy.cs
src/Market.Core/Infrastructure/StoreDatabase.cs
src/Market.Core/Infrastructure/StoreSession.cs
src/Market.Core/Infrastructure/Validation.cs
src/Market.Core/Market.Core.csproj
src/Market.Core/Models.cs
src/Market.Core/Modules/Customers/CustomersModule.cs
src/Market.Core/Modules/Employees/EmployeesModule.cs
src/Market.Core/Modules/Finance/FinanceModule.cs
src/Market.Core/Modules/Payments/PaymentsModule.cs
src/Market.Core/Modules/Products/ProductsModule.cs
src/Market.Core/Modules/Purchases/PurchasesModule.cs
src/Market.Core/Modules/Reporting/ReportingModule.cs
src/Market.Core/Modules/Sales/SalesModule.cs
src/Market.Core/Modules/Settings/SettingsModule.cs
src/Market.Core/Modules/Stock/StockModule.cs
src/Market.Core/Modules/Suppliers/SuppliersModule.cs
src/Market.Core/Ports.cs
src/Market.Core/Shared/TradeRules.cs
src/Market.Core/Shop.cs
src/Market.Desktop/DesktopSession.cs
src/Market.Desktop/Program.cs
src/Market.Web/Program.cs
src/Market.Web/wwwroot/admin.js
src/Market.Web/wwwroot/app.js
src/Market.Web/wwwroot/business.js
src/Market.Web/wwwroot/configuration.js
src/Market.Web/wwwroot/insights.js
src/Market.Web/wwwroot/inventory.js
src/Market.Web/wwwroot/register.js
src/Market.Web/wwwroot/reports.js
src/Market.Web/wwwroot/strings.txt
src/Market.Web/wwwroot/style.css
src/Market.Web/wwwroot/ui.js
src/Market.Windows/BusinessSettingsPage.cs
src/Market.Windows/Checkout.cs
src/Market.Windows/ConfigurationPage.cs
src/Market.Windows/CreditTools.cs
src/Market.Windows/Insights.cs
src/Market.Windows/Inventory.cs
src/Market.Windows/Invoices.cs
src/Market.Windows/Management.cs
src/Market.Windows/ProductTools.cs
src/Market.Windows/Register.cs
src/Market.Windows/Reports.cs
src/Market.Windows/SupplierPayments.cs
tests/Market.Tests/ConfigurationTests.cs
tests/browser.cjs
tests/configuration.py
tools/Narin.Issuer/Narin.Issuer.csproj
tools/Narin.Issuer/Program.cs
tools/Narin.Issuer/packages.lock.json
```

## 8. Automated tests and build results

| Check | Observed result |
| --- | --- |
| Phase 2 isolated baseline | 87 of 87 passed |
| Phase 3 Release suite | 108 of 108 passed, 0 skipped, 25 s reported by the runner |
| New coverage | 21 cases including nine presets, signed imports, conflicts, stale files, rule limits, privilege revocation, settlement, atomic rollback, two stores and recovery |
| Actual publisher key and local HTTP integration | `tests/configuration.py` passed with the same temporary Market.Web executable, two separate store folders and a third restored copy |
| Chrome UI | `tests/browser.cjs` and `tests/serial-browser.cjs` passed, including held basket, role editing, assignment, sales, reports, warranties and disabled navigation |
| Crash and recovery | `tests/recovery.py` passed. An interrupted SQLite transaction rolled back, duplicate payment replay was safe, recovery succeeded into an empty folder and the second restore to the occupied folder was correctly refused. |
| Build and publish | Windows Release build and self-contained publishes for x64, x86 and ARM64 succeeded. The web host published, Windows issuer built and Linux x64 Photino desktop cross-built successfully. |
| Runtime coverage limits | No native Linux runtime, Windows desktop UI or architecture-specific device certification in this verification pass. No physical printer, drawer, camera, scanner or USB hardware acceptance. |

Earlier failures exposed an incorrect disabled-serial read, stale manager status, excessive settlement access and a duplicate shift toolbar action. The final runs passed after correction. The first sandboxed Linux bundle failed on parent directory access. The approved build outside the sandbox succeeded. VSTest reported a temporary artifacts directory fallback and still wrote the requested TRX results.

The ordinary suite runs with `dotnet test tests/Market.Tests -c Release`. The three existing browser and recovery scripts use `NARIN_TEST_ROOT` pointing to a disposable web publish. The separate publisher check requires `NARIN_TEST_ISSUER` pointing to the built issuer DLL on the authorized Windows workstation. The ordinary suite uses an ephemeral test signing key and never needs the publisher key.

## 9. Performance

All figures are milliseconds on this Windows development machine. The same Release benchmark created 1,000 initial receipts with five items each, then measured 21 iterations per operation. Backup and restore each ran once per dataset. Values below are medians of five runs per version at 10,000 products and three per version at 100,000. Runs included both execution orders. The benchmark uses the default compatibility configuration. It does not time signed imports, rendering, or physical hardware.

| Operation | Phase 2, 10k | Phase 3, 10k | Phase 2, 100k | Phase 3, 100k |
| --- | ---: | ---: | ---: | ---: |
| Last loaded barcode | 0.063 | 0.070 | 1.446 | 1.859 |
| Full catalog | 16.349 | 15.556 | 154.437 | 184.916 |
| Checkout | 15.836 | 15.992 | 14.947 | 15.053 |
| Dashboard | 8.066 | 8.937 | 17.965 | 18.351 |
| Overview | 21.930 | 22.888 | 128.065 | 117.392 |
| Verified backup | 270.893 | 251.083 | 2259.859 | 2735.939 |
| Restore | 450.083 | 489.720 | 4827.769 | 4766.406 |

At 100k, checkout rose by 0.106 ms. The catalog rose by 30.479 ms (19.7%) and verified backup by 476.080 ms (21.1%). The in-memory barcode scan also varied despite unchanged lookup code. The Phase 3 catalog medians ranged from 167.738 to 216.292 ms and backups from 2175.650 to 4367.053 ms. The paired middle run favored Phase 3 for both. The cause of the aggregate slowdown is unresolved. Repeat under controlled disk and CPU load with a signed store and representative inventory before rollout. Every benchmark verified revenue, restored revenue and stock.

## 10. Security and integrity verification

The deployed verifier uses the pinned public point and .NET ECDSA P-256 with SHA-256. The separate issuer opens a non-exportable Windows CNG key named `NarinPOS.Configuration.v1`. No signing secret is embedded in the customer projects or stored in Git. This signature covers the configuration payload. The Windows installer has a separate signing process.

Two independent stores rejected cross-store import. The HTTP checks exercised denied direct reads and writes, including employee attempts to change permissions and customer grants. An invalid file did not replace the current configuration. A real issuer-generated rollback advanced the revision and restored the earlier package. SQLite integrity checks returned `ok` and foreign key checks returned no rows for both source stores and the restored copy. Additional tests simulated failure while recording the import audit, checked rejection of corrupt roles and signed documents, and restored the verified version 10 snapshot. All exercises used disposable data.

## 11. Remaining risks and decisions

- Until first provisioning, new and upgraded stores use compatibility mode. The publisher must apply the customer's signed plan before delivery. This phase does not provide compulsory activation.
- Identity and the highest accepted revision live in the local database. They survive legitimate backup recovery. A whole-database clone or restore of an older snapshot can also reproduce an older identity and revision. Verify the current revision against publisher records after disaster recovery. There is no hardware binding or independent anti-rollback counter.
- The signing key is tied to the issuing Windows user profile. Anyone running software as that user may be able to use the key. Restrict that account. Key loss or compromise requires a separate recovery and public-key rotation plan before broad distribution.
- SQLite files and backups contain sensitive business data. Protect them with appropriate local permissions and encrypted storage. Configuration signatures provide no database encryption or protection against an administrator who can replace binaries or rewrite the database.
- Owners should review active switches after changing packages. Existing assignments persist, so previously assigned employee permissions can become effective when a feature returns. Session changes take effect through the shared checks and interface refresh.
- This verification covers the implemented workflows and representative feature combinations. Exhaustive combinations, native UI and peripheral acceptance, a security audit and resolution of the large-catalog timing variation remain open.

## 12. Git recovery

| Checkpoint | Contents |
| --- | --- |
| `phase2-modular-review` / `a3031d2` | Original baseline |
| `8ab40c9` | Version 11 schema, verifier, presets and role operations |
| `3a3f840` | Cross-host permission enforcement and issuer |
| `b395a5c` | Restricted settlement, role fixes and configuration tests |
| `47dac3c` | Two-store integration, migration verification and desktop/web settlement |
| `2aa0ad7` | Reviewed application source and final shift toolbar correction |
| `phase3-configuration-review` | Review checkpoint including this report |

Use a separate working directory for source recovery. For example, run `git worktree add --detach ../narin-phase3-review phase3-configuration-review` in the original local repository. Source recovery does not restore retail data, publisher credentials or the signing key. Use separate verified database backups for retail records.

## 13. Phase 4 readiness

The configuration contracts and existing retail modules are ready for review. Production rollout remains pending native and hardware checks, a publisher key recovery plan, customer provisioning controls and investigation of the 100k measurements. No Phase 4 implementation is authorized by this report.
