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
        Demand(db,user, feature switch
        {
            Feature.Warranties => "warrantyTracking",
            Feature.Variants => "productVariants",
            Feature.Reminders => "debtReminders",
            _ => throw new ArgumentOutOfRangeException(nameof(feature))
        });
    }
}
