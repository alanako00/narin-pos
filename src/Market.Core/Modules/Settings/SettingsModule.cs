namespace Market.Core.Modules.Settings;

internal sealed class SettingsModule(IStoreTransactions store) : ISettings, ISettingsSetup
{
    public string? StoreName()
    {
        using var db = store.Open();
        return SettingsData.StoreName(db);
    }

    public void SaveBusiness(StoreSession db, BusinessSettings b)
    {
        string description = string.IsNullOrWhiteSpace(b.Type) ? "" : Required(b.Type, 80);
        SettingsData.SaveSettings(db, description, b);
    }
    public BusinessSettings GetBusinessSettings()
    {
        using var db = store.Open();
        string name = SettingsData.StoreName(db) ?? "";
        var logo = SettingsData.Logo(db);
        return SettingsData.Settings(db, name, logo)
            .SingleOrDefault() ?? new BusinessSettings(name, Logo: logo);
    }
    public void SetBusinessSettings(string user, BusinessSettings settings) => store.Write(db =>
    {
        RequireOwner(db, user);
        Switches.Check(settings, db.Plan);
        if (db.Plan.Features.Contains("serialTracking") && !settings.SerialTracking && SettingsData.HasSerialized(db) != 0)
            throw new StoreError("Turn off tracking for each serialized product in Inventory first.");
        if (settings.Logo is { Length: < 1 or > 1048576 }) throw new StoreError("Image must be smaller than 1 MB.");
        SettingsData.StoreTitle(db, Required(settings.Name));
        SaveBusiness(db, settings);
        SettingsData.StoreLogo(db, settings);
        store.Audit(db, user, "Business settings", settings.Type ?? "");
        return true;
    });

    public ReceiptSettings GetReceiptSettings(string user)
    {
        using var db = store.Open(); Authorize(db, user);
        return SettingsData.ReceiptSettings(db)
            .SingleOrDefault() ?? new ReceiptSettings();
    }
    public void SetReceiptSettings(string user, ReceiptSettings settings) => store.Write(db =>
    {
        RequireOwner(db, user);
        string Clean(string value, int limit)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            return Required(value, limit);
        }
        if (settings.Logo is { Length: < 1 or > 1048576 }) throw new StoreError("Image must be smaller than 1 MB.");
        SettingsData.SaveReceipt(db, new ReceiptSettings(Clean(settings.Title, 80), Clean(settings.Address, 160), Clean(settings.Phone, 60), Clean(settings.Footer, 160), settings.Logo));
        store.Audit(db, user, "Receipt settings", "Updated");
        return true;
    });
}
