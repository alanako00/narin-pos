namespace Market.Core;

public sealed partial class Shop
{
    public ReceiptSettings GetReceiptSettings(string user)
    {
        using var db=Open();Authorize(db,user);
        return db.Query("SELECT title,address,phone,footer,logo FROM receipt_settings WHERE singleton=1",
            r=>new ReceiptSettings(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.IsDBNull(4)?null:(byte[])r.GetValue(4)))
            .SingleOrDefault()??new ReceiptSettings();
    }
    public void SetReceiptSettings(string user,ReceiptSettings settings)=>Write(db=>{
        RequireOwner(db,user);
        string Clean(string value,int limit)
        {
            if(string.IsNullOrWhiteSpace(value))return "";
            return Required(value,limit);
        }
        if(settings.Logo is {Length: <1 or >1048576})throw new StoreError("Image must be smaller than 1 MB.");
        db.Run("""
            INSERT INTO receipt_settings VALUES(1,@p0,@p1,@p2,@p3,@p4)
            ON CONFLICT(singleton) DO UPDATE SET title=excluded.title,address=excluded.address,phone=excluded.phone,footer=excluded.footer,logo=excluded.logo
            """,Clean(settings.Title,80),Clean(settings.Address,160),Clean(settings.Phone,60),Clean(settings.Footer,160),settings.Logo);
        Audit(db,user,"Receipt settings","Updated");
        return true;
    });
}
