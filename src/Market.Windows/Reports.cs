using Microsoft.Win32;
using System.Windows.Media.Imaging;
using System.Text;

namespace Market.Windows;

internal sealed partial class Register
{
    sealed record Sheet(string Title,string[] Headers,List<Entry> Rows);
    List<Sheet> Sheets(Overview data)
    {
        var d=data.Days;
        return [
            new("Summary",["Metric","IQD"],[
                Line(data,T("Revenue"),d.Sum(x=>x.Revenue)),Line(data,T("Refunds"),d.Sum(x=>x.Refunds)),
                Line(data,T("Net sales"),d.Sum(x=>x.Net)),Line(data,T("Gross profit"),d.Sum(x=>x.Profit)),
                Line(data,T("Expenses"),d.Sum(x=>x.Expenses)),Line(data,T("After expenses"),d.Sum(x=>x.AfterExpenses)),
                Line(data,T("Card"),d.Sum(x=>x.Card)),Line(data,T("Inventory value"),data.Valuation)]),
            new("Daily",["Day","Sales","Net sales","Discounts","Cash","Card","Gross profit","Expenses","After expenses"],
                d.Select(x=>Line(x,x.Day,x.Sales,x.Net,x.Discounts,x.Cash,x.Card,x.Profit,x.Expenses,x.AfterExpenses)).ToList()),
            new("Best sellers",["Product","Barcode","Quantity","Net sales"],
                data.Best.Select(x=>Line(x,x.Name,x.Barcode,Qty(x.Quantity,x.Weighted),x.Sales)).ToList()),
            new("Inventory value",["Product","Barcode","Quantity","Unit cost","Value"],
                data.Stock.Select(x=>Line(x,x.Name,x.Barcode,Qty(x.Quantity,x.Weighted),x.Cost,x.Value)).ToList()),
            new("Expenses",["Day","Employee","Reason","Amount","From drawer"],
                data.Expenses.Select(x=>Line(x,x.Day,x.Employee,x.Reason,x.Amount,T(x.Drawer?"Yes":"No"))).ToList()),
            new("Shifts",["Day","Employee","Opening","Cash sales","Cash refunds","Expenses","Card","Expected","Counted","Difference"],
                data.Shifts.Select(x=>Line(x,x.Day,x.Name,x.Opening,x.Sales,x.Refunds,x.Expenses,x.Card,x.Expected,x.Counted,x.Difference)).ToList())];
    }

