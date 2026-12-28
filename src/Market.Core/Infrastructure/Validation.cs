using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

internal static class Validation
{
    internal static StoreError UnsupportedVersion(long version) =>
        new($"[DB-VERSION] Unsupported database version {version}. This build reads versions 1 to 11.");

    internal static void Check(SqliteConnection db, bool full, bool allowUninitialized = false, ConfigurationReader? reader = null)
    {
        var version = db.Value<long>("PRAGMA user_version");
        if (version is < 1 or > 11) throw UnsupportedVersion(version);
        // Large verification scans revisit random product and movement pages.
        // This bounded cache is connection-local and dies with the verification connection.
        if (full) db.Run("PRAGMA cache_size=-16384");
        if (db.Value<string>(full ? "PRAGMA integrity_check" : "PRAGMA quick_check") != "ok")
            throw new StoreError("[DB-INTEGRITY] SQLite integrity check failed. Preserve the files and verify a separate backup.");
        if (db.Value<long>("SELECT EXISTS(SELECT 1 FROM pragma_foreign_key_check)") != 0)
            throw new StoreError("[DB-LINK] A database record references a missing record. Check a separate backup.");

        // A new or upgraded register can be waiting for first setup. Never restore
        // such a file as a store or offer setup over existing business records.
        var stores = db.Value<long>("SELECT count(*) FROM store");
        if (stores == 0 && db.Value<long>("""
                SELECT EXISTS(SELECT 1 FROM employee) OR EXISTS(SELECT 1 FROM supplier)
                    OR EXISTS(SELECT 1 FROM product) OR EXISTS(SELECT 1 FROM receipt)
                    OR EXISTS(SELECT 1 FROM line) OR EXISTS(SELECT 1 FROM movement)
                """) == 0 &&
            (version < 2 || db.Value<long>("""
                SELECT EXISTS(SELECT 1 FROM shift) OR EXISTS(SELECT 1 FROM expense)
                    OR EXISTS(SELECT 1 FROM purchase) OR EXISTS(SELECT 1 FROM purchase_item)
                """) == 0) &&
            (version < 5 || db.Value<long>("SELECT EXISTS(SELECT 1 FROM customer)") == 0))
        {
            if (allowUninitialized) return;
            throw new StoreError("[DB-EMPTY] Store setup was never completed. Choose a backup of an initialized store.");
        }
        if (stores != 1)
            throw new StoreError("[DB-STORE] Expected one store record. Check the data folder and preserve the original files.");
        if (db.Value<long>("SELECT count(*) FROM employee WHERE manager=1 AND active=1") != 1)
            throw new StoreError("[DB-OWNER] Expected exactly one active owner. Verify a separate backup before recovery.");
        if (version >= 11)
        {
            reader ??= new();
            if (db.Value<long>("SELECT EXISTS(SELECT 1 FROM role_assignment a JOIN employee e ON a.employee=e.id WHERE e.manager=1)") != 0)
                throw new StoreError("[DB-ROLE] The owner cannot have a custom role.");
            foreach (var value in db.Query("SELECT permissions FROM employee_role", r => r.GetString(0)))
                ConfigurationReader.ReadPermissions(value);
            if (full) reader.CheckHistory(db);
            else reader.Load(db);
        }
        if (!full) return;
        if (db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM product p WHERE stock<>COALESCE(
              (SELECT sum(delta) FROM movement m WHERE p.id=m.product),0))
            """) != 0)
            throw new StoreError("[DB-STOCK] Product stock disagrees with movement history. Preserve the files and reconcile before recovery.");
        if (version >= 9) CheckSerials(db);
        if (version >= 10 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM warranty w JOIN receipt r ON r.id=w.receipt
                WHERE r.original IS NOT NULL OR w.expires<r.day OR date(w.expires) IS NOT w.expires)
            OR EXISTS(SELECT 1 FROM debt_reminder d JOIN receipt r ON r.id=d.receipt
                WHERE r.original IS NOT NULL OR r.credit<=0 OR d.due<r.day OR date(d.due) IS NOT d.due)
            """) != 0) throw new StoreError("Invalid warranty or debt reminder.");

        var amount = version == 1 ? "quantity*price" : "net";
        if (db.Value<long>($"SELECT count(*) FROM receipt r WHERE total<>COALESCE((SELECT SUM({amount}) FROM line WHERE receipt=r.id),0)") != 0)
            throw new StoreError("[DB-RECEIPT] A receipt total differs from its line amounts.");
        if (version >= 2 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM receipt f JOIN receipt s ON s.id=f.original
                WHERE s.original IS NOT NULL)
            OR EXISTS(SELECT 1 FROM receipt f JOIN line b ON b.receipt=f.id
                LEFT JOIN line a ON a.receipt=f.original AND a.product=b.product
                WHERE f.original IS NOT NULL GROUP BY f.original,b.product
                HAVING a.quantity IS NULL OR SUM(b.quantity)>a.quantity OR SUM(b.net)>a.net OR SUM(b.basis)>a.basis)
            OR EXISTS(SELECT 1 FROM receipt f JOIN receipt s ON s.id=f.original
                GROUP BY f.original HAVING SUM(f.total)>s.total OR SUM(f.card)>s.card)
            """) != 0) throw new StoreError("[DB-REFUND] A refund does not reconcile with its original sale.");
        // Account-wide balances alone cannot prove that a refund belongs to this sale.
        if (version >= 5 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM receipt f JOIN receipt s ON s.id=f.original
                WHERE f.original IS NOT NULL GROUP BY f.original
                HAVING SUM(f.credit)>s.credit OR MAX(f.customer IS NOT s.customer)=1)
            """) != 0)
            throw new StoreError("[DB-REFUND] Refunds exceed the original credit or refer to a different customer.");
        if (version >= 4 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM supplier_ledger GROUP BY supplier HAVING SUM(amount)<0)
            """) != 0) throw new StoreError("Invalid supplier balance.");
        if (version >= 5 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM receipt WHERE card+credit>total)
            OR EXISTS(SELECT 1 FROM customer_ledger l LEFT JOIN receipt r ON r.id=l.receipt WHERE
                (l.receipt IS NULL AND (l.shift_id IS NULL OR l.amount<>-l.cash-l.card)) OR
                (l.receipt IS NOT NULL AND (l.shift_id IS NOT NULL OR l.cash<>0 OR l.card<>0 OR r.credit=0)))
            """) != 0) throw new StoreError("Invalid payment or repayment balance.");
        if (version >= 5 && (db.Value<long>("""
            SELECT count(*) FROM receipt r WHERE credit>0 AND
              (customer IS NULL OR NOT EXISTS(SELECT 1 FROM customer_ledger l WHERE l.receipt=r.id
               AND l.customer=r.customer AND l.amount=CASE WHEN r.original IS NULL THEN r.credit ELSE -r.credit END))
            """) != 0 || db.Value<long>("""
            SELECT count(*) FROM (SELECT customer FROM customer_ledger GROUP BY customer HAVING SUM(amount)<0)
            """) != 0)) throw new StoreError("Invalid customer balance.");
    }

    static void CheckSerials(SqliteConnection db)
    {
        if (db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM product p WHERE
              (CASE WHEN p.serialized=1 THEN p.stock ELSE 0 END) <>
              (SELECT count(*) FROM serial_unit u WHERE u.product=p.id AND u.sale IS NULL))
            OR EXISTS(SELECT 1 FROM serial_unit u WHERE u.sale IS NOT NULL AND NOT EXISTS(
              SELECT 1 FROM line_serial l WHERE l.receipt=u.sale AND l.product=u.product AND l.code=u.code))
            OR EXISTS(SELECT 1 FROM line_serial s JOIN line l USING(receipt,product)
              GROUP BY s.receipt,s.product HAVING count(*)<>l.quantity)
            OR EXISTS(SELECT 1 FROM line_serial s JOIN receipt r ON r.id=s.receipt WHERE r.original IS NULL AND
              (SELECT count(*) FROM serial_unit u WHERE u.sale=s.receipt AND u.product=s.product AND u.code=s.code) +
              (SELECT count(*) FROM receipt f JOIN line_serial b ON b.receipt=f.id
                WHERE f.original=s.receipt AND b.product=s.product AND b.code=s.code) <> 1)
            """) != 0) throw new StoreError("Invalid serial balance.");
    }
}
