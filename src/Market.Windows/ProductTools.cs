using Microsoft.Win32;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using ZXing;

namespace Market.Windows;

internal sealed partial class Register
{
    static BitmapSource? DecodePhoto(byte[]? bytes)
    {
        if(bytes==null)return null;
        try
        {
            using var input=new MemoryStream(bytes);
            var image=new BitmapImage();
            image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=input;image.DecodePixelWidth=320;image.EndInit();
            image.Freeze();return image;
        }
        catch(Exception error) when(error is IOException or NotSupportedException or ArgumentException or System.FormatException or System.Runtime.InteropServices.COMException)
        {
            // A damaged optional image must not prevent sign-in or receipt printing.
            return null;
        }
    }
    byte[]? ChoosePhoto()
    {
        var dialog=new OpenFileDialog{Filter="Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif",CheckFileExists=true};
        if(dialog.ShowDialog(Front)!=true)return null;
        if(new FileInfo(dialog.FileName).Length>20*1024*1024)throw new StoreError("Image file is too large.");
        var bitmap=new BitmapImage();
        bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(dialog.FileName);bitmap.DecodePixelWidth=512;bitmap.EndInit();
        var scale=Math.Min(1,512.0/Math.Max(bitmap.PixelWidth,bitmap.PixelHeight));
        BitmapSource resized=scale<1?new TransformedBitmap(bitmap,new ScaleTransform(scale,scale)):bitmap;
        var encoder=new JpegBitmapEncoder{QualityLevel=85};encoder.Frames.Add(BitmapFrame.Create(resized));
        using var output=new MemoryStream();encoder.Save(output);return output.ToArray();
    }
    UIElement ProductPreview(DataGrid grid)
    {
        var image=new Image{Width=76,Height=76,Stretch=Stretch.Uniform,Margin=new Thickness(4)};
        var label=Text("",13,Muted);
        var row=Row(image,label);row.Visibility=Visibility.Collapsed;
        if(!business.ProductImages)return row;
        grid.SelectionChanged+=(_,_)=>{
            row.Visibility=Visibility.Collapsed;
            if(grid.SelectedItem is not Entry {Model:Product p})return;
            try
            {
                image.Source=DecodePhoto(store.ProductImage(Id,p.Id!));
                if(image.Source!=null){label.Text=p.Name;row.Visibility=Visibility.Visible;}
            }
            catch(Exception){image.Source=null;}
        };
        return row;
    }
    void EditProductImage(Product product)
    {
        var bytes=store.ProductImage(Id,product.Id!);
        var image=new Image{Source=DecodePhoto(bytes),Width=220,Height=190,Stretch=Stretch.Uniform};
        void ChooseImage()
        {
            var chosen=ChoosePhoto();
            if(chosen!=null){bytes=chosen;image.Source=DecodePhoto(bytes);}
        }
        if(Form("Product image",Stack(Text(product.Name,18,Ink,true),image,
            Row(Btn("Choose image",ChooseImage),Btn("Remove image",()=>{bytes=null;image.Source=null;}))),
            ()=>store.SaveProductImage(Id,product.Id!,bytes),"Save"))Navigate("Inventory");
    }
    void PrintLabels(Product product)
    {
        var copies=Input("1");var width=Input("50");var height=Input("30");
        Form("Print barcode labels",Stack(Text(product.Name,18,Ink,true),Text(product.Barcode),
            Field("Copies",copies),Split(Field("Label width (mm)",width),Field("Label height (mm)",height))),
            ()=>{
                int count=Quantity(copies,false),w=Quantity(width,false),h=Quantity(height,false);
                if(count is <1 or >500||w is <30 or >200||h is <20 or >150)throw new StoreError("Check label size and copies.");
                var matrix=new MultiFormatWriter().encode(product.Barcode,BarcodeFormat.CODE_128,1,1);
                var dialog=new PrintDialog();
                if(dialog.ShowDialog()!=true)return;
                double labelWidth=w*96.0/25.4,labelHeight=h*96.0/25.4;
                if(dialog.PrintableAreaWidth<labelWidth-4||dialog.PrintableAreaHeight<labelHeight-4)
                    throw new StoreError("Choose a matching label paper size.");
                var document=new FixedDocument();
                document.DocumentPaginator.PageSize=new Size(labelWidth,labelHeight);
                for(int i=0;i<count;i++)
                {
                    var page=new FixedPage{Width=labelWidth,Height=labelHeight,Background=Brushes.White};
                    var panel=new StackPanel{Width=labelWidth-12};
                    var name=Text(product.Name,10,Brushes.Black,true);name.TextAlignment=TextAlignment.Center;name.MaxHeight=26;
                    var drawing=new DrawingGroup();
                    using(var context=drawing.Open())
                    {
                        context.DrawRectangle(Brushes.White,null,new Rect(0,0,matrix.Width,1));
                        for(int x=0;x<matrix.Width;x++)if(matrix[x,0])context.DrawRectangle(Brushes.Black,null,new Rect(x,0,1,1));
                    }
                    var bars=new Image{Source=new DrawingImage(drawing),Width=labelWidth-12,Height=Math.Max(20,labelHeight-66),Stretch=Stretch.Fill};
                    var code=Text(product.Barcode,9,Brushes.Black);code.TextAlignment=TextAlignment.Center;code.Margin=new Thickness(0);
                    var price=Text(Cash(product.Price),10,Brushes.Black,true);price.TextAlignment=TextAlignment.Center;price.Margin=new Thickness(0);
                    Add(panel,name,bars,code,price);FixedPage.SetLeft(panel,6);FixedPage.SetTop(panel,3);page.Children.Add(panel);
                    var content=new PageContent();((System.Windows.Markup.IAddChild)content).AddChild(page);document.Pages.Add(content);
                }
                dialog.PrintDocument(document.DocumentPaginator,"Narin barcode labels");
            },"Print barcode labels");
    }
    UIElement ExpiryAlerts()
    {
        var grid=Table("Product","Barcode","In stock","Expiry","Status");
        var soon=DateTime.Today.AddDays(rights.Rules.ExpiryWarningDays).ToString("yyyy-MM-dd",Inv);
        var items=store.Catalog(Id).Where(p=>p.Stock>0&&p.Expiry!=null&&string.CompareOrdinal(p.Expiry,soon)<=0).OrderBy(p=>p.Expiry).ToList();
        grid.ItemsSource=items.Select(p=>Line(p,p.Name,p.Barcode,Qty(p.Stock,p.Weighted),p.Expiry,StockTag(p))).ToList();
        return Box(Area(grid,Text(T("Expiry alerts")+" · "+items.Count,20,Green,true),
            Row(Btn("Edit product",()=>ProductForm(Selected<Product>(grid))))));
    }
}
