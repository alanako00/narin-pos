# Narin POS Desktop 3 · offline pilot

Narin opens in a dedicated application window. It embeds the interface, calls the local C# store directly and uses SQLite. It runs without an HTTP listener, browser tab, terminal or internet connection. The .NET runtime and SQLite ship with each build. The native window uses the operating system's web rendering component.

**Pilot only.** Make a verified backup and fully stop any older register before opening an existing store. Never run two versions on the same data. A version 2 store uses the same database schema. Opening a version 1 store upgrades it after a snapshot. Hardware checks and Windows and macOS acceptance are outstanding.

## Start here

- **Ubuntu** — open Narin POS Desktop from the applications menu or run `./start.sh` in this prepared workspace. The portable ZIP includes Install-Ubuntu.sh to add a menu shortcut and Start-Linux.sh to start the app. Keep the extracted files in place. Requires GTK 3 and WebKitGTK 4.1.
- **Windows** — run Narin-Setup-3.exe and use the desktop shortcut. Microsoft WebView2 Runtime is required. An offline installer for the runtime can be used separately.
- **Portable ZIP** — extract Narin-Desktop-3.zip. Open the matching platform and processor folder under Narin-POS/app. Use NarinPOS.exe on Windows, Narin POS.app on macOS or NarinPOS on Linux.
- **Trial store** — on this Ubuntu workspace run `NARIN_DATA="$HOME/.local/share/NarinTrial3" ./start.sh` to keep sample data separate.

Read [installation and recovery](docs/Installation.md) and the [operator guide](docs/User-guide.md). Press F11 to toggle full screen, F2 to search and F4 to take payment.

## Features and boundaries

- Checkout supports keyboard-mode scanners, search, pieces and kilograms, fixed IQD discounts, mixed tender recording, partial returns and printed receipt copies. Card authorization and refunds happen separately at your terminal.
- Manage suppliers, categories, brands, purchase orders, adjustments and movement history. Each product has one expiry date. Separate different expiry batches into distinct barcodes.
- Review cash shifts, expenses, period sales, gross profit, best sellers and current inventory value. Export six Excel sheets or a printable PDF.
- Owner, manager and cashier roles have permission checks in C#. Generate the owner recovery code in Team before relying on it. Database and backup files are unencrypted. Restrict local access and protect storage.
- Use English, Sorani Kurdish or Arabic. Catalog data remains as entered. Workbook headings and some technical diagnostics and audit descriptions use English.

## Build and test

Build with .NET 10 and Node.js with npm on Linux. Restore the locked packages once or use a populated cache. Node and npm are only needed during development. NSIS 3 is required for the Windows installer. Use the following commands from the project root.

~~~sh
npm ci --prefix src/Market.Desktop --ignore-scripts --no-audit --no-fund
dotnet test Market.slnx
dotnet publish src/Market.Desktop -c Release -r linux-x64 --self-contained true -o publish/v3/linux-x64
xvfb-run -a -s "-screen 0 1440x900x24" bash tests/desktop-linux.sh
WINDOWS_INSTALLER=1 python3 scripts/package-desktop.py
~~~

The desktop smoke test uses Xvfb, XTest, xdotool, Python 3 with PyGObject and GTK 3 at the default Ubuntu scale. It creates a disposable store, saves reports and verifies a forced restart and restore. Set MAKENSIS and NSISDIR for a nonstandard compiler location. Omit WINDOWS_INSTALLER to build just the combined ZIP. Outputs go in publish/v3.

For compatibility checks only, the earlier Market.Web project can still run independently. Publish it to publish/v2/linux-x64, then run `node tests/browser.cjs` with Chrome and playwright-core, followed by `python3 tests/recovery.py`. These tests use temporary stores and loopback ports.

In this workspace add `$PWD/.dotnet` to PATH, set DOTNET_CLI_HOME to `$PWD/.cli` and NUGET_PACKAGES to `$PWD/.nuget`. Use `--source "$PWD/.nuget" -p:NuGetAudit=false` for an offline restore from the populated cache. Review dependencies separately before rollout.

See [architecture](docs/architecture.md) and [verification](docs/Verification.md) for design decisions, coverage and remaining checks.
