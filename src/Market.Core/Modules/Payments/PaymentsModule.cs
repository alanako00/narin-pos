using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Market.Core.Modules.Payments;

internal sealed class PaymentsModule(StoreDatabase store, ISalePosting sales, IStockPosting stock, ICustomerPosting customers, IShiftPosting finance) : IPayments
{
    public Receipt Pay(string user, Payment payment) => store.Write(db =>
    {
        var refund = payment.Original != null;
        Authorize(db, user, refund);
        if (payment.Id == Guid.Empty || payment.Items is not { Length: > 0 and <= StoreLimits.TransactionLines } ||
           payment.Items.Any(i => i == null || i.Quantity is < 1 or > StoreLimits.Stock || string.IsNullOrWhiteSpace(i.Id)) ||
           payment.Items.DistinctBy(x => x.Id).Count() != payment.Items.Length)
            throw new StoreError("Check product quantities and duplicates.");
        var id = payment.Id.ToString("N");
        var request = JsonSerializer.Serialize(new { user, payment });
        var previous = db.Value<string>("SELECT request FROM receipt WHERE id=@p0", id);
        if (previous != null)
        {
            if (previous != request) throw new StoreError("This payment reference has already been used.");
            return sales.Details(db, id);
        }
        if(payment.Held!=null&&(refund||db.Value<long>("SELECT count(*) FROM held_sale WHERE id=@p0 AND employee=@p1",payment.Held,user)!=1))
            throw new StoreError("Held sale not found.");
        var now = store.Now;
        var original = refund ? sales.Details(db, payment.Original!) : null;
        if (original?.Original != null || (refund && (payment.Discount != 0 || payment.Card != 0||payment.Credit!=0||payment.Percent!=0||payment.Customer!=null)))
            throw new StoreError("Refunds must use the original sale.");
        var (lines, quote) = sales.Price(db, payment.Items, original, payment.Discount, payment.Percent, payment.ApplyOffers, Day(now));
        var total = quote.Total;
        if(payment.ExpectedTotal!=null&&payment.ExpectedTotal!=total)throw new StoreError("Prices or offers changed. Review the payment again.");
        if (total <= 0) throw new StoreError("Combine small returns into one refund worth at least 1 IQD.");
        var card = original == null ? payment.Card :
            MoneyMath.Prorate(original.Card, original.Refunded + total, original.Total) - original.CardRefunded;
        string? customer=refund?original!.Customer:payment.Customer;
        if(customer!=null)customers.RequireCustomer(db,customer);
        long credit=payment.Credit;
        if(refund)
        {
            credit=0;
            if(original!.Credit>0&&customer!=null)
            {
                var noncard=original.Total-original.Card;
                var previousNoncard=original.Refunded-original.CardRefunded;
                var allocated=MoneyMath.Prorate(original.Credit,previousNoncard+total-card,noncard)-
                    MoneyMath.Prorate(original.Credit,previousNoncard,noncard);
                credit=Math.Min(allocated,customers.CustomerBalance(db,customer));
            }
        }
        var cash = refund ? total - card-credit : payment.Cash;
        if (card < 0 || card > total || credit<0||credit>total-card||(credit>0&&customer==null)||
            cash < total - card-credit || cash > StoreLimits.Tender - card-credit || (credit>0&&cash!=total-card-credit))
            throw new StoreError("Check cash and card amounts.");
        var shift = finance.EnsureShift(db, user, now);
        db.Run("""
            INSERT INTO receipt(id,branch,employee,original,occurred,day,total,cash,request,shift_id,discount,card,customer,credit)
            SELECT @p0,branch,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12 FROM store
            """, id, user, payment.Original, now.ToString("O"), Day(now), total, cash + card+credit, request, shift, quote.Discount+quote.OfferDiscount, card,customer,credit);
        for (int i=0; i<lines.Count; i++)
        {
            var x = lines[i];
            var delta = refund ? x.Quantity : -x.Quantity;
            if (x.TrackStock&&db.Run("""
                UPDATE product SET stock=stock+@p0,revision=revision+1
                WHERE id=@p1 AND stock+@p0 BETWEEN 0 AND @p2
                """, delta, x.Id, StoreLimits.Stock) != 1) throw new StoreError($"Check available stock for {x.Name}.");
            db.Run("""
                INSERT INTO line(receipt,product,name,barcode,quantity,price,cost,net,basis,unit_label)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
                """, id, x.Id, x.Name, x.Barcode, x.Quantity, x.Price, x.Cost, x.Net, x.Basis,x.UnitLabel);
            stock.RecordSerials(db,id,payment.Items[i],original);
            if(x.TrackStock)stock.Move(db, user, x.Id, delta, refund ? "Return" : "Sale", id);
        }
        if(!refund)sales.IssueWarranties(db,id,Day(now));
        var result = sales.Details(db, id);
        if(credit>0)customers.RecordCredit(db,user,customer!,refund?-credit:credit,refund?"Credit return":"Credit sale",id);
        if(payment.Held!=null)db.Run("DELETE FROM held_sale WHERE id=@p0 AND employee=@p1",payment.Held,user);
        store.Audit(db, user, refund ? "Refund" : "Sale", $"#{result.Number} · {total} IQD · {payment.Discount} off");
        return result;
    });
}
