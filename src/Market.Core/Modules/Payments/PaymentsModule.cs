using System.Text.Json;

namespace Market.Core.Modules.Payments;

internal sealed class PaymentsModule(IStoreTransactions store, ISalePosting sales, IStockPosting stock, ICustomerPosting customers, IShiftPosting finance) : IPayments
{
    public Receipt Pay(string user, Payment payment) => store.Write(db =>
    {
        var refund = payment.Original != null;
        var staff = Demand(db, user, refund ? "returns" : "checkout");
        if (payment.Id == Guid.Empty) throw new StoreError("Check product quantities and duplicates.");
        RequireItems(payment.Items);
        var id = payment.Id.ToString("N");
        var request = JsonSerializer.Serialize(new { user, payment });
        var previous = PaymentsData.PaymentRequest(db, id);
        if (previous != null)
        {
            if (previous != request) throw new StoreError("This payment reference has already been used.");
            return sales.Details(db, id);
        }
        if (payment.Held != null) Demand(db,user,"heldSales",settlement:true);
        if (payment.Customer != null) Demand(db,user,"customers");
        if (payment.Held != null && (refund || PaymentsData.HeldCount(db, payment, user) != 1))
            throw new StoreError("Held sale not found.");
        var now = store.Now;
        var original = refund ? sales.Details(db, payment.Original!) : null;
        if (original?.Original != null || (refund && (payment.Discount != 0 || payment.Card != 0 || payment.Credit != 0 || payment.Percent != 0 || payment.Customer != null)))
            throw new StoreError("Refunds must use the original sale.");
        var (lines, quote) = sales.Price(db, payment.Items, original, payment.Discount, payment.Percent, payment.ApplyOffers, Day(now));
        if (original != null) TradeRules.CheckReturn(db, original, now);
        else TradeRules.CheckDiscount(db,staff,quote);
        var total = quote.Total;
        if (payment.ExpectedTotal != null && payment.ExpectedTotal != total) throw new StoreError("Prices or offers changed. Review the payment again.");
        if (total <= 0) throw new StoreError("Combine small returns into one refund worth at least 1 IQD.");
        var customer = original == null ? payment.Customer : original.Customer;
        if (customer != null) customers.RequireCustomer(db, customer);
        var (cash, card, credit) = (payment.Cash, payment.Card, payment.Credit);
        if (original != null) (cash, card, credit) = RefundAmounts(db, original, total);
        if (card < 0 || card > total || credit < 0 || credit > total - card || (credit > 0 && customer == null) ||
            cash < total - card - credit || cash > StoreLimits.Tender - card - credit || (credit > 0 && cash != total - card - credit))
            throw new StoreError("Check cash and card amounts.");
        if (!refund && credit > 0 && db.Plan.Rules.CreditLimit is long limit &&
            customers.CustomerBalance(db,customer!) > limit - credit)
            throw new StoreError("Customer credit limit exceeded.");
        var shift = finance.EnsureShift(db, user, now);
        PaymentsData.AddReceipt(db, id, user, payment, now, total, cash, card, credit, request, shift, quote, customer);
        for (int i = 0; i < lines.Count; i++)
        {
            PaymentsData.AddLine(db, id, lines[i]);
            stock.PostLine(db, user, id, lines[i], payment.Items[i], original);
        }
        if (!refund) sales.IssueWarranties(db, id, Day(now));
        var result = sales.Details(db, id);
        if (credit > 0) customers.RecordCredit(db, user, customer!, refund ? -credit : credit, refund ? "Credit return" : "Credit sale", id);
        if (payment.Held != null) PaymentsData.RemoveHeld(db, payment, user);
        store.Audit(db, user, refund ? "Refund" : "Sale", $"#{result.Number} · {total} IQD · {payment.Discount} off");
        return result;
    });

    // Preview and posting read the original receipt and current debt in one snapshot.
    // Posting always recalculates under the write lock.
    public RefundQuote PreviewRefund(string user, RefundRequest request)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "returns");
        RequireItems(request.Items);
        var original = sales.Details(db, request.Receipt);
        if (original.Original != null) throw new StoreError("Refunds must use the original sale.");
        TradeRules.CheckReturn(db, original, store.Now);
        var (_, quote) = sales.Price(db, request.Items, original, 0, 0, false, Day(store.Now));
        return RefundAmounts(db, original, quote.Total);
    }

    RefundQuote RefundAmounts(StoreSession db, Receipt original, long total)
    {
        long card = MoneyMath.Prorate(original.Card, original.Refunded + total, original.Total) - original.CardRefunded;
        long credit = 0;
        if (original.Credit > 0 && original.Customer != null)
        {
            long noncard = original.Total - original.Card;
            long previous = original.Refunded - original.CardRefunded;
            long allocated = MoneyMath.Prorate(original.Credit, previous + total - card, noncard)
                - MoneyMath.Prorate(original.Credit, previous, noncard);
            credit = Math.Min(allocated, customers.CustomerBalance(db, original.Customer));
        }
        return new(total - card - credit, card, credit);
    }
}
