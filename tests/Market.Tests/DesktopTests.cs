using Market.Windows;
using System.Text.Json;
using Market.Core;
using Market.Desktop;
using Xunit;

namespace Market.Tests;

public sealed class DesktopTests : IDisposable
{
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now=new(2026,12,8,10,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    readonly Clock clock=new();
    readonly string dir=Directory.CreateTempSubdirectory("narin-window").FullName;
    readonly DesktopSession app;
    static JsonElement Data(object value)=>JsonSerializer.SerializeToElement(value,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    public DesktopTests()
    {
        app=new(new Shop(dir,clock),clock);
        app.Handle("setup",Data(new Setup("نارین","Owner","testonlypassword",true)));
    }

    public void Dispose()=>Directory.Delete(dir,true);

    [Fact]
    public void DesktopPaymentRetriesAndRestart()
    {
        var p=Assert.IsType<List<Product>>(app.Handle("products")).First();
        var sale=Data(new Payment(Guid.NewGuid(),[new(p.Id!,1,p.Price)],p.Price-300,null,100,200));
        var r=Assert.IsType<Receipt>(app.Handle("pay",sale));
        Assert.Equal(r.Id,Assert.IsType<Receipt>(app.Handle("pay",sale)).Id);
        var other=new DesktopSession(new Shop(dir,clock),clock);
        Assert.Throws<SessionExpiredException>(()=>other.Handle("products"));
        other.Handle("login",Data(new Login("Owner","testonlypassword")));
        Assert.Single(Assert.IsType<List<Receipt>>(other.Handle("receipts?number="+r.Number)));
        Assert.Equal(p.Stock-1,Assert.IsType<List<Product>>(other.Handle("products")).First().Stock);
        Assert.Equal("نارین",Data(other.Handle("state")).GetProperty("store").GetString());
        Assert.True(other.Excel("2026-12").AsSpan().StartsWith("PK"u8));
    }

    [Fact]
    public void NoPrivilegedOperationsAfterLogoutOrRoleChange()
    {
        var member=Assert.IsType<Staff>(app.Handle("team",Data(new StaffInput("Till","testonlypassword"))));
        app.Handle("logout");
        Assert.Throws<SessionExpiredException>(()=>app.Handle("audit"));
        app.Handle("login",Data(new Login("Till","testonlypassword")));
        Assert.Throws<UnauthorizedAccessException>(()=>app.Handle("team"));
        Assert.Throws<UnauthorizedAccessException>(()=>app.Excel("2026"));
        Assert.Throws<UnauthorizedAccessException>(()=>app.RequireOwner());
        var shop=new Shop(dir,clock);
        shop.SetActive(shop.SignIn(new("Owner","testonlypassword")).Id,member.Id,false);
        Assert.Throws<SessionExpiredException>(()=>app.RequireUser());
    }

    [Fact]
    public void PasswordRotationAndTimeLimitRevokeAccess()
    {
        app.Handle("password/"+app.RequireOwner().Id,Data(new Credentials("testonlypassword","updatedpassword")));
        Assert.Throws<SessionExpiredException>(()=>app.RequireUser());
        app.Handle("login",Data(new Login("Owner","updatedpassword")));
        clock.Now=clock.Now.AddHours(8);
        Assert.Throws<SessionExpiredException>(()=>app.Handle("receipts"));
    }

    [Fact]
    public void RepeatedFailuresAreThrottled()
    {
        app.Handle("logout");
        var bad=Data(new Login("Till","invalidpassword"));
        for(int i=0;i<11;i++) Assert.Throws<StoreError>(()=>app.Handle("login",bad));
        Assert.Contains("Too many",Assert.Throws<StoreError>(()=>app.Handle("login",bad)).Message);
        clock.Now=clock.Now.AddMinutes(1);
        app.Handle("login",Data(new Login("Owner","testonlypassword")));
        Assert.True(app.RequireOwner().Owner);
    }

    [Theory]
    [InlineData(384)]
    [InlineData(576)]
    public void PrinterOutputIsBoundedRasterData(int width)
    {
        int stride=width/8;
        var frame=Thermal.Frame(width,new byte[129*stride]);
        Assert.Equal(new byte[]{27,64,29,118,48,0,(byte)stride,0,128,0},frame[..10]);
        Assert.Equal(1,frame[10+128*stride+6]);
        Assert.Throws<StoreError>(()=>Thermal.Frame(width,[0]));
        Assert.Throws<StoreError>(()=>Thermal.Frame(0,[]));
    }

    [Fact]
    public void WindowsAmountsAreWholeAndUnambiguous()
    {
        Assert.Equal(12500,RegisterInput.Money("١٢٥٠٠"));
        Assert.Equal(12500,RegisterInput.Money("۱۲۵۰۰"));
        Assert.Equal(StoreLimits.Tender,RegisterInput.Money(StoreLimits.Tender.ToString()));
        foreach(var invalid in new[]{"1,250","1.25","-1","1e6","8000000000000001",""})
            Assert.Throws<StoreError>(()=>RegisterInput.Money(invalid));
    }

    [Fact]
    public void WindowsOptionalPaymentAmountsDefaultOnlyBlankToZero()
    {
        Assert.Equal(0,RegisterInput.OptionalMoney(""));
        Assert.Equal(0,RegisterInput.OptionalMoney("   "));
        Assert.Equal(250,RegisterInput.OptionalMoney("٢٥٠"));
        Assert.Throws<StoreError>(()=>RegisterInput.OptionalMoney("invalid"));
        Assert.Throws<StoreError>(()=>RegisterInput.Money(""));
    }

    [Fact]
    public void WindowsStockUsesGramsAndWholePieces()
    {
        Assert.Equal(375,RegisterInput.Quantity("٠٫٣٧٥",true));
        Assert.Equal(1,RegisterInput.Quantity("0.001",true));
        Assert.Equal(StoreLimits.Stock,RegisterInput.Quantity("10000",true));
        Assert.Equal(StoreLimits.Stock,RegisterInput.Quantity("10000000",false));
        Assert.Throws<StoreError>(()=>RegisterInput.Quantity("0.0001",true));
        Assert.Throws<StoreError>(()=>RegisterInput.Quantity("10000.001",true));
        Assert.Throws<StoreError>(()=>RegisterInput.Quantity("1.5",false));
    }

    [Fact]
    public void WindowsWeightedTotalMatchesStoreReceipt()
    {
        var p=new Product(null,"01234","Apples","Fruit",500,1500,1000,20,null,Weighted:true);
        string id=Data(app.Handle("products",Data(p))).GetProperty("id").GetString()!;
        int grams=RegisterInput.Quantity("0.375",true);
        long due=RegisterInput.Value(grams,p.Price,p.Weighted);
        Assert.Equal(563,due);
        var receipt=Assert.IsType<Receipt>(app.Handle("pay",Data(new Payment(Guid.NewGuid(),[new(id,grams,p.Price)],due))));
        Assert.Equal(due,receipt.Total);
    }
}
