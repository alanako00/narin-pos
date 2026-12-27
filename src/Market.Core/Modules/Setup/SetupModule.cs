using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Initialization;

internal sealed class SetupModule(StoreDatabase store, IProductSetup products, IEmployeeSetup employees, ISettingsSetup settings) : ISetup
{
    public Staff Initialize(Setup setup) => store.Write(db =>
    {
        if (db.Value<long>("SELECT count(*) FROM store") > 0)
            throw new StoreError("Store already configured.");
        db.Run("INSERT INTO store VALUES(1,@p0,@p1)", Key(), Required(setup.Store));
        settings.SaveBusiness(db,new BusinessSettings(setup.Store,setup.BusinessType));
        var owner = employees.CreateUser(db, new(setup.Name, setup.Password), true);
        if (setup.Samples)
            foreach (var p in Samples)
                products.InsertProduct(db, owner.Id, p, p.Art);
        store.Audit(db, owner.Id, "Setup", owner.Name);
        return owner;
    });

    static readonly Product[] Samples = [
        new(null,"1001","Fresh milk · 1 L","Dairy",1100,1500,32,5,null,"milk"),
        new(null,"1002","White bread","Bakery",650,1000,18,5,null,"bread"),
        new(null,"1003","Orange juice · 1 L","Drinks",1500,2250,24,6,null,"juice"),
        new(null,"1004","Spring water · 500 ml","Drinks",200,500,64,10,null,"water"),
        new(null,"1005","Basmati rice · 1 kg","Pantry",2100,3000,15,5,null,"rice"),
        new(null,"1006","Potato chips","Snacks",500,750,4,5,null,"chips"),
        new(null,"1007","Plain yogurt · 500 g","Dairy",850,1250,20,5,null,"yogurt"),
        new(null,"1008","Cola · 330 ml","Drinks",400,750,48,8,null,"cola"),
        new(null,"1009","Dark chocolate","Snacks",1000,1750,14,4,null,"cocoa"),
        new(null,"1010","Sunflower oil · 1 L","Pantry",2000,2750,3,4,null,"oil"),
        new(null,"1011","Butter croissant","Bakery",600,1000,12,4,null,"roll"),
        new(null,"1012","Black tea · 100 g","Pantry",1800,2500,25,6,null,"tea")
    ];
}
