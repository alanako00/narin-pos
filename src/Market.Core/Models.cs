namespace Market.Core;

public sealed class StoreError(string message) : Exception(message);
public record Staff(string Id, string Name, bool Manager, bool Active, bool Owner = false, int Epoch = 0, bool HasRecovery = false);
public record Login(string Name, string Password);
public record Setup(string Store, string Name, string Password, bool Samples,string BusinessType="");
public record Supplier(string? Id, string Name, string Phone);
public record Product(string? Id, string Barcode, string Name, string Category, long? Cost,
    long Price, int Stock, int Minimum, string? Supplier, string Art = "box", int Revision = 0,
    string Brand = "", bool Weighted = false, string? Expiry = null, string? Reason = null,string UnitLabel="",bool TrackStock=true,bool Serialized=false,
    string? Family=null,string? Choice=null,int WarrantyMonths=0)
{
    public string DisplayName=>VariantName(Name,Choice);
    internal static string VariantName(string name,string? option)=>
        option==null || name.EndsWith(" · "+option,StringComparison.OrdinalIgnoreCase)?name:name+" · "+option;
}
public record Item(string Id, int Quantity, long Price,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Serials=null);
public record Payment(Guid Id, Item[] Items, long Cash, string? Original = null, long Discount = 0, long Card = 0,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Held = null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Customer = null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long Credit = 0,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Percent = 0,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool ApplyOffers = false,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? ExpectedTotal = null);
public record SupplierPayment(string Supplier, long Amount, string Reason);
public record HoldRequest(string Label, Item[] Items);
public record HeldSale(string Id,string Label,string Updated,Item[] Items);
public record SupplierBalance(Supplier Supplier,long Balance);
public record SupplierEntry(string Id,string Occurred,long Amount,string Reason,string Employee);
public record Customer(string? Id,string Name,string Phone,long Balance=0);
public record CustomerEntry(string Occurred,long Amount,string Reason,string Employee,long Cash,long Card);
public record Promotion(string Product,int Percent,string Starts,string Ends);
public record SaleQuote(long Gross,long OfferDiscount,long Discount,long Total);
public record RefundRequest(string Receipt, Item[] Items);
public record RefundQuote(long Cash, long Card, long Credit);
public record QuoteRequest(Item[] Items,long Discount,int Percent,bool Offers);
public record RepaymentRequest(string Customer,Guid Reference,long Cash,long Card);
public record SoldItem(string Id, string Name, string Barcode, int Quantity, long Price, int Returned,
    long Net, bool Weighted, long Refunded,string UnitLabel="",string[]? Serials=null,string[]? ReturnableSerials=null,string? WarrantyUntil=null);
