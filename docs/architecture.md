# ADR-002 · Offline register and transactional storage

**Status** Accepted for the Desktop 3 pilot, December 2026

## Scope

Market.Windows uses Microsoft WPF controls. The window calls IStore directly. The shared DesktopSession validates login attempts, operator identity and session expiry. Windows uses a file lease and stores display and printing preferences in windows.json. The native renderer uses Windows text shaping for the receipt, report and PDF output. No web engine is used by the Windows app.

On Ubuntu x64, Market.Desktop loads embedded HTML, CSS, JavaScript and SVG in a Photino window. The build compiles the same UI modules used by Market.Web. Desktop startup creates no HTTP service. A nonce restricts scripts and a per-window random key accompanies message requests. DesktopSession resolves permissions through IStore on each call. The operator session, unpaid cart and retry identifier live in memory. desktop.json stores language and printer preferences. Windows, Ubuntu and the browser server acquire the same exclusive register.lock file before opening the store. Stop older releases separately before upgrading.

## Module boundaries

For the complete dependency graph, transaction flow and verification results, see the [Phase 2 report](Phase-2.md).

| Boundary | Current implementation |
| --- | --- |
| Windows | Market.Windows includes the WPF window, report exporter and printing. The installer chooses the native processor build. |
| Ubuntu | Program.cs manages the window, lease, export dialogs, printing and restore. DesktopSession.cs dispatches store operations. Thermal.cs frames raster jobs. |
| Legacy web | Market.Web/Program.cs selects the SQLite store, validates host, origin, request headers and sessions, and exposes the restore command. |
| Browser | app.js coordinates navigation and events. ui.js and languages.js supply display helpers. register.js, inventory.js, admin.js, insights.js, reports.js and pdf.js own separate workflows. |
| Domain contracts | Models.cs and Ports.cs define records and use cases. The hosts use IStore. PostingContracts.cs defines internal operations that join a transaction. |
| Business operations | Shop.cs wires the modules and delegates existing calls. Payments coordinates checkout, Purchases coordinates receiving and Setup coordinates first use. Other modules own the rules for their areas. |
| Transactions and storage | Infrastructure/StoreDatabase.cs owns store initialization, write transactions and restore. StoreSession provides the current connection to typed SQL adapters in Infrastructure/Data. BackupService and Validation verify copies. Embedded SQL resources cover versions 1 through 10. |
| Store options | IFeaturePolicy uses the current session to check manager rights and existing warranty, variant and debt reminder switches. Other settings continue to use the existing checks in each host and module. |
| Exports | Workbook.cs writes Open XML from an Overview snapshot. The PDF generator renders the current report in the browser, including right-to-left scripts. |

## Accounting and invariants

- All cash amounts use whole IQD. Counts are pieces or integer grams. A product's unit cannot change. Prices and costs use pieces or kilograms. Positive line values round halves up. Stock is checked in the transaction and constrained by the database. Outstanding carts do not reserve inventory.
- A cart has 1–1,000 distinct lines with up to 100,000 pieces or 10,000 kg per line, subject to stock. A fixed discount is distributed by cumulative gross value and must leave at least one dinar per line. Receipts preserve original unit cost and price, the allocated net amount and extended cost. Refunds allocate cumulative net downward so the final return takes the remaining dinars. Cost and card allocations use cumulative half-up rounding with widened integer arithmetic. Refunds cannot exceed the original quantities or refund another refund.
- The version 1 receipt.cash column now stores total tendered, including card and credit portions. This preserves the old change constraint. API Cash subtracts card and credit from tendered. Drawer sales sum total minus card and credit, independent of change handed back. Prior sales remain unassigned to shifts.
- Each tracked product has one serial_unit per available or outstanding sold unit. Sold units refer to the original receipt until returned. The line_serial table preserves transaction history across resales. Enrollment, receipt, return, and removal update quantities within their respective transactions. The store switch defaults to off.
- Invoice headers snapshot the seller, contact details, buyer and terms. Each header references a unique completed receipt for line amounts and serials. Only the payment operation posts inventory, shifts or customer credit.
- Payment request IDs are unique. Retrying the exact payload for the same operator returns its recorded receipt. A changed payload with the same ID fails. The register cannot recognize a separate sale deliberately submitted with a fresh ID. Purchase orders transition once from Pending to Received or Cancelled. Purchase receipt updates use quantity-weighted average costs, rounded to whole IQD per unit. Product revision checks protect against stale edits.
- One open shift per employee. The first posting starts a zero-float shift if necessary. Prior-day shifts must be counted and closed. The return operator records the refund on their own shift. Period reports aggregate by the computer's local calendar and use a read transaction for consistency.
- WAL, synchronous FULL, foreign keys, constrained tables, startup checks and immediate write transactions protect normal operations. Indexes support barcode, receipt, shift, product movement and date lookups. History views limit rows. The catalog and overview still load into memory. Benchmark with the intended catalog size and a realistic sales history.
- Password and recovery code verification uses ASP.NET Core Identity PasswordHasher. The recovery code is randomly generated, hashed, rotated by the owner and consumed on use. Session tokens are random and stored in process memory. A per-account epoch invalidates sessions on reset or deactivation. Account and role checks also occur within business operations. The audit table rejects ordinary updates and deletions. It does not defend against an administrator who controls the database files.
- Before migration the original database is copied and verified. Automatic and manual snapshots use the SQLite backup API. Restore accepts only a new or empty destination. An intact file can still represent the wrong store or date, so operators must reconcile the result.

## Future database work

A future PostgreSQL implementation would implement the same operation-level interfaces and run the same acceptance scenarios. It would need new SQL migrations, constraints, row locking, transaction retries and its own backup strategy. SQLite pragmas, rowid ordering, integer booleans and file-based backups remain in the current implementation. No provider switch or networking is shipped.
