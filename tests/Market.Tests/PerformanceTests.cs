using System.Diagnostics;
using Market.Core;
using Xunit;
using Xunit.Abstractions;

namespace Market.Tests;

// The default run is a small correctness check. Set NARIN_BENCHMARK for larger, isolated runs.
public sealed class PerformanceTests(ITestOutputHelper output)
{
    sealed class FixedTime : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    }

    void Measure(string name, int count, Action operation)
    {
        var times = new double[count];
        for (int i = 0; i < count; i++)
        {
            long start = Stopwatch.GetTimestamp();
            operation();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(times);
        output.WriteLine(FormattableString.Invariant(
            $"{name} n={count} median={times[count / 2]:F3} ms p95={times[(int)Math.Ceiling(.95 * count)-1]:F3} ms"));
    }

    [Fact]
    public void CatalogSalesReportsAndVerifiedRecovery()
    {
        int size = Environment.GetEnvironmentVariable("NARIN_BENCHMARK") switch
        {
            null or "" => 20,
            "10000" => 10_000,
            "100000" => 100_000,
            _ => throw new ArgumentException("Choose 10000 or 100000 products.")
        };
        int history = size == 20 ? 5 : 1000;
        int runs = size == 20 ? 1 : 21;
        var root = Directory.CreateTempSubdirectory("narin-benchmark-");
        try
        {
            var shop = new Shop(root.FullName, new FixedTime());
            var user = shop.Initialize(new("Benchmark", "Owner", "test-only-pass", false)).Id;
            foreach (var batch in Enumerable.Range(1, size).Chunk(5000))
                shop.SaveProducts(user, batch.Select(i => new Product(null, i.ToString("D8"),
                    $"Product {i}", "Test", 600, 1000, 2000, 1, null)).ToArray());
            var products = shop.Catalog(user);
            Assert.Equal(size, products.Count);
            string code = size.ToString("D8");
            var items = products.Take(5).Select(p => new Item(p.Id!, 1, p.Price)).ToArray();
            void Checkout() => Assert.Equal(5000, shop.Pay(user, new(Guid.NewGuid(), items, 5000)).Total);
            for (int i = 0; i < history; i++) Checkout();
            output.WriteLine($"Products={size} initial receipts={history} lines per sale=5");
            Measure("Loaded barcode (last)", runs, () => Assert.NotNull(products.FirstOrDefault(p => p.Barcode == code)));
            Measure("Catalog", runs, () => Assert.Equal(size, shop.Catalog(user).Count));
            Measure("Checkout", runs, Checkout);
            long expected = (history + runs) * 5000L;
            Assert.Equal(expected, shop.Dashboard(user).Today.Revenue);
            Measure("Dashboard", runs, () => Assert.Equal(expected, shop.Dashboard(user).Today.Revenue));
            Measure("Overview", runs, () => Assert.Equal(expected, shop.Overview(user, "2026").Days.Single().Revenue));
            string snapshot = "";
            Measure("Verified backup", 1, () => snapshot = shop.Backup(user));
            output.WriteLine($"Snapshot bytes={new FileInfo(snapshot).Length}");
            Shop? restored = null;
            Measure("Restore", 1, () => restored = Shop.Restore(snapshot, Path.Combine(root.FullName, "restored")));
            Assert.Equal(expected, restored!.Report(user, "2026").Single().Revenue);
            Assert.Equal(2000 - history - runs, restored.Catalog(user).First().Stock);
        }
        finally { root.Delete(true); }
    }
}
