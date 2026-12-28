# Verification and release checklist

**Current decision — pilot only.** A package build, an automated browser run and a simulated crash are insufficient evidence for live use.

## Reproducible checks

Run the commands in README.md on an isolated development machine. The automated scripts allocate temporary folders, use loopback only and never require the live database. The browser and recovery tests require permission to start local processes and sockets.

| Area | Evidence and expected result |
| --- | --- |
| .NET regression tests | Run from a source checkout. Keep the 77 [Phase 1 cases](Phase-1.md) covering rollback, competing checkouts, retries, permissions, password recovery, partial refunds, weights, drawer reconciliation, expenses, expiry, receiving, restores of versions 1–10, damaged snapshots and workbook XML. |
| Architecture and integration | 10 additional tests bring the suite to 87. Check module ownership, dependency cycles, SQL and transaction boundaries, failed postings, tender splits, expiry dates, catalog options, store isolation, cashier access and stale quotes. See the [Phase 2 results](Phase-2.md). |
| Desktop | tests/desktop-linux.sh checks a disposable Ubuntu x64 application window, keyboard checkout, no listening TCP socket, both report exports, backup, forced shutdown, restart and restore. |
| Browser | tests/browser.cjs exercises owner setup, scanning, checkout, receipt PDF, refund, report downloads and expenses, supplier and product creation, stock alerts, weighted order receipt and mixed payment, shift close, role navigation, recovery-code generation, language direction and narrow viewport. It rejects unexpected application requests to other origins. |
| Optional features | tests/serial-browser.cjs checks registration, serial sales and returns, invoices, warranty coverage, variant inventory, debt reminders, repayments, reports, Excel exports and feature switches. |
| HTTP and abrupt exit | tests/recovery.py terminates a disposable server after payment, exits a separate SQLite writer with uncommitted WAL changes, reopens the store, replays the sale and checks balances. It checks authentication, invalidation, permissions, CLI restore, nonempty-folder rejection, restart and database integrity. |
| Reports | Independently open the six workbook sheets, check numeric totals, leading zeros and formula-like product names. Render the six-section PDF and print a sample receipt. Repeat with long local names and many rows. |
| Packaging | Verify ZIP checksums and executable formats, test compressed installer contents, check that store data, recovery material and account credentials are absent. Confirm runtime and SQLite native libraries exist for each processor. |

## Physical and operational acceptance — outstanding

Record date, operator, device model, OS, result and any failure for each scenario. Use a separate test register and known sample data.

- [ ] Native Windows x86, x64 and ARM64. Install with the network disconnected and no separate .NET runtime. Verify operation without WebView2, shortcuts, desktop window launch, first-run setup, upgrade of a copied v1 store, uninstall and reinstall. Check store retention. Verify publisher signing and local approval policy before distribution.
- [ ] Check the local Ubuntu x64 installation and test Windows printer drivers under the intended user account. Verify fonts and printing on each target.
- [ ] Scan leading-zero, long, unknown and repeated barcodes using the intended USB device in keyboard mode with Enter suffix. Repeat with Kurdish and Arabic keyboard layouts. Compare physical product, sale price and stock.
- [ ] Check 80 mm thermal printer driver, margins, long names, right-to-left scripts, wrapping, paper-out, cancelled print, duplicate print, reconnection and cash change. Test both the dialog and opt-in direct ESC/POS modes with a suitable default printer. Test the optional Windows ESC/POS drawer with cash and card-only payments.
- [ ] Weigh known masses on the shop scale and manually enter 0.001, 0.375 and 1.250 kg. Verify amount and partial refund. No electronic scale connection or embedded-weight barcode decoder is included.
- [ ] Verify cash, card and split payments against a real standalone terminal. Simulate cancellation, partial refunds, shift handover and cash over/short. No card authorization is sent by the software.
- [ ] Create a backup on the intended USB device. Test absent, read-only and full media. Safely eject, reopen and restore on a spare computer. Match totals, stock, permissions and the last receipt. Measure recovery time.
- [ ] Test a controlled interruption on a disposable register and the target storage hardware with a qualified operator. Reconcile last sales after restart. Test low disk space, incorrect date/time, UPS operation and a damaged database. Never cut power to a live shop for testing.
- [ ] Run sustained scanning and report exports with representative stock and transaction volumes. Measure daily backup duration and disk use. Review language accuracy with local cashiers and accessibility with keyboard operators.
- [ ] Have the owner review staff permissions, refund rules, password recovery custody, data protection, operational procedures, backup retention and local receipt and accounting requirements. Independently review application security and dependencies before any deployment.

