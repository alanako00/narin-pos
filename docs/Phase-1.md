# Narin POS Phase 1 stability report

28 December 2026 · Windows x64 · Desktop 3.1.1 · SQLite schema 10

**Decision — ready for a controlled architecture review, with a Linux test outstanding.** Phase 2 has not started. This is a local development checkpoint. The installed application, distribution installer, database schema, checkout calculations, technology stack and main branch were left in place.

## Recovery points

| Reference | Purpose |
|---|---|
| `main` and `phase1-baseline-3.1.1` at `15a6f3ee350286147db1f558eb411f697d97f6c2` | Original, clean source before work |
| `development/phase-1-stability` | Dedicated local development branch |
| `523b7d9aa42c5bc7acac0add51223dde9334200c` | Tested code and test suite |
| `phase1-stability-review` | Final checkpoint including this report |

The baseline bundle was verified, cloned into a separate folder and checked with `git fsck --full`. The clone resolved to the expected original commit. Local bundles and raw .NET results are kept under the ignored `.cli/phase1-recovery/` directory. No customer database or backup is included in the Git changes. The bundle only protects Git history. It cannot recover sales made at a register. Keep separate protected off-device copies of both source history and verified store backups.

To inspect the original tree without replacing an active checkout, use an unused sibling directory.

```powershell
git worktree add --detach ../Narin-before-phase1 phase1-baseline-3.1.1
```

If the repository is unavailable, use an intact copy of `baseline.bundle` with `git clone --branch main baseline.bundle Narin-recovered` in another location. Follow [installation and recovery](Installation.md) for store data. Always test restoration in a separate empty folder and reconcile activity after the snapshot.

## Findings and changes

| Evidence | Resolution |
|---|---|
| An empty v1 file and several unrelated store failures all produced the same validation error. | Added separate version, integrity, reference, empty store, missing store, owner, stock, receipt and refund messages. No customer details are included in the new errors. |
| Startup previously returned from the quick check before verifying store identity. Missing store or owner data could lead to setup or an inaccessible register. | Verify store and active owner on startup. Preserve initial setup for an empty schema and the existing upgrade path. Full inventory and financial reconciliation remains part of backup, upgrade and recovery. |
| A damaged backup refunded 500 IQD of credit against a sale with only 200 IQD of credit. Another outstanding sale left the account positive, so the original restore accepted the file. | Full validation checks cumulative credit against the original receipt and requires the same customer, including when no customer was assigned. A second test switches the customer while keeping individual ledgers balanced. |
| Locked offline restore initially failed with `NU1004`. | The regenerated test lock adds the missing Linux runtime entry for the already locked SQLite native library 2.1.14. No package version changes. |
| The cashier browser test required three links. The fixture enables customer accounts and displays four. | Assert the exact routes for Checkout, Receipts, Shifts and Customers. Extra management routes still fail the test. |
| The Python recovery assertions succeeded, then Windows cleanup failed with `WinError 32`. | Explicitly close the SQLite connection before deleting the disposable fixture. The complete script now exits successfully. |

**Diagnostic handling.** `DB-EMPTY` indicates an unconfigured source. Check the selected file and choose an initialized backup. For `DB-STORE` or `DB-OWNER`, preserve the folder and verify store identity. For `DB-STOCK`, `DB-RECEIPT` or `DB-REFUND`, reconcile the affected history before recovery. For `DB-INTEGRITY` or `DB-LINK`, retain the original files and test another backup. `DB-VERSION` requires a compatible application. No financial records are silently corrected.

## Test results

| Check | Original | Phase 1 |
|---|---|---|
| .NET Release tests | 54 passed after regenerating the test lock in a temporary copy | 77 passed, 0 failed, 0 skipped, 27 s reported by VSTest. All original case names retained. |
| First 18 new stability cases against original core | 11 passed, 7 failed. Six failures exposed the old generic diagnostics and one showed acceptance of invalid refund credit. | All passed. Four further stability cases and one benchmark smoke case passed. |
| Chrome register workflow | Failed at the old cashier-menu count | Passed, including role navigation, exports, RTL and narrow layout |
| Chrome serial and optional features | Passed | Passed, including register lock, invoices, warranties, variants, reminders and repayment |
| Abrupt exit and recovery | Assertions completed, process exited 1 during cleanup | Passed including uncommitted WAL rollback, payment replay, session revocation, access checks and restore |
| Windows Release build and web publish | Web published in the temporary baseline copy | Passed. Windows build had 0 warnings and 0 errors. |
| Windows restore-only command | — | Exit 0. Twelve business tables matched the synthetic backup. Reusing the occupied destination returned 1 as required and neither file changed. |
| Ubuntu Photino desktop | No Linux runtime on this machine | Blocked. Bash syntax passed, `xvfb-run` unavailable, exit 127. This is an outstanding test. |

