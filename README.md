# Narin POS

Narin is a single-computer offline checkout and inventory pilot. The app and SQLite database run on the same computer. It needs a modern browser and uses no remote service, paid API, domain or hosting account. The x64 packages include the .NET runtime.

## Start

- Ubuntu x64 — in the project folder or extracted linux-x64 folder, run `./start.sh` in a terminal.
- Windows x64 — extract the entire ZIP, open win-x64 and double-click `Start-Narin.cmd`. Keep all the bundled files together.
- Keep the terminal open while using the register. If your browser does not open, visit http://127.0.0.1:5278 on this computer. Stop the app with Ctrl+C in its terminal. Only run one copy at a time.
- On first launch, create your owner account and choose a password with at least 10 characters. Keep it safe. This version has no password recovery. Use the same operating system account each time.

## Try a sale

For practice on Ubuntu, run `NARIN_DATA="$HOME/.local/share/NarinPractice" ./start.sh` from the project directory. This keeps practice records separate from the normal register. Choose the sample catalog during practice setup. For a real store, start normally and leave the sample box unchecked. Samples become ordinary product records in the current database.

1. In Checkout, type or scan 1001 and press Enter. Add another milk with +, then select White bread. A USB keyboard-mode scanner should send Enter after each barcode.
2. Select Take payment. Enter 5000. The total should be 4,000 IQD and change 1,000 IQD. Complete the sale once. If interrupted, look in Receipts before trying again.
3. Print the receipt, or enable the print dialog at each checkout. Select 80 mm paper and turn off browser headers and footers. Test the driver and margins with your actual printer.
4. As owner, open the receipt and return one milk. Check Reports for 2,500 IQD in net sales and 750 IQD in gross profit. The sample milk stock should be 31. The refund assumes the returned item can be sold again.
5. Stop the practice instance before starting the normal register.

## Daily operations

- Add suppliers first. In Inventory, enter unique barcodes, unit costs, sale prices, stock on hand and low-stock levels. Editing stock sets the absolute count. Low stock includes the threshold itself.
- Create cashier accounts in Team. Cashiers can sell, read receipts and reprint them. Owners also manage products, stock, suppliers, refunds, staff, reports and backups. Sign out when changing operators. Sessions expire after eight hours or when the server stops. An unfinished cart is lost on reload.
- Reports use the computer’s local calendar. Set the clock and time zone correctly. Net sales equal sales less refunds. Gross profit subtracts the cost of sold units and reverses the original cost on returns. It excludes rent, wages and other expenses. This version handles whole items, whole IQD, cash payments and a maximum of 200 distinct lines per sale.
- No tax calculation, weighted products, card integration, discounts, silent printing, multi-register networking or branch synchronization are included. Validate your local receipt requirements, security, devices and recovery process before live sales.

## Backups and recovery

The data folder defaults to `~/.local/share/NarinPOS` on Ubuntu and `%LOCALAPPDATA%\NarinPOS` on Windows. An explicit NARIN_DATA directory overrides it. The active database is market.db. Never share it over a network or sync it while running.

After setup, the first attempted write each local day creates a verified snapshot of the previous state under backups. A snapshot failure can block writes. Use Backups → Create backup after closing the till to include the latest sales. Copy the verified file to separate, protected storage. A local snapshot alone cannot protect against disk loss. Backups accumulate until you archive or remove them. Monitor free space.

To rehearse a restore, stop the app. In a new empty directory, copy a verified snapshot and name the copy market.db. Point NARIN_DATA at that directory and start the app. Check the last sale, staff login, stock and report totals. A first-time setup screen means the wrong file or folder was selected. Stop and check the path. To recover the live register, stop the app, preserve the original data directory intact under another name, then put the verified copy in a fresh normal data directory. Never mix a restored file with old -wal or -shm files. Reconcile any sales made after the snapshot.

SQLite data and backup files are unencrypted. Protect the OS account, disk and external copies. Anyone with access to the application files or database can bypass the UI roles. The server accepts connections only at the loopback address. Do not expose it via a proxy.

## Development from source

The solution uses .NET 10, ASP.NET Core and Microsoft.Data.Sqlite. From the source root with the SDK installed, use `dotnet test Market.slnx` and `dotnet run --project src/Market.Web`. Initial package restore needs NuGet access or a local cache. For this Ubuntu workspace only, the SDK and packages are cached in .dotnet and .nuget. Set PATH to include "$PWD/.dotnet", DOTNET_CLI_HOME to "$PWD/.cli" and NUGET_PACKAGES to "$PWD/.nuget" if needed.

Run `./scripts/package.sh` on Linux with zip and tar installed to regenerate both self-contained releases. Run `node tests/browser.cjs` with playwright-core installed and Chrome available to test the published Linux app. Close any running register first. The browser test uses temporary data. The design and expansion plan are in docs/architecture.md in the source folder.
