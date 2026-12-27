# Narin POS Desktop 3.1.1 · installation, upgrades and recovery

## Before installing

Use a test computer or an isolated trial folder. Set the correct date, time and time zone. Use a protected operating system account for the store. The app ships with .NET and SQLite. No web server or internet connection is needed. Run one register per computer.

For an existing store, make a manual backup in the old register. Keep a separate protected copy. Record the last receipt number, inventory and report totals. Sign out and close the old application. Stop any earlier browser server with Ctrl+C. Preserve its files. Never run an older register at the same time as Desktop.

## Windows setup

1. Copy Narin-Setup.exe to the Windows computer. Start with an isolated test PC. The installer is unsigned. Verify its origin and follow local approval procedures. No separate runtime or WebView2 installation is needed.
2. Back up an existing store and close the old app. If Desktop 3.0 was installed, remove it through Installed Apps first so shortcuts from the two versions cannot conflict. Keep the separate data directory.
3. Run Narin-Setup.exe under the intended Windows account. Setup selects x86, x64 or ARM64 automatically and creates desktop and Start menu shortcuts. Open Narin POS Desktop. The application uses Microsoft WPF and .NET 10. A supported Windows version and compatible hardware are required.
4. Program files are in %LOCALAPPDATA%\Programs\NarinPOS31. The store remains in %LOCALAPPDATA%\NarinPOS. To use a separate trial store, open a new Command Prompt after closing any existing register.

    cd /d "%LOCALAPPDATA%\Programs\NarinPOS31"
    set "NARIN_DATA=%LOCALAPPDATA%\NarinTrial31"
    NarinPOS.exe

5. Close the app before updating or uninstalling. Use Installed Apps for removal. Personal store data and backups remain outside the installation directory.

## Local Ubuntu x64 installation

Use the desktop or application menu shortcut on the development PC. The GTK 3 and WebKitGTK 4.1 application runs from ~/.local/lib/narin-pos. Store data defaults to ~/.local/share/NarinPOS. For a separate trial, run the following command.

    NARIN_DATA="$HOME/.local/share/NarinTrial31" "$HOME/.local/lib/narin-pos/NarinPOS"

On both platforms the active file is market.db. NARIN_DATA specifies a directory. Never use removable, synchronized or network storage for the active database. Select sample products only in a trial.

## First launch and migration

The current register upgrades schema 1 through 9 databases to schema 10. The first connection checks the database, saves a verified before-upgrade snapshot under backups, and runs the schema changes in a transaction. Owner and cashier accounts, inventory, orders and sales are retained. Version 1 sales have no retrospective drawer shifts. Verify the previous login, counts, selected receipts, returns and totals before entering new data. On a real store, an unexpected setup screen means you should stop and check the data folder.

Earlier builds cannot read schema 10. To roll back, stop the register, preserve the entire upgraded folder and use the pre-upgrade backup with the old build in a separate directory. Sales after that backup require reconciliation.

## Backups and USB storage

A local snapshot is made before the first transactional change after setup each local day. It does not include the rest of the day. Use Backups → Create backup at shift close. Leave the path blank for the shop's backups folder or use Choose folder to select an existing absolute directory on a mounted USB device such as E:\Narin or /media/alan/STORE/Narin. The path is on this computer. Wait for the exact saved filename and verification confirmation before safely ejecting the drive. A folder created in place of a missing USB mount could be local. Verify the actual device.

Snapshots are separate SQLite files. They contain business records, account hashes and any active recovery-code verifier. Protect both local and external files. Keep an off-device copy, monitor free space and periodically test restoration. Automatic backups accumulate. A failed snapshot can block writes. Investigate permissions and free space before retrying. Never copy only the active market.db while the app is running.

## Verified restore

1. Stop the register. Keep the current data folder intact, including any WAL and SHM files. Select a trusted snapshot made by Narin. Choose a **new empty directory** on a local drive.
2. Run the restore command in the application directory. Windows Command Prompt example:

    cd /d "%LOCALAPPDATA%\Programs\NarinPOS31"
    start "" /wait NarinPOS.exe --restore "E:\Narin\manual-example.db" "%LOCALAPPDATA%\NarinRecovered"
    if errorlevel 1 exit /b 1
    set "NARIN_DATA=%LOCALAPPDATA%\NarinRecovered"
    NarinPOS.exe

   On the local Ubuntu PC use the following commands.

    cd "$HOME/.local/lib/narin-pos"
    ./NarinPOS --restore "/media/alan/STORE/Narin/manual-example.db" "$HOME/NarinRecovered"
    NARIN_DATA="$HOME/NarinRecovered" ./NarinPOS

   Replace the example filename. Use the indicated launch command only on restore exit code 0. The Windows GUI program has no console output.
3. The command checks SQLite integrity, foreign keys, schema, active owner, receipt totals and movement balances. It verifies the new copy and upgrades an older snapshot in that folder. It refuses a nonempty destination. Failure leaves the original live folder untouched.
4. Sign in with the credentials from the backup. Check the latest sale, cash counts, reports and products against your closing records. Reconcile missing activity and replace credentials or recovery codes that changed after the snapshot.
5. Stop the test instance. To resume normal launches, rename the original data folder to a safe, unused name while the application is closed, then move the entire verified folder into its default location. Never combine files from the two folders. Retain the old folder until the owner accepts recovery.

## Unexpected shutdown

After a crash, keep all database files together. Restart a single instance and check the last receipt, drawer and stock before repeating a sale. If validation fails, preserve the folder for investigation and rehearse the most recent verified snapshot in another location. A drive failure can destroy both the active database and local backups.
