using Market.Core;
using System.Globalization;

namespace Market.Windows;

// Parse amounts independently of Windows display language. Separators used
// for grouping are ambiguous at a till and are never silently stripped.
internal static class RegisterInput
{
    static string Normalize(string text)=>new string(text.Trim().Select(c=>c switch
    {
        >= '٠' and <= '٩'=>(char)('0'+c-'٠'),
        >= '۰' and <= '۹'=>(char)('0'+c-'۰'),
        '٫'=>'.',
        _=>c
    }).ToArray());

    internal static long Money(string value)
    {
        if (!long.TryParse(Normalize(value),NumberStyles.None,CultureInfo.InvariantCulture,out var amount)
            || amount>StoreLimits.Tender)
            throw new StoreError("Enter a whole amount in IQD.");
        return amount;
    }

    internal static long OptionalMoney(string value)=>string.IsNullOrWhiteSpace(value)?0:Money(value);
    internal static int Quantity(string value,bool weighted)
    {
        var text=Normalize(value);
        int point=text.IndexOf('.');
        if ((point>=0&&(!weighted||text.Length-point>4)) ||
            !decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var units) || units>StoreLimits.Stock)
            throw new StoreError("Check product quantities and duplicates.");
        if(weighted)units*=1000;
        if(units>StoreLimits.Stock)throw new StoreError("Check product quantities and duplicates.");
        return (int)units;
    }
    internal static long Value(int quantity,long price,bool weighted)=>
        (long)decimal.Round((decimal)quantity*price/(weighted?1000:1),0,MidpointRounding.AwayFromZero);
}
