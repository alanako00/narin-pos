using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Market.Core;

public sealed partial class Shop
{
    static string WarrantyEnd(string day,int months)=>DateOnly.ParseExact(day,"yyyy-MM-dd",CultureInfo.InvariantCulture)
        .AddMonths(months).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    static void IssueWarranties(SqliteConnection db,string receipt,string day)
    {
        var rules=db.Query("""
            SELECT l.product,w.months FROM line l JOIN warranty_rule w ON w.product=l.product
            WHERE l.receipt=@p0 AND EXISTS(SELECT 1 FROM business_settings WHERE warranty_tracking=1)
            """,r=>(Product:r.GetString(0),Months:r.GetInt32(1)),receipt);
        foreach(var rule in rules)
            db.Run("INSERT INTO warranty VALUES(@p0,@p1,@p2)",receipt,rule.Product,WarrantyEnd(day,rule.Months));
    }

    // Changing a product's future coverage never changes an issued warranty.
    public void SaveWarranty(string user,WarrantyInput input)=>Write(db=>{
        RequireFeature(db,user,Feature.Warranties);
        if(input.Months is <0 or >120 || (input.Receipt!=null && input.Months==0))
            throw new StoreError("Enter 1 to 120 months.");
        if(db.Value<long>("SELECT count(*) FROM product WHERE id=@p0",input.Product)!=1)
            throw new StoreError("Product not found.");
        if(input.Receipt!=null)
        {
            var sale=Details(db,input.Receipt);
            if(sale.Original!=null||!sale.Items!.Any(x=>x.Id==input.Product && x.Quantity>x.Returned && x.WarrantyUntil==null))
                throw new StoreError("Choose an unreturned sale item without a warranty.");
            var day=db.Value<string>("SELECT day FROM receipt WHERE id=@p0",input.Receipt)!;
            db.Run("INSERT INTO warranty VALUES(@p0,@p1,@p2)",input.Receipt,input.Product,WarrantyEnd(day,input.Months));
        }
        else if(input.Months==0)db.Run("DELETE FROM warranty_rule WHERE product=@p0",input.Product);
        else db.Run("""
            INSERT INTO warranty_rule VALUES(@p0,@p1)
            ON CONFLICT(product) DO UPDATE SET months=excluded.months
            """,input.Product,input.Months);
        Audit(db,user,"Warranty tracking",$"{input.Product} · {input.Receipt??"Future sales"} · {input.Months}");
        return true;
    });

    public List<WarrantyRow> Warranties(string user)
    {
        using var db=Open();
        RequireFeature(db,user,Feature.Warranties);
        var now=Now;
        return db.Query("""
            WITH coverage AS (
              SELECT r.id,r.number,r.day,l.name,l.barcode,COALESCE(i.buyer,c.name) buyer,s.code,
                CASE WHEN s.code IS NOT NULL THEN EXISTS(
                  SELECT 1 FROM serial_unit u WHERE u.sale=r.id AND u.product=l.product AND u.code=s.code)
                ELSE l.quantity-COALESCE((SELECT SUM(b.quantity) FROM receipt f JOIN line b ON b.receipt=f.id
                  WHERE f.original=r.id AND b.product=l.product),0) END remaining,p.weighted,w.expires
              FROM warranty w JOIN receipt r ON r.id=w.receipt
              JOIN line l ON l.receipt=w.receipt AND l.product=w.product
              JOIN product p ON p.id=l.product
              LEFT JOIN line_serial s ON s.receipt=w.receipt AND s.product=w.product
              LEFT JOIN customer c ON c.id=r.customer LEFT JOIN invoice i ON i.receipt=r.id
            )
            SELECT *,CASE WHEN remaining=0 THEN 'Returned' WHEN expires<@p0 THEN 'Expired'
                WHEN expires<=@p1 THEN 'Expiring soon' ELSE 'Active' END
            FROM coverage ORDER BY number DESC,name,code
            """,r=>new WarrantyRow(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),
                r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6),r.GetInt32(7),r.GetBoolean(8),
                r.GetString(9),r.GetString(10)),Day(now),Day(now.AddDays(30)));
    }
}
