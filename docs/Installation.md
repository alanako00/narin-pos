# Narin POS Desktop 3 · installation, upgrades and recovery

## Before installing

Use a test computer or an isolated trial folder. Set the correct date, time and time zone. Use a protected operating system account for the store. The app ships with .NET and SQLite. No web server or internet connection is needed. Run one register per computer.

For an existing store, make a manual backup in the old register. Keep a separate protected copy. Record the last receipt number, inventory and report totals. Sign out and close the old application. Stop any earlier browser server with Ctrl+C. Preserve its files. Never run an older register at the same time as Desktop.

## Windows x64 or ARM64

1. Verify the Microsoft WebView2 Runtime is present. If missing, obtain its standalone offline installer for the target processor before deployment. Narin does not download the runtime. The Narin installer is unsigned. Confirm the source of the files and follow local approval procedures.
2. Run Narin-Setup-3.exe under the intended user account. The installer selects the native processor and creates desktop and Start menu shortcuts. Alternatively, extract the entire portable ZIP and open NarinPOS.exe in app\win-x64 or app\win-arm64.
3. Use Narin POS Desktop to open the register. Store data defaults to %LOCALAPPDATA%\NarinPOS. To use a separate trial with the installed app, open Command Prompt and run the following commands.

    cd /d "%LOCALAPPDATA%\Programs\NarinPOS3"
    set "NARIN_DATA=%LOCALAPPDATA%\NarinTrial3"
    NarinPOS.exe

4. Close the window to stop the application. Back up before updating. To uninstall, close the app and use Installed Apps. Data and backups remain outside the program directory.

## Linux and macOS

Extract the ZIP to a local folder. From Narin-POS open the matching app subfolder. Do not move individual runtime files.

- Ubuntu requires GTK 3 and WebKitGTK 4.1. Use app/linux-x64/NarinPOS or app/linux-arm64/NarinPOS. Alternatively run ./Start-Linux.sh. Run ./Install-Ubuntu.sh once for a user menu entry. Keep the folder in place. Remove the entry by deleting narin-pos-desktop.desktop in ~/.local/share/applications. A shortcut added to ~/Desktop can be removed independently.
- macOS uses the system WebKit. Open Narin POS.app from app/osx-arm64 on Apple silicon or app/osx-x64 on Intel. The app has no Apple notarization. If policy blocks it, contact your administrator.
- On Ubuntu, data defaults to ~/.local/share/NarinPOS. On macOS the location is ~/Library/Application Support/NarinPOS. The active file is market.db. NARIN_DATA specifies a local folder. Do not use network, removable or synchronized storage for the live store.

For a separate Ubuntu trial in the extracted Narin-POS directory, run the following command. Select sample products only in a trial.

    NARIN_DATA="$HOME/.local/share/NarinTrial3" ./Start-Linux.sh

## First launch and migration

Desktop 3 reads version 2 stores directly. The first connection to a version 1 database checks its structure, saves a verified before-upgrade snapshot under backups, and runs the schema changes in a transaction. Owner and cashier accounts are retained. Old sales remain in period reports. They have no retrospective drawer shifts. Verify the previous login, counts, selected receipts, returns and totals before entering new data. On a real store, an unexpected setup screen means you should stop and check the data folder.

Version 1 cannot read version 2. To roll back, stop the register, preserve the entire upgraded folder and use the pre-upgrade backup with the old build in a separate directory. Sales after that backup require reconciliation.

## Backups and USB storage

A local snapshot is made before the first transactional change after setup each local day. It does not include the rest of the day. Use Backups → Create backup at shift close. Leave the path blank for the shop's backups folder or use Choose folder to select an existing absolute directory on a mounted USB device such as E:\Narin or /media/alan/STORE/Narin. The path is on this computer. Wait for the exact saved filename and verification confirmation before safely ejecting the drive. A folder created in place of a missing USB mount could be local. Verify the actual device.

Snapshots are separate SQLite files. They contain business records, account hashes and any active recovery-code verifier. Protect both local and external files. Keep an off-device copy, monitor free space and periodically test restoration. Automatic backups accumulate. A failed snapshot can block writes. Investigate permissions and free space before retrying. Never copy only the active market.db while the app is running.

## Verified restore

1. Stop the register. Keep the current data folder intact, including any WAL and SHM files. Select a trusted snapshot made by Narin. Choose a **new empty directory** on a local drive.
2. Run the restore command in the application directory. Windows Command Prompt example:

    cd /d "%LOCALAPPDATA%\Programs\NarinPOS3"
    start "" /wait NarinPOS.exe --restore "E:\Narin\manual-example.db" "%LOCALAPPDATA%\NarinRecovered"
    if errorlevel 1 exit /b 1
    set "NARIN_DATA=%LOCALAPPDATA%\NarinRecovered"
    NarinPOS.exe

   Linux example from the extracted Narin-POS directory on x64:

    cd app/linux-x64
    ./NarinPOS --restore "/media/alan/STORE/Narin/manual-example.db" "$HOME/NarinRecovered"
    NARIN_DATA="$HOME/NarinRecovered" ./NarinPOS

   Replace the example filename. For portable Windows or other processors, use the matching app subfolder. On macOS run ./NarinPOS from Narin POS.app/Contents/MacOS within the matching architecture folder. Use the indicated launch command only on restore exit code 0. The Windows GUI program has no console output.
3. The command checks SQLite integrity, foreign keys, schema, active owner, receipt totals and movement balances. It verifies the new copy and upgrades an older snapshot in that folder. It refuses a nonempty destination. Failure leaves the original live folder untouched.
4. Sign in with the credentials from the backup. Check the latest sale, cash counts, reports and products against your closing records. Reconcile missing activity and replace credentials or recovery codes that changed after the snapshot.
5. Stop the test instance. To resume normal launches, rename the original data folder to a safe, unused name while the application is closed, then move the entire verified folder into its default location. Never combine files from the two folders. Retain the old folder until the owner accepts recovery.

## Unexpected shutdown

After a crash, keep all database files together. Restart a single instance and check the last receipt, drawer and stock before repeating a sale. If validation fails, preserve the folder for investigation and rehearse the most recent verified snapshot in another location. A drive failure can destroy both the active database and local backups.
