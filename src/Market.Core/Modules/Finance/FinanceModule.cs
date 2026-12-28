namespace Market.Core.Modules.Finance;

internal sealed class FinanceModule(IStoreTransactions store) : IFinance, IShiftPosting
{
    public List<Shift> Shifts(string user)
    {
        using var db = store.Open();
        var staff = Authorize(db, user);
        staff = staff with { Manager = Permitted(db,staff,"shifts.manage") };
        return FinanceData.ShiftHistory(db, staff, user);
    }

    public string EnsureShift(StoreSession db, string user, DateTimeOffset at, long? opening = null)
    {
        var active = FinanceData.OpenShift(db, user).SingleOrDefault();
        if (active.Id != null)
        {
            if (opening != null) throw new StoreError("A shift is already open.");
            if (active.Day != Day(at)) throw new StoreError("Close the previous day’s shift first.");
            return active.Id;
        }
        if (opening is < 0 or > StoreLimits.OpeningCashOrExpense) throw new StoreError("Invalid opening cash.");
        var id = Key();
        FinanceData.InsertShift(db, id, user, at, opening);
        store.Audit(db, user, "Open shift", $"{opening ?? 0} IQD");
        return id;
    }

    public string StartShift(string user, long amount) => store.Write(db =>
    {
        Authorize(db, user);
        return EnsureShift(db, user, store.Now, amount);
    });

    public Shift CloseShift(string user, CloseCount count) => store.Write(db =>
    {
        var staff = Authorize(db, user);
        staff = staff with { Manager = Permitted(db,staff,"shifts.manage") };
        if (count.Amount is < 0 or > StoreLimits.Tender) throw new StoreError("Invalid closing cash.");
        if (FinanceData.CloseShift(db, count, user, staff, store.Now) != 1)
            throw new StoreError("Unable to close this shift.");
        var shift = FinanceData.FindShift(db, count).Single();
        store.Audit(db, user, "Close shift", $"{shift.Name} · {count.Amount} IQD · Δ {shift.Difference}");
        return shift;
    });

    public bool Spend(string user, Expense cost) => store.Write(db =>
    {
        Demand(db, user, "expenses");
        if (cost.Id == Guid.Empty || cost.Amount is <= 0 or > StoreLimits.OpeningCashOrExpense) throw new StoreError("Invalid expense.");
        var now = store.Now;
        var shift = cost.Drawer ? EnsureShift(db, user, now) : null;
        FinanceData.InsertExpense(db, cost with { Reason = Required(cost.Reason, 120) }, user, now, shift);
        store.Audit(db, user, "Expense", $"{cost.Reason} · {cost.Amount} IQD");
        return true;
    });
    public List<Shift> PeriodShifts(StoreSession db, string start, string end) =>
        FinanceData.PeriodShifts(db, start, end);
}
