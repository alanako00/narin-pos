using System.Windows.Documents;
using System.Windows.Media.Imaging;

namespace Market.Windows;

internal sealed partial class Register
{
    IEnumerable<FrameworkElement> ReceiptSections(Receipt receipt,double width)
    {
        var settings=store.GetReceiptSettings(Id);
        double font=width<205?10:12;
        TextBlock Label(string value,bool bold=false)=>new()
        {
            Text=value,FontFamily=FontFamily,FontSize=font,Foreground=Brushes.Black,
            FontWeight=bold?FontWeights.Bold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,
            TextAlignment=TextAlignment.Center,Margin=new Thickness(2,3,2,3)
        };
        Grid TableRow(string[] values,bool header=false)
        {
            var grid=new Grid{Width=width,FlowDirection=FlowDirection,Background=Brushes.White};
            double[] fractions=[42,17,20,21];
            for(int i=0;i<values.Length;i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(fractions[i],GridUnitType.Star)});
                var text=Label(values[i],header);
                text.TextAlignment=i==0?TextAlignment.Left:TextAlignment.Right;
                if(i>0)text.FlowDirection=FlowDirection.LeftToRight;
                var cell=new Border{BorderBrush=Brushes.Black,
                    BorderThickness=new Thickness(i==0?1:0,header?1:0,1,1),Padding=new Thickness(2),Child=text};
                Grid.SetColumn(cell,i);
                grid.Children.Add(cell);
            }
            return grid;
        }
        Grid TotalRow(string name,long amount,bool bold=false)
        {
            var grid=new Grid{Width=width,FlowDirection=FlowDirection};
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var label=Label(name,bold);
            label.TextAlignment=TextAlignment.Left;
            var value=Label(Cash(amount),bold);
            value.TextAlignment=TextAlignment.Right;
            value.FlowDirection=FlowDirection.LeftToRight;
            Grid.SetColumn(value,1);
            grid.Children.Add(label);
            grid.Children.Add(value);
            return grid;
        }
        var logo=new Image
        {
            Source=DecodePhoto(settings.Logo)??new BitmapImage(new Uri("pack://application:,,,/NarinPOS;component/narin.png")),
            Width=Math.Min(70,width/3),Height=Math.Min(70,width/3),
            Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,
            Margin=new Thickness(0,4,0,4)
        };
        var storeLabel=Label(string.IsNullOrWhiteSpace(settings.Title)?storeName:settings.Title,true);
        storeLabel.FontSize=font+4;
        var heading=Stack(logo,storeLabel);
        if(settings.Address.Length>0)heading.Children.Add(Label(settings.Address));
        if(settings.Phone.Length>0)heading.Children.Add(Label(settings.Phone));
        Add(heading,Label(T(receipt.Original==null?"Sale":"Refund")+" #"+receipt.Number.ToString("D5")+
                (receipt.Original==null?"":" "+T("for")+" #"+receipt.Original),true),
            Label(Stamp(receipt.Occurred)+"  "+receipt.Employee));
        heading.Width=width;
        heading.FlowDirection=FlowDirection;
        yield return heading;
        if(receipt.CustomerName!=null)yield return Label(T("Customer")+" · "+receipt.CustomerName);

        yield return TableRow([T("Product"),T("Qty"),T("Price (IQD)"),T("Total")+" ("+T("IQD")+")"],true);
        foreach(var item in receipt.Items!)
        {
            yield return TableRow([item.Name,Qty(item.Quantity,item.Weighted)+(item.UnitLabel.Length>0?" "+item.UnitLabel:""),item.Price.ToString("N0",Inv),
                item.Net.ToString("N0",Inv)]);
            if(item.WarrantyUntil!=null)yield return Label(T("Warranty until")+"  "+item.WarrantyUntil);
            foreach(var code in item.Serials??[])yield return Label("S/N  "+code);
        }

        if(receipt.Discount>0)yield return TotalRow(T("Discount included"),receipt.Discount);
        yield return TotalRow(T("Total"),receipt.Total,true);
        yield return TotalRow(T(receipt.Original==null?"Cash received":"Cash refunded"),receipt.Cash);
        if(receipt.Card>0)yield return TotalRow(T("Card"),receipt.Card);
        if(receipt.Credit>0)yield return TotalRow(T(receipt.Original==null?"Credit sale (IQD)":"Credit reduction"),receipt.Credit);
        if(receipt.Original==null)yield return TotalRow(T("Change"),receipt.Change,true);
        if(settings.Footer.Length>0)yield return Label(settings.Footer);
    }

    void PrintReceipt(Receipt receipt)
    {
        _=User;
        if(printer<2)
        {
            var dialog=new PrintDialog();
            if(printer==0&&dialog.ShowDialog()!=true)return;

            // Account for the printer's hardware margins on the physical page.
            var ticket=dialog.PrintTicket;
            var area=dialog.PrintQueue.GetPrintCapabilities(ticket).PageImageableArea;
            double pageWidth=ticket.PageMediaSize?.Width??dialog.PrintableAreaWidth;
            double pageHeight=ticket.PageMediaSize?.Height??dialog.PrintableAreaHeight;
            double left=(area?.OriginWidth??0)+8;
            double top=(area?.OriginHeight??0)+8;
            double available=Math.Min(pageWidth-left-8,
                Math.Min(dialog.PrintableAreaWidth,area?.ExtentWidth??pageWidth)-16);
            if(available<110)throw new StoreError("Choose a wider receipt paper size.");
            double width=Math.Min(300,available);
            double right=Math.Max(8,pageWidth-left-width);
            double bottom=Math.Max(8,pageHeight-top-(area?.ExtentHeight??dialog.PrintableAreaHeight)+8);
            var doc=new FlowDocument
            {
                PageWidth=pageWidth,PageHeight=pageHeight,ColumnWidth=width,
                PagePadding=new Thickness(left,top,right,bottom),FontFamily=FontFamily,
                FlowDirection=FlowDirection,FontSize=12
            };
            foreach(var section in ReceiptSections(receipt,width))
                doc.Blocks.Add(new BlockUIContainer(section){Margin=new Thickness(0)});
            dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,"Narin POS receipt");
            return;
        }

        int dots=printer==2?384:576;
        double layoutWidth=printer==2?224:300;
        double scale=(dots-16)/layoutWidth;
        using var stream=new MemoryStream();
        foreach(var section in ReceiptSections(receipt,layoutWidth))
        {
            section.Measure(new Size(layoutWidth,double.PositiveInfinity));
            var size=section.DesiredSize;
            section.Arrange(new Rect(0,0,layoutWidth,size.Height));
            section.UpdateLayout();
            int height=(int)Math.Ceiling(size.Height*scale);
            if(stream.Length+(long)height*dots/8>24000L*dots/8)
                throw new StoreError("Use the print dialog for this receipt.");
            var visual=new DrawingVisual();
            using(var draw=visual.RenderOpen())
            {
                draw.DrawRectangle(Brushes.White,null,new Rect(0,0,dots,height));
                draw.DrawRectangle(new VisualBrush(section){Stretch=Stretch.Fill},null,
                    new Rect(8,0,dots-16,size.Height*scale));
            }
            var pixels=new byte[dots*height*4];
            Pixels(visual,dots,height).CopyPixels(pixels,dots*4,0);
            for(int i=0;i<pixels.Length;i+=32)
            {
                byte value=0;
                for(int k=0;k<8;k++)
                {
                    int pixel=i+4*k;
                    int brightness=(pixels[pixel]*11+pixels[pixel+1]*59+pixels[pixel+2]*30)/100;
                    if(brightness<160)value|=(byte)(128>>k);
                }
                stream.WriteByte(value);
            }
        }
        Thermal.Print(dots,stream.ToArray());
    }
}