Record and fix failures. Repeat affected regression checks. The owner should approve rollout only after the acceptance list is complete.

## Desktop 3.1 · 25 December 2026

On Ubuntu x64 the .NET suite passed 29 tests. This includes quantity and currency input for the WPF register, plus comparison of the weighted total against the persisted receipt. The Linux GUI test, browser regression suite and process recovery checks passed on disposable store data.

The Windows installer was built with NSIS from clean self-contained WPF outputs. Its SHA-256 was fa71ab9f15f987a3e5dbb831d3de675073131ab22151d934cb59973bdee25a91. PE header checks verified the app host, SQLite and .NET runtime for x86, x64 and ARM64. Extracted content matched all 1,258 Windows program files plus the guides and license notices by SHA-256. No WebView2, Photino, JavaScript interface or store database was packaged.

7-Zip reported a successful archive test and BadCmd=13 in NSIS decoder metadata. The archive test verifies data and cannot confirm installer logic. Native Windows setup, uninstall, WPF layout and behavior, offline operation, printing and hardware tests remain outstanding. This installer is unsigned. No production approval is implied.

## Historical Desktop 3.0 results · 24 December 2026

All 26 .NET tests passed. On Ubuntu x64 the packaged application recorded 1,500 IQD for barcode 1001 and decreased stock from 32 to 31. The virtual display test checked F4, XLSX, PDF, backup, forced restart and restore. The earlier browser and process recovery suites passed again. No physical print job was submitted. Verify fullscreen and keyboard behavior under each real window manager, Windows WebView2 installation, macOS launch and all ARM builds before release.

The application files installed in the Ubuntu workspace matched those in the final ZIP. A repeat run also verified the Arabic and Sorani receipt views and saved language preference. The exported workbook had six sheets, with 1,500 IQD net sales and 400 IQD gross profit. The PDF had six pages. The system print dialog opened in the virtual display.

The ZIP integrity check passed. All 344 files for each Windows architecture matched files extracted from the NSIS installer by SHA-256. The 7-Zip decoder reported BadCmd=13 in its NSIS subtype metadata while returning a successful archive test. Installer behavior remains unverified on Windows. The Windows build is unsigned and the Mac application has no Apple notarization.

## Earlier version 2 results · 24 December 2026

The Ubuntu x64 run used disposable data and the release extracted from the desktop ZIP. All 20 .NET tests, the headless Chrome workflow and the independent recovery process test passed. No external application request was observed in the Chrome run. The recovery test deliberately issued a second restore to an occupied directory and confirmed that the command refused it.

The sample 4,000 IQD sale and 1,500 IQD refund produced 2,500 IQD net sales and 750 IQD gross profit. An independent reader opened all six Excel sheets and matched the summary values. The six-page report PDF was parsed and a daily page rendered. Text extraction from the 80 mm receipt PDF confirmed 5,000 IQD paid and 1,000 IQD change. A separate mixed payment for 0.750 kg recorded a 250 IQD discount, 1,000 by card, 2,000 cash tendered and 250 change. The drawer balanced at 4,250 IQD. The test expense was outside the drawer.

ZIP integrity passed. The Windows installer was compiled with NSIS. 7-Zip extracted the payload and the content hashes of all 762 files across both Windows portable builds were found in the extracted installer. The NSIS decoder reported BadCmd=13 in its subtype metadata while returning a successful archive test. Archive inspection cannot validate installer control flow. Native Windows installation, shortcut launch, uninstallation and all physical device tests remain pending.

The application's Windows publisher signature and Apple notarization are absent. Deployment is not approved.
