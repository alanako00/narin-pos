using System.Security.Cryptography;
using System.Text.Json;
using Market.Core;

// Publisher workstation only. Never distribute this project with the till.
var json = OfflineConfiguration.Json;
var readable = new JsonSerializerOptions(json) { WriteIndented = true };
try
{
    switch (args)
    {
        case ["packages"]:
            foreach (var p in FeatureRegistry.Packages)
                Console.WriteLine($"{p.Id}  {p.Name} — {p.Scope}\n  {string.Join(", ",p.Features)}");
            break;
        case ["draft",var requestFile,var packageId,var output]:
            var request = JsonSerializer.Deserialize<Request>(Read(requestFile),json) ?? throw new StoreError("Invalid request.");
            var package = FeatureRegistry.Packages.SingleOrDefault(x=>x.Id == packageId) ?? throw new StoreError("Unknown package.");
            var plan = new CustomerPlan(FeatureRegistry.Schema,request.Identity,checked(request.Revision+1),
                package.Id,package.Features,new());
            FeatureRegistry.Validate(plan);
            WriteNew(output,JsonSerializer.Serialize(plan,readable));
            break;
        case ["sign",var input,var output]:
            var draft = JsonSerializer.Deserialize<CustomerPlan>(Read(input),json) ?? throw new StoreError("Invalid draft.");
            if (draft.RollbackOf != null) throw new StoreError("Use rollback with a previously signed file.");
            Sign(draft,output);
            break;
        case ["rollback",var input,var requestFile,var output]:
            var original = OfflineConfiguration.Verify(Read(input));
            var current = JsonSerializer.Deserialize<Request>(Read(requestFile),json) ?? throw new StoreError("Invalid request.");
            if (current.Identity != original.Identity || current.Revision <= original.Revision)
                throw new StoreError("Choose a previous file from the same installation.");
            Sign(original with {Revision = checked(current.Revision+1), RollbackOf = original.Revision},output);
            break;
        case ["verify",var file]:
            Console.WriteLine(JsonSerializer.Serialize(OfflineConfiguration.Verify(Read(file)),readable));
            break;
        default:
            Console.Error.WriteLine("""
                Narin.Issuer packages
                Narin.Issuer draft request.json package-id draft.json
                Narin.Issuer sign draft.json signed.json
                Narin.Issuer rollback earlier-signed.json current-request.json signed.json
                Narin.Issuer verify signed.json
                """);
            return 2;
    }
    return 0;
}
catch (Exception ex) when (ex is JsonException or IOException or CryptographicException or StoreError
    or OverflowException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

string Read(string file)
{
    if (new FileInfo(file).Length > 32768) throw new StoreError("Input file exceeds 32 KiB.");
    return File.ReadAllText(file);
}

void WriteNew(string file,string text)
{
    using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
    using var writer = new StreamWriter(stream);
    writer.WriteLine(text);
    Console.WriteLine("Created " + Path.GetFullPath(file));
}

void Sign(CustomerPlan plan, string output)
{
    FeatureRegistry.Validate(plan);
    var payload = JsonSerializer.SerializeToUtf8Bytes(plan,json);
    using var key = CngKey.Open("NarinPOS.Configuration.v1");
    using var signer = new ECDsaCng(key);
    var signature = signer.SignData(payload,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    var document = JsonSerializer.Serialize(new SignedConfiguration(payload,signature),json);
    OfflineConfiguration.Verify(document);
    WriteNew(output,document);
}

record Request(Installation Identity, long Revision);