    string period=Today[..7];
    UIElement Reports()
    {
        var snapshot=store.Overview(Id,period);
        var sheets=Sheets(snapshot);
        var tabs=new TabControl{Margin=new Thickness(4)};
        foreach(var sheet in sheets)
        {
            var table=Table(sheet.Headers);
            table.ItemsSource=sheet.Rows;
            tabs.Items.Add(new TabItem{Header=T(sheet.Title),Content=table});
        }
        var value=Input(period,132);
        var range=Choice(new[]{"Daily","Monthly","Yearly"}.Select(T),period.Length==10?0:period.Length==7?1:2,123);
        range.SelectionChanged+=(_,_)=>value.Text=Today[..(range.SelectedIndex==0?10:range.SelectedIndex==1?7:4)];
        void Load()
        {
            var chosen=value.Text.Trim();
            if(chosen.Length!=(range.SelectedIndex==0?10:range.SelectedIndex==1?7:4))throw new StoreError("Choose a day, month or year.");
            store.Report(Id,chosen);
            period=chosen;
            Navigate(page);
        }
        void ExpenseForm()
        {
            var reason=Input();var amount=Input();var drawer=Tick("From drawer");
            var key=Guid.NewGuid();
            if(Form("Add expense",Stack(Field("Reason",reason),Field("Amount",amount),drawer),
                ()=>store.Spend(Id,new Expense(key,reason.Text,Money(amount),drawer.IsChecked==true)),focus:reason))
                {period=Today;Navigate(page);}
        }
        void Export(string ext)
        {
            if(!User.Manager)throw new UnauthorizedAccessException();
            var dialog=new SaveFileDialog{FileName="Narin-"+period+"."+ext,Filter=$"{ext.ToUpperInvariant()}|*.{ext}",
                DefaultExt="."+ext,AddExtension=true,OverwritePrompt=true};
            if(dialog.ShowDialog(this)!=true)return;
            var path=dialog.FileName;
            if(!string.Equals(Path.GetExtension(path),"."+ext,StringComparison.OrdinalIgnoreCase))throw new StoreError("Invalid file extension.");
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                if(ext=="pdf")WritePdf(temp,sheets);
                else File.WriteAllBytes(temp,Workbook.Export(snapshot,period));
                File.Move(temp,path,true);
            }
            finally{File.Delete(temp);}
        }
        return Box(Area(tabs,Stack(Row(range,value,Btn("Find",Load,true),Btn("Excel",()=>Export("xlsx")),
            Btn("PDF",()=>Export("pdf")),Btn("Add expense",ExpenseForm)),
            Text(period+"    ·    "+T("Net sales")+"   "+Cash(snapshot.Days.Sum(x=>x.Net))+"    ·    "+
                T("Gross profit")+"   "+Cash(snapshot.Days.Sum(x=>x.Profit)),17,Green,true))));
    }

    FormattedText FormatLine(string line,double size,Brush color)=>new(line,Inv,FlowDirection,
        new Typeface("Segoe UI"),size,color,1.0);
    static RenderTargetBitmap Pixels(DrawingVisual source,int width,int height)
    {
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(source);
        return bitmap;
    }

    void PrintReceipt(string[] lines)
    {
        _=User;
        if(printer<2)
        {
            var dialog=new PrintDialog();
            if(printer==0&&dialog.ShowDialog()!=true)return;
            var doc=new System.Windows.Documents.FlowDocument{
                PageWidth=dialog.PrintableAreaWidth,PageHeight=dialog.PrintableAreaHeight,
                ColumnWidth=dialog.PrintableAreaWidth,PagePadding=new Thickness(6),FontFamily=FontFamily,
                FlowDirection=FlowDirection,FontSize=12};
            doc.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(string.Join("\n",lines))));
            dialog.PrintDocument(((System.Windows.Documents.IDocumentPaginatorSource)doc).DocumentPaginator,"Narin POS");
            return;
        }
        int width=printer==2?384:576;
        using var stream=new MemoryStream();
        foreach(var line in lines)
        {
            var visual=new DrawingVisual();
            var text=FormatLine(line,width==384?22:28,Brushes.Black);
            text.MaxTextWidth=width-18;
            int height=(int)Math.Ceiling(text.Height)+6;
            if(stream.Length+height*width/8>24000*width/8)throw new StoreError("Use the print dialog for this receipt.");
            using(var draw=visual.RenderOpen())
            {
                draw.DrawRectangle(Brushes.White,null,new Rect(0,0,width,height));
                draw.DrawText(text,new Point(9,2));
            }
            var pixels=new byte[width*height*4];
            Pixels(visual,width,height).CopyPixels(pixels,width*4,0);
            for(int i=0;i<pixels.Length;i+=32)
            {
                byte value=0;
                for(int k=0;k<8;k++)if(pixels[i+4*k]<160)value|=(byte)(128>>k);
                stream.WriteByte(value);
            }
        }
        Thermal.Print(width,stream.ToArray());
    }

    // Render the translated report on Windows so Arabic and Kurdish use the
    // system text shaper. Write each JPEG page before starting the next one.
    void WritePdf(string path,List<Sheet> sheets)
    {
        using var file=File.Create(path);
        var offsets=new List<long>{0,0,0};
        var pages=new List<string>();
        void Write(string s)=>file.Write(Encoding.ASCII.GetBytes(s));
        void Begin(int id)
        {
            if(id==offsets.Count)offsets.Add(file.Position);else offsets[id]=file.Position;
            Write($"{id} 0 obj\n");
        }
        void Object(int id,string text){Begin(id);Write(text+"\nendobj\n");}
        Write("%PDF-1.4\n");
        Object(1,"<< /Type /Catalog /Pages 2 0 R >>");
        foreach(var sheet in sheets)
        for(int at=0;at<Math.Max(1,sheet.Rows.Count);at+=19)
        {
            var visual=new DrawingVisual();
            using(var draw=visual.RenderOpen())
            {
                draw.DrawRectangle(Brushes.White,null,new Rect(0,0,1684,1190));
                void Cell(string s,double x,int y,double width,int size,Brush color)
                {
                    var text=FormatLine(s,size,color);
                    text.MaxTextWidth=width;
                    text.MaxLineCount=1;
                    text.Trimming=TextTrimming.CharacterEllipsis;
                    draw.DrawText(text,new Point(x,y));
                }
                Cell(storeName+"    /    "+period,60,40,1500,32,Green);
                Cell(T(sheet.Title)+"    ·    "+T("IQD"),60,100,1500,36,Ink);
                double w=1564.0/sheet.Headers.Length;
                for(int j=-1;j<Math.Min(19,sheet.Rows.Count-at);j++)
                {
                    int y=220+46*j;
                    if(j<0||j%2==0)draw.DrawRectangle(j<0?Green:Surface,null,new Rect(60,y,1564,46));
                    for(int i=0;i<sheet.Headers.Length;i++)
                        Cell(j<0?T(sheet.Headers[i]):sheet.Rows[at+j].Cells[i],68+i*w,y+9,w-16,20,j<0?Brushes.White:Ink);
                }
                Cell("Narin POS    /    "+(pages.Count+1),60,1130,1400,20,Muted);
            }
            using var image=new MemoryStream();
            var encoder=new JpegBitmapEncoder{QualityLevel=93};
            encoder.Frames.Add(BitmapFrame.Create(Pixels(visual,1684,1190)));
            encoder.Save(image);
            int n=offsets.Count;
            pages.Add($"{n} 0 R");
            Object(n,$"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /XObject << /P {n+1} 0 R >> >> /Contents {n+2} 0 R >>");
            Begin(n+1);
            Write($"<< /Type /XObject /Subtype /Image /Width 1684 /Height 1190 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {image.Length} >>\nstream\n");
            image.WriteTo(file);Write("\nendstream\nendobj\n");
            const string paint="q 842 0 0 595 0 0 cm /P Do Q";
            Object(n+2,$"<< /Length {paint.Length} >>\nstream\n{paint}\nendstream");
        }
        Object(2,$"<< /Type /Pages /Kids [{string.Join(' ',pages)}] /Count {pages.Count} >>");
        var start=file.Position;
        Write($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        foreach(var offset in offsets.Skip(1))Write(offset.ToString("D10",Inv)+" 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
    }
}
