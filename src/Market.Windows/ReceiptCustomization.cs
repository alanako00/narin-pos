using System.Windows.Media.Imaging;

namespace Market.Windows;

internal sealed partial class Register
{
    UIElement ReceiptCustomization()
    {
        session.RequireOwner();
        var settings=store.GetReceiptSettings(Id);
        byte[]? logo=settings.Logo;
        var title=Input(settings.Title);var address=Input(settings.Address);
        var phone=Input(settings.Phone);var footer=Input(settings.Footer);
        var image=new Image{Width=140,Height=140,Stretch=Stretch.Uniform};
        var preview=Text("",16,Ink,true);preview.TextAlignment=TextAlignment.Center;
        void Refresh()
        {
            image.Source=DecodePhoto(logo)??new BitmapImage(new Uri("pack://application:,,,/NarinPOS;component/narin.png"));
            preview.Text=string.Join("\n",new[]{string.IsNullOrWhiteSpace(title.Text)?storeName:title.Text,address.Text,phone.Text,footer.Text}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        }
        foreach(var field in new[]{title,address,phone,footer})field.TextChanged+=(_,_)=>Refresh();
        Refresh();
        var form=Stack(Field("Receipt title (optional)",title),Field("Address",address),Field("Phone",phone),Field("Receipt footer",footer),
            Row(Btn("Choose logo",()=>{var chosen=ChoosePhoto();if(chosen!=null){logo=chosen;Refresh();}}),
                Btn("Default logo",()=>{logo=null;Refresh();})),
            Btn("Save",()=>{store.SetReceiptSettings(Id,new(title.Text,address.Text,phone.Text,footer.Text,logo));Say(T("Saved"));},true));
        return Box(Split(form,Box(Stack(image,preview),Pale),1.3));
    }
}
