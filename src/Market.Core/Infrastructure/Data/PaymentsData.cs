namespace Market.Core.Infrastructure;

internal static class PaymentsData
{
    internal static string? PaymentRequest(StoreSession db, string id) =>
        db.Connection.Value<string>("SELECT request FROM receipt WHERE id=@p0", id);

    internal static long HeldCount(StoreSession db, Payment payment, string user) =>
        db.Connection.Value<long>("SELECT count(*) FROM held_sale WHERE id=@p0 AND employee=@p1",payment.Held,user);

    internal static int AddReceipt(StoreSession db, string id, string user, Payment payment, DateTimeOffset now, long total, long cash, long card, long credit, string request, string? shift, SaleQuote quote, string? customer) =>
        db.Connection.Run("""
            INSERT INTO receipt(id,branch,employee,original,occurred,day,total,cash,request,shift_id,discount,card,customer,credit)
            SELECT @p0,branch,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12 FROM store
            """, id, user, payment.Original, now.ToString("O"), Day(now), total, cash + card+credit, request, shift, quote.Discount+quote.OfferDiscount, card,customer,credit);

    internal static int AdjustStock(StoreSession db, int delta, SaleLine x) =>
        db.Connection.Run("""
                UPDATE product SET stock=stock+@p0,revision=revision+1
                WHERE id=@p1 AND stock+@p0 BETWEEN 0 AND @p2
                """, delta, x.Id, StoreLimits.Stock);

    internal static int AddLine(StoreSession db, string id, SaleLine x) =>
        db.Connection.Run("""
                INSERT INTO line(receipt,product,name,barcode,quantity,price,cost,net,basis,unit_label)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
                """, id, x.Id, x.Name, x.Barcode, x.Quantity, x.Price, x.Cost, x.Net, x.Basis,x.UnitLabel);

    internal static int RemoveHeld(StoreSession db, Payment payment, string user) =>
        db.Connection.Run("DELETE FROM held_sale WHERE id=@p0 AND employee=@p1",payment.Held,user);
}
