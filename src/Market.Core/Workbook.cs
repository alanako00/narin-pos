using System.IO.Compression;
using System.Xml.Linq;
using System.Globalization;

namespace Market.Core;

// Inline strings preserve leading zeros and never evaluate user-supplied formulas.
public static class Workbook
{
    static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    static readonly XNamespace Doc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace Content = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static byte[] Export(Overview data, string period) => Build(data,period,null);

    public static byte[] Export(ReportTable report) => Build(null,"",report);

    static byte[] Build(Overview? data,string period,ReportTable? report)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            void Save(string path, XElement xml)
            {
                using var stream = zip.CreateEntry(path).Open();
                xml.Save(stream, SaveOptions.DisableFormatting);
            }
            var types = new XElement(Content + "Types",
                new XElement(Content + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                Part("workbook", "sheet.main"));
            var sheets = new XElement(Sheet + "sheets");
            var links = new XElement(Rel + "Relationships");
            Save("_rels/.rels", new XElement(Rel + "Relationships", Link(1, "officeDocument", "xl/workbook.xml")));
            int id = 0;
            void Add(string title, object[] headers, IEnumerable<object[]> values)
            {
                id++;
                var part = $"worksheets/sheet{id}";
                sheets.Add(new XElement(Sheet + "sheet", new XAttribute("name", title), new XAttribute("sheetId", id), new XAttribute(Doc + "id", "rId" + id)));
                links.Add(Link(id, "worksheet", part + ".xml"));
                types.Add(Part(part, "worksheet"));
                Save("xl/" + part + ".xml", new XElement(Sheet + "worksheet",
                    new XElement(Sheet + "cols", new XElement(Sheet + "col", new XAttribute("min", 1), new XAttribute("max", headers.Length),
                        new XAttribute("width", 22), new XAttribute("customWidth", 1))),
                    new XElement(Sheet + "sheetData", values.Prepend(headers).Select(row => new XElement(Sheet + "row", row.Select(Cell))))));
            }
            if(report!=null)
            {
                Add("Daily IQD", ["Day",..report.Columns],
                    report.Rows.Select(row=>new object[]{row.Day}.Concat(row.Values.Cast<object>()).ToArray())
                        .Append(["Total",..report.Totals.Cast<object>()]));
            }
            else
            {
                var d = data!.Days;
                Add("Summary", ["Period", "Net sales", "Gross profit", "Expenses", "After expenses", "Current inventory IQD"],
                    [[period, d.Sum(x => x.Net), d.Sum(x => x.Profit), d.Sum(x => x.Expenses), d.Sum(x => x.AfterExpenses), data.Valuation]]);
                Add("Daily IQD", ["Day", "Sales", "Revenue", "Discounts", "Refunds", "Cash", "Card", "Credit sales", "Cash repayments", "Card repayments", "Net sales", "Cost", "Gross profit", "Expenses", "After expenses"],
                    d.Select(x => new object[] { x.Day, x.Sales, x.Revenue, x.Discounts, x.Refunds, x.Cash, x.Card,x.Credit,x.CashRepayments,x.CardRepayments, x.Net, x.Cost, x.Profit, x.Expenses, x.AfterExpenses }));
                Add("Best sellers", ["Product", "Barcode", "Units or kg", "Unit", "Net IQD"],
                    data.Best.Select(x => new object[] { x.Name, x.Barcode, x.Weighted ? x.Quantity / 1000m : x.Quantity, x.Weighted ? "kg" : string.IsNullOrWhiteSpace(x.UnitLabel)?"item":x.UnitLabel, x.Sales }));
                Add("Stock now", ["Product", "Barcode", "Units or kg", "Unit", "Unit cost", "Value IQD"],
                    data.Stock.Select(x => new object[] { x.Name, x.Barcode, x.Weighted ? x.Quantity / 1000m : x.Quantity, x.Weighted ? "kg" : string.IsNullOrWhiteSpace(x.UnitLabel)?"item":x.UnitLabel, x.Cost, x.Value }));
                Add("Expenses", ["Day", "Staff", "Description", "IQD", "From drawer"],
                    data.Expenses.Select(x => new object[] { x.Day, x.Employee, x.Reason, x.Amount, x.Drawer ? "Yes" : "No" }));
                Add("Shifts", ["Day", "Staff", "Opening", "Cash sales", "Cash refunds","Cash repayments","Card repayments", "Drawer expenses", "Card", "Expected", "Counted", "Difference"],
                    data.Shifts.Select(x => new object[] { x.Day, x.Name, x.Opening, x.Sales, x.Refunds,x.CashRepayments,x.CardRepayments, x.Expenses, x.Card, x.Expected, x.Counted ?? (object)"Open", x.Difference ?? (object)"" }));
            }
            Save("xl/workbook.xml", new XElement(Sheet + "workbook", new XAttribute(XNamespace.Xmlns + "r", Doc), sheets));
            Save("xl/_rels/workbook.xml.rels", links);
            Save("[Content_Types].xml", types);
        }
        return output.ToArray();
    }

    static XElement Part(string path, string type) => new(Content + "Override", new XAttribute("PartName", "/xl/" + path + ".xml"),
        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml." + type + "+xml"));
    static XElement Link(int id, string type, string target) => new(Rel + "Relationship", new XAttribute("Id", "rId" + id),
        new XAttribute("Type", Doc.NamespaceName + "/" + type), new XAttribute("Target", target));
    static XElement Cell(object value) => value is string text
        ? new(Sheet + "c", new XAttribute("t", "inlineStr"), new XElement(Sheet + "is", new XElement(Sheet + "t", text)))
        : new(Sheet + "c", new XElement(Sheet + "v", Convert.ToString(value, CultureInfo.InvariantCulture)));
}
