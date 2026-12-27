using Microsoft.Data.Sqlite;

namespace Market.Core;

public sealed partial class Shop
{
    const string InvoiceQuery = """
        SELECT i.number,i.receipt,r.number,i.issued,i.seller,i.address,i.phone,i.buyer,i.due,i.note,r.total
        FROM invoice i JOIN receipt r ON r.id=i.receipt
        """;

    static InvoiceHeader ReadInvoice(SqliteDataReader r) =>
        new(r.GetInt64(0),r.GetString(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetString(5),
            r.GetString(6),r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.GetString(9),r.GetInt64(10));

    public List<InvoiceHeader> Invoices(string user,long? number=null)
    {
        using var db=Open();
        Authorize(db,user,true);
        return number==null ? db.Query(InvoiceQuery+" ORDER BY i.number DESC LIMIT 100",ReadInvoice)
            : db.Query(InvoiceQuery+" WHERE i.number=@p0",ReadInvoice,number);
    }

    static Invoice? FindInvoice(SqliteConnection db,string receipt)
    {
        var header=db.Query(InvoiceQuery+" WHERE i.receipt=@p0",ReadInvoice,receipt).SingleOrDefault();
        return header==null ? null : new(header,Details(db,receipt));
    }

    public Invoice? GetInvoice(string user,string receipt)
    {
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:true);
        Authorize(db,user,true);
        return FindInvoice(db,receipt);
    }

    public Invoice IssueInvoice(string user,InvoiceRequest input)=>Write(db=>{
        Authorize(db,user,true);
        var sale=Details(db,input.Receipt);
        var buyer=sale.CustomerName??Required(input.Buyer);
        var note=string.IsNullOrWhiteSpace(input.Note)?"":Required(input.Note,240);
        var due=Expiry(input.Due);
        if(FindInvoice(db,input.Receipt) is { } existing)
        {
            if(existing.Header.Buyer!=buyer||existing.Header.Note!=note||existing.Header.Due!=due)
                throw new StoreError("An invoice already exists for this receipt.");
            return existing;
        }
        if(sale.Original!=null||sale.Refunded!=0)throw new StoreError("Choose a sale without refunds.");
        var now=Now;
        if(due!=null && string.CompareOrdinal(due,Day(now))<0)throw new StoreError("Due date cannot be before issue date.");
        db.Run("""
            INSERT INTO invoice(receipt,employee,issued,seller,address,phone,buyer,due,note)
            SELECT @p0,@p1,@p2,s.name,COALESCE(t.address,''),COALESCE(t.phone,''),@p3,@p4,@p5
            FROM store s LEFT JOIN receipt_settings t ON t.singleton=s.singleton
            """,sale.Id,user,now.ToString("O"),buyer,due,note);
        var invoice=FindInvoice(db,sale.Id)!;
        Audit(db,user,"Invoice",$"#{invoice.Header.Number} · receipt #{sale.Number}");
        return invoice;
    });
}
