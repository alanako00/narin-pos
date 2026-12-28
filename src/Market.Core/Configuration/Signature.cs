using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Market.Core;

public sealed record SignedConfiguration(byte[] Payload, byte[] Signature);

public static class OfflineConfiguration
{
    public static readonly JsonSerializerOptions Json = Options();
    static JsonSerializerOptions Options()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            AllowDuplicateProperties = false, MaxDepth = 8,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true
        };
        options.MakeReadOnly(populateMissingResolver:true);
        return options;
    }

    // Public X and Y coordinates only. The issuing tool holds the Windows key handle.
    const string PublicPoint = "ZzXUye0n5MBjzPHuN18QNt3P22oqtDhFdXWv+Ecunw5ohwUOQbMKnxm7SlFCpJP4TEK5K+aHqOFhJZUJEXRMFQ==";
    internal static ECParameters PublicKey()
    {
        var bytes = Convert.FromBase64String(PublicPoint);
        return new ECParameters { Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = bytes[..32], Y = bytes[32..] } };
    }

    public static CustomerPlan Verify(string document) => Verify(document, PublicKey());

    internal static CustomerPlan Verify(string document, ECParameters key)
    {
        if (string.IsNullOrWhiteSpace(document) || document.Length > 32768)
            throw new StoreError("Missing or oversized configuration.");
        try
        {
            var signed = JsonSerializer.Deserialize<SignedConfiguration>(document, Json);
            using var verifier = ECDsa.Create(key);
            if (signed?.Payload is not { Length: >0 and <=16384 } || signed.Signature is not { Length:64 } ||
                !verifier.VerifyData(signed.Payload, signed.Signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new StoreError("Invalid configuration signature.");
            var plan = JsonSerializer.Deserialize<CustomerPlan>(signed.Payload, Json)
                ?? throw new StoreError("Missing configuration.");
            FeatureRegistry.Validate(plan);
            return plan;
        }
        catch (Exception error) when (error is JsonException or CryptographicException or FormatException)
        {
            throw new StoreError("Invalid signed configuration file.");
        }
    }
}
