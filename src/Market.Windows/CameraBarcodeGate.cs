using System.Diagnostics;

namespace Market.Windows;

// Require a short clear view before the same barcode can be counted again.
// A different barcode can be scanned immediately.
internal sealed class CameraBarcodeGate
{
    string? previous;
    long lastSeen;

    internal bool Observe(string? barcode,long timestamp)
    {
        if(string.IsNullOrWhiteSpace(barcode))
        {
            if(previous!=null&&Stopwatch.GetElapsedTime(lastSeen,timestamp)>=TimeSpan.FromMilliseconds(750))
                previous=null;
            return false;
        }

        bool fresh=barcode!=previous;
        previous=barcode;
        lastSeen=timestamp;
        return fresh;
    }
}