public record Receipt(long Number, string Id, string Employee, string Occurred, long Total, long Cash,
    long? Original, List<SoldItem>? Items = null, long Discount = 0, long Card = 0, long Refunded = 0, long CardRefunded = 0,
    string? Customer = null,long Credit=0,string? CustomerName=null)
{
    public long Change => Cash + Card + Credit - Total;
}
public record Summary(string Day, int Sales, long Revenue, long Refunds, long Cost,
    long Expenses = 0, long Discounts = 0, long Card = 0,long Credit=0,long CashRepayments=0,long CardRepayments=0)
{
    public long Net => Revenue - Refunds;
    public long Profit => Net - Cost;
    public long AfterExpenses => Profit - Expenses;
    public long Cash => Net - Card - Credit;
}
public record Shift(string Id, string Employee, string Name, string Day, string Opened, long Opening, string? Closed,
    long? Counted, long Sales, long Refunds, long Expenses, long Card,long CashRepayments=0,long CardRepayments=0)
{
    public long Expected => Opening + Sales - Refunds - Expenses + CashRepayments;
    public long? Difference => Counted - Expected;
}
public record Expense(Guid Id, string Reason, long Amount, bool Drawer);
public record ExpenseRow(string Day, string Employee, string Reason, long Amount, bool Drawer);
public record Change(long Number, string Occurred, string Employee, string Action, string Detail);
public record Movement(string Occurred, string Name, string Employee, int Delta, bool Weighted, string Reason, long? Receipt);
public record OrderLine(string Product, int Quantity, long Cost, string? Expiry = null);
public record Order(Guid Id, string Supplier, OrderLine[] Items);
public record Purchase(long Number, string Id, string Supplier, string Created, string State, List<OrderLine> Items);
public record Leader(string Name, string Barcode, long Quantity, bool Weighted, long Sales,string UnitLabel="");
public record ExpirySummary(int Expired, int Expiring);
public record StockValue(string Name, string Barcode, long Quantity, bool Weighted, long Cost, long Value,string UnitLabel="");
public record Overview(List<Summary> Days, List<Leader> Best, List<StockValue> Stock, List<ExpenseRow> Expenses, List<Shift> Shifts)
{
    public long Valuation => Stock.Sum(x => x.Value);
}
public record Reset(string Name, string Password, string Code);
public record Credentials(string Current, string Password);
public record StaffInput(string Name, string Password, bool Manager = false);
public record Count(long Amount);
public record CloseCount(string Id, long Amount);
public record Destination(string? Folder = null);
public record Rename(string Field, string Before, string After);
public record ReceiptSettings(string Title="",string Address="",string Phone="",string Footer="",byte[]? Logo=null);
public record BusinessSettings(string Name="",string Type="",bool ExpiryAlerts=true,bool Purchasing=true,
    bool Customers=true,bool Promotions=true,bool Stocktaking=true,byte[]? Logo=null,
    bool DefaultTrackStock=true,bool HeldSales=true,bool BarcodeLabels=true,bool ProductImages=true,bool SerialTracking=false,
    bool WarrantyTracking=false,bool ProductVariants=false,bool DebtReminders=true);
public record VariantInput(string Family,string Choice,string? Product=null,string? Barcode=null,string? Category=null,
    long Cost=0,long Price=0,int Stock=0);
public record WarrantyInput(string Product,int Months,string? Receipt=null);
public record WarrantyRow(string Receipt,long Number,string Day,string Name,string Barcode,string? Customer,
    string? Serial,int Quantity,bool Weighted,string Expires,string Status);
public record ReminderInput(string Receipt,string? Due);
public record DebtReminder(string Receipt,long Number,string Day,string Customer,string Name,string Phone,
    long Outstanding,string Due,string Status,string Source);
public record SerialChange(string Product,int Revision,string Action,string[] Codes);
public record SerialUnit(string Code,long? Sale);
public record Receiving(Dictionary<string,string[]>? Serials=null);
public record InvoiceRequest(string Receipt,string Buyer,string? Due=null,string? Note=null);
public record InvoiceHeader(long Number,string Receipt,long Sale,string Issued,string Seller,string Address,string Phone,
    string Buyer,string? Due,string Note,long Total);
public record Invoice(InvoiceHeader Header,Receipt Sale);
public record DashboardData(Summary Today,List<Summary> Week,long LowStock,long SoldOut,long Receivables,long Payables);
public record ReportRequest(string From,string To,string[] Columns);
public record ReportRow(string Day,long[] Values);
public record ReportTable(string[] Columns,List<ReportRow> Rows,long[] Totals);
public record ImportRequest(byte[] Workbook,bool UpdateExisting);
public record ImportRow(int Row,string Barcode,string Name,string Action,Product? Product=null,string? Error=null);
public record PriceBatch(string[] Products,string Method,decimal Amount);
public record StockCount(string Product,int Revision,int Quantity);
public record StocktakeSummary(string Id,string Employee,string Occurred,int Products);
public record StocktakeLine(string Barcode,string Name,int Previous,int Actual,bool Weighted,long Cost,long Value);
