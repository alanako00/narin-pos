namespace Market.Core.Infrastructure;

// Only the existing store switches. Every check uses the caller's open connection.
internal enum Feature { Warranties, Variants, Reminders }

internal interface IFeaturePolicy
{
    void Require(StoreSession db, string user, Feature feature);
}

internal sealed class StoreFeaturePolicy : IFeaturePolicy
{
    public void Require(StoreSession db, string user, Feature feature)
    {
        Authorize(db, user, true);
        var sql = feature switch
        {
            Feature.Warranties => "SELECT warranty_tracking FROM business_settings",
            Feature.Variants => "SELECT product_variants FROM business_settings",
            Feature.Reminders => "SELECT customers AND debt_reminders FROM business_settings",
            _ => throw new ArgumentOutOfRangeException(nameof(feature))
        };
        if (db.Connection.Value<long>(sql) != 1)
            throw new StoreError("Enable this feature in Business settings.");
    }
}
