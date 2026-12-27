# Narin POS security

## Protect store data

Narin POS stores the working database and backups as SQLite files. Anyone who can read these files outside the app may be able to read business records. Keep the store folder private, restrict computer access and protect the computer and removable backup drives with device encryption. Keep a separate recovery copy and test restoring it in an empty folder.

Use separate accounts for each operator. Keep the owner recovery code offline. Disable access for former employees. The owner can review sign-in failures, account changes, serial adjustments and invoice issuance under Audit.

Use one register per database directory. The browser version listens on the local loopback address. Do not expose it through a network proxy or forward its port. Install a current build on every computer that opens a schema 10 store.

## What verification covers

Backup and restore checks cover SQLite integrity, foreign keys, owner presence, inventory movements, receipt totals and applicable refund, customer, supplier and serial balances. These checks can detect some inconsistencies. They cannot prove who created a file or that a backup represents the latest closing balance.

## Reporting a concern

Report problems privately to the maintainer. Include the app build, operating system and steps using a disposable test store. Keep live databases, backups, passwords, recovery codes, customer information and payment details out of public issues and screenshots.
