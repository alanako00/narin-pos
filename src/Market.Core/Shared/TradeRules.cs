using System.Globalization;

namespace Market.Core;

internal static class TradeRules
{
    internal static void CheckDiscount(StoreSession db, Staff staff, SaleQuote quote)
    {
        if (staff.Manager) return;
        var net = quote.Gross - quote.OfferDiscount;
        if ((decimal)quote.Discount * 100 > (decimal)net * db.Plan.Rules.CashierDiscountPercent)
            throw new StoreError("Discount exceeds the cashier limit.");
    }

    internal static void CheckReturn(StoreSession db, Receipt original, DateTimeOffset now)
    {
        if (db.Plan.Rules.ReturnDays is not int days) return;
        var sale = DateOnly.ParseExact(original.Occurred[..10],"yyyy-MM-dd",CultureInfo.InvariantCulture);
        var age = DateOnly.FromDateTime(now.Date).DayNumber - sale.DayNumber;
        if (age < 0 || age > days) throw new StoreError("Outside the allowed return period.");
    }
}
