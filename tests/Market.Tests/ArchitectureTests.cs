using System.Reflection;
using System.Runtime.CompilerServices;
using Market.Core;
using Xunit;

namespace Market.Tests;

public sealed class ArchitectureTests
{
    static readonly Type[] Modules = typeof(Shop).Assembly.GetTypes()
        .Where(t => t.Namespace?.StartsWith("Market.Core.Modules.", StringComparison.Ordinal) == true
            && !t.IsNested && t.Name.EndsWith("Module", StringComparison.Ordinal)).ToArray();

    [Fact]
    public void EachUseCaseHasOneOwnerAndAnEntryPoint()
    {
        Type[] contracts = [typeof(ISales), typeof(IProducts), typeof(IStock), typeof(IPurchases),
            typeof(ICustomers), typeof(ISuppliers), typeof(IFinance), typeof(IPayments),
            typeof(IEmployees), typeof(IReporting), typeof(ISettings), typeof(ISetup), typeof(IBackups)];
        foreach (var contract in contracts)
        {
            Assert.Contains(contract, typeof(IStore).GetInterfaces());
            var owner = Assert.Single(typeof(Shop).Assembly.GetTypes(),
                t => t.IsClass && t != typeof(Shop) && contract.IsAssignableFrom(t));
            Assert.True(owner.IsSealed && owner.IsNotPublic);
            if (contract != typeof(IBackups)) Assert.Contains(owner, Modules);
            foreach (var method in contract.GetMethods())
                Assert.DoesNotContain("Sqlite", method.ToString()!);
        }
        Assert.DoesNotContain(typeof(Shop).Assembly.GetReferencedAssemblies(),
            a => a.Name is "PresentationFramework" or "Market.Desktop" or "Market.Web" or "NarinPOS");
    }

    [Fact]
    public void ModuleConstructorsUseOnlyAcyclicContracts()
    {
        var active = new HashSet<Type>();
        var visited = new HashSet<Type>();
        void Visit(Type module)
        {
            if (visited.Contains(module)) return;
            Assert.True(active.Add(module), $"Circular module dependency through {module.Name}");
            var constructor = Assert.Single(module.GetConstructors(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
            foreach (var parameter in constructor.GetParameters())
            {
                var port = parameter.ParameterType;
                Assert.True(port.IsInterface, $"{module.Name} directly depends on {port.Name}");
                if (port.FullName is "Market.Core.Infrastructure.IStoreTransactions"
                    or "Market.Core.Infrastructure.IFeaturePolicy") continue;
                Visit(Assert.Single(Modules, port.IsAssignableFrom));
            }
            active.Remove(module);
            visited.Add(module);
        }
        Assert.NotEmpty(Modules);
        foreach (var module in Modules) Visit(module);
    }

    static string Core([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "../../src/Market.Core"));

    [Fact]
    public void BusinessCodeUsesItsOwnAdapterAndDoesNotOwnSqlOrCommits()
    {
        var folder = Path.Combine(Core(), "Modules");
        foreach (var module in Modules)
        {
            string area = module.Name[..^"Module".Length];
            var paths = Directory.GetFiles(Path.Combine(folder, area), "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(paths);
            foreach (var path in paths)
            {
                var code = File.ReadAllText(path);
                Assert.DoesNotMatch(@"\b(Sqlite\w*|BeginTransaction|Commit|Rollback|Shop|StoreDatabase)\b|\.Connection\b", code);
                Assert.DoesNotMatch(@"(?i)\b(SELECT\s+.+\s+FROM|INSERT INTO|UPDATE\s+\w+\s+SET|DELETE FROM|PRAGMA)\b", code);
                foreach (var other in Modules.Except([module]))
                {
                    Assert.DoesNotContain(other.Name, code);
                    Assert.DoesNotContain(other.Name.Replace("Module", "Data") + ".", code);
                }
            }
        }
        foreach (var path in Directory.GetFiles(Path.Combine(Core(), "Infrastructure"), "*.cs", SearchOption.AllDirectories))
        {
            var code = File.ReadAllText(path);
            Assert.DoesNotContain("Market.Core.Modules.", code);
            if (Path.GetFileName(path) is not ("StoreDatabase.cs" or "StoreSession.cs"))
                Assert.DoesNotMatch(@"\b(BeginTransaction|Commit|Rollback)\s*\(", code);
            if (Path.GetFileName(path).EndsWith("Data.cs", StringComparison.Ordinal))
                Assert.DoesNotMatch(@"\b(Required|RequireItems|Expiry|Authorize)\s*\(", code);
        }
    }
}
