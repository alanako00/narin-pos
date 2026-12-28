using System.Windows.Documents;

namespace Market.Windows;

internal sealed partial class Register
{
    UIElement InvoicePage()
    {
        var number=Input("",130);
        var grid=Table("Invoice","Date and time","Receipt","Customer","Due date","Total");
        void Search()
        {
            grid.ItemsSource=store.Invoices(Id,string.IsNullOrWhiteSpace(number.Text)?null:Money(number))
                .Select(x=>Line(x,"INV-"+x.Number.ToString("D5"),Stamp(x.Issued),"#"+x.Sale,x.Buyer,x.Due,Cash(x.Total))).ToList();
        }
        void View()=>InvoicePreview(store.GetInvoice(Id,Selected<InvoiceHeader>(grid).Receipt)!);
        OnOpen(grid,View);
        number.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)Guard(Search);};
        Search();
        return Box(Area(grid,Stack(Row(Text(T("Invoice number")),number,Btn("Find",Search),Btn("View",View),
            Btn("Create from receipt",()=>Navigate("Receipts"),true)),
            Text(T("Open a sale in Receipts and choose Invoice."),13,Muted))));
    }

    void OpenInvoice(Receipt sale)
    {
        var existing=store.GetInvoice(Id,sale.Id);
        if(existing!=null){InvoicePreview(existing);return;}
        if(sale.Refunded!=0)throw new StoreError("Choose a sale without refunds.");
        var buyer=Input(sale.CustomerName??"");
        buyer.IsReadOnly=sale.CustomerName!=null;
        var due=new DatePicker{DisplayDateStart=DateTime.Today,Margin=new Thickness(4)};
        var note=Input();note.MaxLength=240;
        Invoice? invoice=null;
        if(Form("Invoice",Stack(Text(T("Receipt")+" #"+sale.Number+" · "+Cash(sale.Total),18,Green,true),
            Field("Bill to",buyer),Field("Due date",due),Field("Note",note)),
            ()=>invoice=store.IssueInvoice(Id,new(sale.Id,buyer.Text,due.SelectedDate?.ToString("yyyy-MM-dd",Inv),note.Text)),
            "Issue invoice"))InvoicePreview(invoice!);
    }

    void InvoicePreview(Invoice invoice)
    {
        var h=invoice.Header;
        var sale=invoice.Sale;
        var number="INV-"+h.Number.ToString("D5");
        FlowDocument Document()
        {
            var doc=new FlowDocument{FontFamily=FontFamily,FontSize=14,PagePadding=new Thickness(36),
                ColumnWidth=10000,FlowDirection=FlowDirection,Background=Brushes.White,Foreground=Ink};
            void ParagraphText(string value,double size=14,bool strong=false)
            {
                if(value.Length>0)doc.Blocks.Add(new Paragraph(new Run(value)){FontSize=size,
                    FontWeight=strong?FontWeights.Bold:FontWeights.Normal,Margin=new Thickness(0,3,0,4)});
            }
            if(DecodePhoto(business.Logo) is { } logo)
                doc.Blocks.Add(new BlockUIContainer(new Image{Source=logo,Height=64,MaxWidth=150,HorizontalAlignment=HorizontalAlignment.Left}));
            ParagraphText(h.Seller,22,true);
            ParagraphText(h.Address);
            ParagraphText(h.Phone);
            ParagraphText(T("Invoice")+"  "+number,24,true);
            ParagraphText(Stamp(h.Issued)+"   ·   "+T("Receipt")+" #"+h.Sale+"   ·   "+Stamp(sale.Occurred));
            ParagraphText(T("Bill to")+"   "+h.Buyer,16,true);
            if(h.Due!=null)ParagraphText(T("Due date")+"   "+h.Due);
            var table=new System.Windows.Documents.Table{CellSpacing=0,Margin=new Thickness(0,14,0,14)};
            foreach(int width in new[]{42,16,21,21})table.Columns.Add(new TableColumn{Width=new GridLength(width,GridUnitType.Star)});
            var rows=new TableRowGroup();table.RowGroups.Add(rows);
            void RowOf(bool heading,params string[] values)
            {
                var row=new TableRow{Background=heading?Pale:Brushes.White};
                foreach(var value in values)row.Cells.Add(new TableCell(new Paragraph(new Run(value))){
                    Padding=new Thickness(5),BorderThickness=new Thickness(0,0,0,1),BorderBrush=Surface});
                rows.Rows.Add(row);
            }
            RowOf(true,T("Product"),T("Qty"),T("Price (IQD)"),T("Total")+" "+T("IQD"));
            foreach(var item in sale.Items!)
            {
                RowOf(false,item.Name+(item.WarrantyUntil==null?"":"\n"+T("Warranty until")+" "+item.WarrantyUntil),Qty(item.Quantity,item.Weighted,item.UnitLabel),item.Price.ToString("N0",Inv),item.Net.ToString("N0",Inv));
                foreach(var code in item.Serials??[])
                {
                    var row=new TableRow();
                    row.Cells.Add(new TableCell(new Paragraph(new Run("S/N   "+code))){ColumnSpan=4,FontSize=12});
                    rows.Rows.Add(row);
                }
            }
            doc.Blocks.Add(table);
            if(sale.Discount>0)ParagraphText(T("Discount included")+"   "+Cash(sale.Discount));
            ParagraphText(T("Total")+"   "+Cash(sale.Total),18,true);
            ParagraphText(T("Paid at sale")+"   "+Cash(sale.Total-sale.Credit));
            ParagraphText(T("Credit at sale")+"   "+Cash(sale.Credit));
            ParagraphText(h.Note);
            return doc;
        }
        void Print()
        {
            if(!Can("invoices"))throw new UnauthorizedAccessException();
            var print=new PrintDialog();
            if(print.ShowDialog()!=true)return;
            var doc=Document();
            doc.PageWidth=print.PrintableAreaWidth;
            doc.PageHeight=print.PrintableAreaHeight;
            print.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,number);
        }
        var preview=new FlowDocumentScrollViewer{Document=Document(),Height=Math.Min(540,SystemParameters.WorkArea.Height*0.57),IsToolBarVisible=false};
        Form("Invoice",Stack(preview,Btn("Print invoice",Print,true)),width:790);
    }
}
