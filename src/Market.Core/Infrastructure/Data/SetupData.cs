namespace Market.Core.Infrastructure;

internal static class SetupData
{
    internal static long StoreCount(StoreSession db) =>
        db.Connection.Value<long>("SELECT count(*) FROM store");

    internal static int InsertStore(StoreSession db, Setup setup) =>
        db.Connection.Run("INSERT INTO store VALUES(1,@p0,@p1)", Key(), Required(setup.Store));
}
