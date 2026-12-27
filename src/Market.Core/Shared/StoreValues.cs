using System.Globalization;

namespace Market.Core;

internal static class StoreValues
{
    internal static string Key() => Guid.NewGuid().ToString("N");
    internal static string Day(DateTimeOffset date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Required(string? input, int limit = 80)
    {
        var s = input?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > limit || s.Any(char.IsControl))
            throw new StoreError($"Enter a value with 1 to {limit} characters.");
        return s;
    }

    internal static string? Expiry(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new StoreError("Invalid expiry date.");
        return value;
    }

    internal static long Round(decimal amount, long divisor) => (long)Math.Round(amount / divisor, 0, MidpointRounding.AwayFromZero);

    internal static void RequireItems(Item[] items)
    {
        if (items is not { Length: > 0 and <= StoreLimits.TransactionLines } ||
            items.Any(i => i == null || i.Quantity is < 1 or > StoreLimits.Stock || string.IsNullOrWhiteSpace(i.Id)) ||
            items.DistinctBy(x => x.Id).Count() != items.Length)
            throw new StoreError("Check product quantities and duplicates.");
    }
}