The VSTest runner also printed a fallback notice about the artifacts directory. TRX reports were written and parsed successfully. Builds used the offline cache with NuGet audit disabled. These runs provide no current dependency advisory assessment.

## Database and financial verification

- The installed store and separate diagnostic file were held read-only during copying. No nonempty WAL or rollback journal was present. All SQLite analysis and restore operations used isolated copies. Source SHA-256 values matched before and after. Private verification copies were removed. No customer records or financial totals are published here.
- The installed schema-10 copy and its restored copy passed SQLite integrity and foreign keys. Each had exactly one store and one active owner. No mismatches were found in product stock versus movement history, receipt totals versus lines, gross less discounts, original unit costs extended by quantity, sale and return stock movements, or tender checks. Full application recovery also passed. This demonstrates internal consistency at the time of the copy. Physical stock and real cash received were not independently counted.
- The separate v1 diagnostic file passed structural checks but had no store, employees, products, receipts, lines or movements. Rejection as an initialized backup is correct. The new message is `DB-EMPTY`. This alone cannot establish which file caused a historical startup error.
- Synthetic fixtures for each schema from 1 through 10 recovered with unchanged source bytes, receipt number, change, stock, owner and profit. Schemas 1–9 produced a pre-upgrade snapshot. Each restored database could be reopened and backed up. The migration sequence was unchanged.
- A deliberately inconsistent first daily snapshot prevented payment, left no partial snapshot, sale or shift, and preserved the earlier manual backup. Invalid store, owner, movement, reference and version fixtures failed before creation of the restore destination.

### Financial reconciliation example

The added end-to-end case uses a piece product and a weighed product, followed by a backup, restoration, replay and final return. All values are whole IQD.

| Step | Verified amount |
|---|---|
| Gross, promotion, further discounts | 3,000 − 200 − 300 = 2,500 |
| Cash, card and credit | 1,000 + 750 + 750 = 2,500 |
| Cost and expenses | 2,500 − 1,300 − 200 = 1,000 after expenses |
| Repayment | 200 cash + 100 card reduces the debt to 450 |
| First partial refund | 321 cash + 241 card + 241 credit = 803. Remaining debt 209. |
| Final refund after restore | 979 cash + 509 card + 209 credit = 1,697 |
| Final position | Zero remaining debt, net sales and gross profit. Original stock restored. After expenses −200. Drawer 250, variance 0. |

Replaying the original payment and repayment after restoration produced no duplicates. A different repayment using the same reference was rejected. Existing tests additionally cover competing sales, repeated submissions, weighted rounding, large values, serial returns and purchase rollback.

## Performance

Windows build 26300 x64, 12 logical processors, .NET SDK 10.0.405, runtime 10.0.16, Release mode, SQLite on local temporary storage. Chrome and recovery checks used Node 24.24.0 and Python 3.12.16. Each benchmark generated its own 10,000 or 100,000 products and 1,000 five-line receipts, with one cashier and fixed local date. A full run adds 21 paid checkouts. Both recovery totals and stock are asserted. Repeated operations show median / p95 in milliseconds across 21 observations. Backup and restore are individual wall-clock observations in seconds, including verification.

Run 1 used separate builds of the benchmark with the original and updated cores. Run 2 used the same compiled tests with each core DLL in separate temporary folders, updated core first. The barcode operation scans to the last entry in an already loaded list. Checkout excludes startup, the first daily backup, UI, scanners, printing and external card authorization. The overview covers the fixture year. Random product identifiers and background system load introduce variability.

| Products | Build | Run | Last barcode (ms) | Catalog (ms) | Checkout (ms) | Dashboard (ms) | Overview (ms) | Backup (s) | Restore (s) |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 10,000 | Original | 1 | 0.069 / 0.143 | 17.997 / 27.098 | 15.120 / 16.021 | 7.619 / 9.732 | 19.759 / 27.829 | 0.240 | 0.491 |
| 10,000 | Phase 1 | 1 | 0.106 / 0.724 | 25.055 / 38.966 | 18.218 / 29.890 | 10.918 / 15.210 | 30.838 / 40.561 | 0.447 | 0.833 |
| 10,000 | Original | 2 | 0.045 / 0.058 | 16.352 / 26.958 | 14.254 / 16.103 | 6.631 / 7.356 | 17.860 / 30.646 | 0.227 | 0.444 |
| 10,000 | Phase 1 | 2 | 0.167 / 0.242 | 22.351 / 32.147 | 15.226 / 16.960 | 6.954 / 7.768 | 21.608 / 28.595 | 0.258 | 0.464 |
| 100,000 | Original | 1 | 2.631 / 4.925 | 202.483 / 222.440 | 14.776 / 16.327 | 16.914 / 18.533 | 120.204 / 131.394 | 5.422 | 10.215 |
| 100,000 | Phase 1 | 1 | 2.580 / 3.685 | 287.177 / 398.681 | 22.110 / 26.391 | 26.255 / 32.160 | 171.479 / 213.045 | 8.484 | 18.302 |
| 100,000 | Original | 2 | 3.111 / 4.441 | 229.267 / 282.313 | 17.673 / 20.125 | 21.140 / 23.214 | 147.336 / 194.922 | 6.592 | 15.288 |
| 100,000 | Phase 1 | 2 | 1.856 / 2.363 | 333.673 / 518.856 | 18.458 / 22.506 | 23.334 / 31.624 | 188.252 / 213.723 | 9.113 | 14.409 |

