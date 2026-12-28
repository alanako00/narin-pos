using System.Windows.Media.Imaging;

namespace Market.Windows;

internal sealed partial class Register
{
    UIElement BusinessSettingsPage()
    {
        session.RequireOwner();
        var current=store.GetBusinessSettings();
        var name=Input(current.Name);
        var description=Input(current.Type);
        var expiry=Tick("Expiry alerts",current.ExpiryAlerts);var purchases=Tick("Purchasing",current.Purchasing);
        var customers=Tick("Customer accounts and credit",current.Customers);
        var promotions=Tick("Promotions",current.Promotions);var stocktake=Tick("Stocktaking",current.Stocktaking);
        var defaultTrackStock=Tick("Track inventory by default for new products",current.DefaultTrackStock);
        var heldSales=Tick("Hold and resume sales",current.HeldSales);
        var barcodeLabels=Tick("Barcode label printing",current.BarcodeLabels);
        var serialTracking=Tick("Serial number tracking",current.SerialTracking);
        var warranty=Tick("Warranty tracking",current.WarrantyTracking);
        var variants=Tick("Product variants",current.ProductVariants);
        var reminders=Tick("Debt reminders",current.DebtReminders);
        var authorized = store.Configuration(Id).Authorized;
        reminders.IsEnabled=current.Customers;
        customers.Checked+=(_,_)=>reminders.IsEnabled=true;
        customers.Unchecked+=(_,_)=>reminders.IsEnabled=false;
        var productImages=Tick("Product images",current.ProductImages);
        foreach (var (key, control) in new (string,CheckBox)[] {
            ("expiryAlerts",expiry),("purchasing",purchases),("customers",customers),("debtReminders",reminders),
            ("promotions",promotions),("stocktaking",stocktake),("heldSales",heldSales),("barcodeLabels",barcodeLabels),
            ("serialTracking",serialTracking),("warrantyTracking",warranty),("productVariants",variants),("productImages",productImages)
        })
            if(!authorized.Contains(key)) control.Visibility=Visibility.Collapsed;
        byte[]? logo=current.Logo;
        var image=new Image{Width=150,Height=150,Stretch=Stretch.Uniform};
        var preview=Text(current.Name,22,Green,true);
        void Refresh(){image.Source=DecodePhoto(logo)??new BitmapImage(new Uri("pack://application:,,,/NarinPOS;component/narin.png"));preview.Text=name.Text;}
        name.TextChanged+=(_,_)=>Refresh();Refresh();
        var form=Stack(Field("Business name",name),Field("Business description (optional)",description),
            Row(Btn("Choose logo",()=>{var chosen=ChoosePhoto();if(chosen!=null){logo=chosen;Refresh();}}),
                Btn("Default logo",()=>{logo=null;Refresh();})),
            Text(T("Enabled features"),18,Ink,true),expiry,purchases,customers,reminders,promotions,stocktake,heldSales,barcodeLabels,productImages,serialTracking,warranty,variants,
            Text(T("Product defaults"),18,Ink,true),defaultTrackStock,
            Btn("Save",()=>{
                store.SetBusinessSettings(Id,new(name.Text,description.Text,expiry.IsChecked==true,
                    purchases.IsChecked==true,customers.IsChecked==true,promotions.IsChecked==true,stocktake.IsChecked==true,logo,
                    defaultTrackStock.IsChecked==true,heldSales.IsChecked==true,barcodeLabels.IsChecked==true,productImages.IsChecked==true,serialTracking.IsChecked==true,
                    warranty.IsChecked==true,variants.IsChecked==true,reminders.IsChecked==true));
                Navigate("Business settings");
            },true));
        return Box(Split(Scroll(form),Box(Stack(image,preview),Pale),1.3));
    }
}
