# Narin POS Desktop 3.1.1 · offline pilot

**Windows** — take only `publish/Narin-Setup.exe` to the target computer. Setup selects x86, x64 or ARM64. The native WPF application includes the Microsoft .NET 10 runtime and SQLite. It runs offline without a browser, WebView2 or a local web server. The installer is unsigned. Test native installation, cashier workflows and devices before live use.

**This Ubuntu PC** — open Narin POS Desktop in the application menu or run `./start.sh`. The personal application lives in `~/.local/lib/narin-pos`. Store data stays separate in `~/.local/share/NarinPOS`. No Linux distribution archive is generated.

Make a verified backup before upgrading. Close previous versions first. Only use one register per store folder. Database schemas 1 through 9 upgrade to schema 10 after a verified snapshot. Schema 10 adds warranties, product variants and debt reminders. Rebuild the installer from this source before deploying to other computers.

Read [installation and recovery](docs/Installation.md) and the [operator guide](docs/User-guide.md). F2 selects search, F4 opens payment and F11 toggles full screen.

## Features and boundaries

- Checkout supports keyboard-mode USB and Bluetooth scanners, search, pieces and kilograms, fixed IQD discounts, mixed tender recording, partial returns and printed receipt copies. The Windows register also supports continuous webcam scanning, direct quantity editing and a logo with a tabular receipt. Card authorization and refunds happen separately at your terminal.
- Manage suppliers, categories, brands, purchase orders, adjustments and movement history. Each product has one expiry date. Separate different expiry batches into distinct barcodes.
- Enable serial number tracking in Business settings, then enroll individual stock items in Inventory. Track purchases, sales and returns by serial number.
- Owners can enable Warranty tracking and Product variants independently in Business settings. Managers can group products by size, color or other options, set automatic warranty terms and look up coverage by serial or receipt. Debt reminders use existing customer accounts.
- Managers can open Dashboard for today's figures, issue a printable invoice from a completed receipt and choose date ranges and columns in Custom reports for an Excel export.
- Review cash shifts, expenses, period sales, gross profit, best sellers and current inventory value. Export six Excel sheets or a printable PDF.
- Owner, manager and cashier roles have permission checks in C#. Generate the owner recovery code in Team before relying on it. Database and backup files are unencrypted. Restrict local access and protect storage.
- Use English, Sorani Kurdish or Arabic. Catalog data remains as entered. Workbook headings and some technical diagnostics and audit descriptions use English.

## Build and test

The Windows build needs the .NET 10 SDK, Python 3, NSIS 3, Microsoft Windows SDK and Desktop targeting and runtime packages, and the ZXing.Net barcode decoder. Once those dependencies are cached, rebuilding can be done offline. The installer build uses temporary staging folders and writes one output.

~~~sh
python3 scripts/package-desktop.py
dotnet test tests/Market.Tests -p:BuildOffline=true
~~~

Set MAKENSIS and NSISDIR to use an NSIS installation outside PATH. Use the local NuGet cache as a source for offline development. Windows does not need Node, npm, Python or the SDK to run.

For the personal Linux build only, use Ubuntu x64 with GTK 3, WebKitGTK 4.1, Node.js and npm. Close the app before updating. The Linux development command replaces the application files in the personal installation folder.

~~~sh
npm ci --prefix src/Market.Desktop --ignore-scripts --no-audit --no-fund
./scripts/desktop/install-ubuntu.sh
xvfb-run -a -s "-screen 0 1440x900x24" bash tests/desktop-linux.sh
~~~

The Linux smoke test uses Xvfb, XTest, xdotool and Python 3 with PyGObject at default scale. The earlier Market.Web project remains for regression testing and shares the Linux interface assets. Set NARIN_TEST_ROOT to a temporary Market.Web publish folder for tests/browser.cjs and tests/recovery.py. It is excluded from the Windows installer.

See [architecture](docs/architecture.md) and [verification](docs/Verification.md) for scope and remaining checks.