At 100,000 products both Phase 1 runs had higher median checkout and full catalog times and slower backups than the original runs. The observed spread is material, especially for catalog loading and snapshot verification. These short local runs are a baseline for further investigation. They do not establish a speed improvement, isolate a regression or guarantee a customer capacity. Product loads and account checks can run on the Windows UI thread. A first daily write can wait for the snapshot. Measure these workflows end-to-end on target hardware before deployment. No million-receipt workload, physical device throughput or power-cut test was performed.

### Reproduction

From the project root, use the .NET 10 SDK, locked packages and a writable temporary directory. The local offline run used the repository's ignored NuGet cache. Use the normal configured feed if the cache is unavailable.

```powershell
dotnet test tests/Market.Tests -c Release -p:BuildOffline=true -p:RestoreLockedMode=true
try {
    foreach ($size in '10000','100000') {
        $env:NARIN_BENCHMARK = $size
        dotnet test tests/Market.Tests -c Release --no-build --filter FullyQualifiedName~PerformanceTests --logger 'console;verbosity=detailed'
        if ($LASTEXITCODE) { throw 'Benchmark failed' }
    }
} finally {
    Remove-Item Env:NARIN_BENCHMARK -ErrorAction SilentlyContinue
}
```

Publish `src/Market.Web` in Release mode to a clean temporary directory, set `NARIN_TEST_ROOT` to that output and make Chrome, Playwright Core and Python available. Run `node tests/browser.cjs`, `node tests/serial-browser.cjs` and `python tests/recovery.py` separately. A rejection message for the occupied restore directory is expected during recovery. For the native check, pass `--restore` and the disposable manual backup and an empty target to the Windows build. See [Verification](Verification.md) for outstanding physical checks.

## Remaining issues and security concerns

| Priority | Evidence and risk | Follow-up |
|---|---|---|
| High | Store preferences hide operations in the UI. Core methods such as `OrderStock`, `HoldSale` and `CompleteStocktake` have role checks but do not consistently require the associated feature setting. | Do not use a hidden control as an entitlement boundary. Track in the approved future permission work. |
| High | Active databases and snapshots are unencrypted. Local file access can reveal customer information and credential verifiers. The audit triggers cannot authenticate a copied file. | Protect local and removable storage, restrict access, keep recovery material separate and verify off-device copies. Encryption and key management remain future work. |
| High | The existing installer returned `NotSigned` in the Windows signature check. No new installer was built. | Publisher signing, dependency review and independent security review remain release gates. |
| High | Pending checkout IDs and unsaved baskets live in memory. Replay protection depends on reusing the same reference. | After an interruption check the receipt and terminal before retrying. A new reference can create another sale. |
| Medium | Backups accumulate. A failed first daily snapshot blocks a write. A snapshot does not contain later sales. | Monitor disk space and verify backups at shift close. Test recovery from the customer's actual removable device. |
| Medium | Full-catalog reads, linear barcode matching, fixed IQD arithmetic and whole-period totals still have scale limits. | Repeat long-running retail workloads, large financial aggregates and UI response measurements. Do not interpret these samples as maximum capacity. |
| Outstanding | The Linux desktop test requires an Ubuntu x64 desktop build, Xvfb and its input tools. The local Windows environment has neither WSL nor Xvfb. | Run `tests/desktop-linux.sh` under the documented isolated Xvfb setup on Ubuntu. Physical printer, USB, camera, drawer and x86/ARM64 installation tests also remain open. |

## Files in the change

- `src/Market.Core/Database.cs` — startup identity, recovery diagnostics and refund checks.
- `tests/Market.Tests/StabilityTests.cs` — 22 additional cases covering financial behavior, migrations, backup failures and recovery.
- `tests/Market.Tests/PerformanceTests.cs` — one default correctness case with two opt-in workload sizes.
- `tests/Market.Tests/packages.lock.json` — missing offline runtime resolution.
- `tests/browser.cjs` and `tests/recovery.py` — cashier navigation and deterministic Windows cleanup.
- `docs/Verification.md` and `docs/Phase-1.md` — test inventory, findings, recovery instructions and measurements.

**Readiness.** The Windows/core and browser results support a controlled Phase 2 review. Keep the Linux verification gap explicit before accepting cross-platform parity. Maintain this test suite as a change gate. There is no production sign-off, remote publication, deployment or authorization to start Phase 2 in this checkpoint.
