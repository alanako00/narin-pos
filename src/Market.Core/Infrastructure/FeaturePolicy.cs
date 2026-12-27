using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

// Only the existing store switches. Every check uses the caller's open connection.
internal enum Feature { Warranties, Variants, Reminders }

internal interface IFeaturePolicy
{
    void Require(SqliteConnection db, string user, Feature feature);
}

internal sealed class StoreFeaturePolicy : IFeaturePolicy
{
    public void Require(SqliteConnection db,string user,Feature feature)
    {
        Authorize(db,user,true);
        var enabled=db.Query("SELECT warranty_tracking,product_variants,customers AND debt_reminders FROM business_settings",
            r=>r.GetBoolean((int)feature)).SingleOrDefault();
        if(!enabled)throw new StoreError("Enable this feature in Business settings.");
    }
}
