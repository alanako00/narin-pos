# ADR-001 • One register, local transactions

**Accepted for the pilot** · 23 December 2026

## Context

A shop must be able to sell without internet on Ubuntu or Windows. The first installation has one computer. Future installations may have several tills and branches. The owner chose a local browser app.

## Decision

A loopback-only ASP.NET Core process serves bundled HTML, CSS, JavaScript and SVG files and the JSON API. The browser holds the current cart. Market.Core authorizes operations and owns SQLite storage. Only the first owner setup can initialize the database. The server stores password hashes and keeps sessions in memory.

Every sale or return has a unique request ID. A retry with the same user and identical payload returns the existing receipt. Reusing an ID with changed details fails. An immediate SQLite transaction validates prices and quantities, updates stock, inserts a receipt and its lines, and logs stock movements. Any failed line rolls back the entire operation. Product revisions guard against stale stock edits. A return uses the original price and cost and can only cover units still eligible for return.

The local receipt number is convenient for lookup. A separate unique ID identifies each transaction and a persistent branch identifier is attached to receipts. These IDs help migration. They do not provide synchronization. The pilot reads the catalog into browser memory and limits initial rendering to 60 products.

## Alternatives and trade-offs

| Option | Operational cost and complexity | Suitable scope |
| --- | --- | --- |
| Local web app and SQLite | One process and data directory. Printing uses the browser dialog. | One store PC |
| WPF desktop | Native Windows UI and printer access. Requires a separate Ubuntu interface. | Windows-only tills |
| Branch service and PostgreSQL | Needs a maintained server, local network, access controls, monitoring and recovery procedures. | Multiple registers |

## Next decisions

1. Pilot on the intended scanner and thermal printer. Verify totals, receipt requirements, power-loss behavior and recovery on a separate machine. Confirm Kurdish and Arabic language, tax, discount and weighed-item needs.
2. For multiple registers, deploy a branch API with PostgreSQL, encrypted transport and authenticated tills. Keep one authority for local stock and test simultaneous sales and server outages. Plan how tills operate when the branch server fails.
3. For multiple branches, define ownership of catalog changes, prices, stock and transfers. Introduce a transactional outbox, idempotent consumers, checkpoints and reconciliation. Test duplicate, delayed and reordered messages and long outages before rollout.
4. Agree on tolerable data loss and recovery time. Add off-device backup scheduling, retention, restore drills and monitoring.
