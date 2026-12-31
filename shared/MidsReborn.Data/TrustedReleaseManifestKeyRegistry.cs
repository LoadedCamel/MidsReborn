using System.Collections.ObjectModel;

namespace MidsReborn.Data;

/// <summary>Public release keys shared by the planner and its updater.</summary>
public static class TrustedReleaseManifestKeyRegistry
{
    // Add public keys here during key rotation. Private keys never belong in an application package.
    public const string ReleaseKey2026Id =
        "mids-update-rsa-sha256:edf47d930a0a1f6476fb80eeb08550b81f2c6bb450ae14268fbd8e74aeee1718";

    private const string ReleaseKey2026PublicPem = """
        -----BEGIN PUBLIC KEY-----
        MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEA7vNoITZCkE5ys0vgZxlY
        FJRTabM4kCfKIbIKdgrgtR3D+tEyV0gRKi/WXFTHyrGPWAvjlMl6ULqZgj58pFwx
        P5cT9eg7jO03HeAVbpY/T6DpbhVZ6d//QRWBDtsOA/K3BA0R25EqJaQeoRo6X+So
        +AZRdjLV2P4mX9IBCaNSHMULoqiR8au17k7YSfRNKMWWfNCN8oQq+VAiat0RdR0t
        GCUq7m4VabPPbd7ImoP3/4xcOVv8dCiXFJiGP3Cw+Kcl7Ew3QBT8x1m3cBP43Oty
        Hj9f9+c9iLAZaEBWKNvSTZUZDKrSN2DLJH/MyU1yLqGephZ4Vumi+E6zeGSGtr4V
        G/8lDmoQRGklktiSuQ8QN/vWmZ24ZWRsF9USet3JvRWCaLxQy4Filv7AdNsrC6ws
        XlGfPBSdpmuFG+1YA43AulwuatS6fxRyrJ3IB1Abut7h2AaKzD8eko58n6an3wd+
        uAzahQWupwbuJ57wXzmdenElcHFZzdOuRSFg4qJ3klX9AgMBAAE=
        -----END PUBLIC KEY-----
        """;

    private static readonly IReadOnlyDictionary<string, string> Keys =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ReleaseKey2026Id] = ReleaseKey2026PublicPem,
            // BEGIN PACKAGER PUBLIC KEYS
            ["mids-update-rsa-sha256:7a671e750e67e9987927db884b9b0ca667cdfa7694996706a01113239d0b8d38"] = """
                -----BEGIN PUBLIC KEY-----
                MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAnQwbuEgVNc++HqpNg+vv
                GSFx3ZCUm6gs/bxq/J4oHp6ruCopLYF/vFrwskJwpQnthpwgx6Oh4BI+7hU2Y9yw
                INhjTL/HCcQVv3CPnecYtf+zdC+fQTIiiMTBIXZbnUjnPU09fDG6ckXjkWfykv4Y
                l3eByg13AuzfO717R5u0o4PDnUP/eq5/q1wEKO9gWgP1MpZqO0xnFxgTml/CV8Tg
                4S1yd3QqnPHDWKXiBsc0eJr5H7jMpQbrA9V027EEMsIalHukpi8cXV3ZXArDnIfr
                nMh4tnJ0Jm3Bn0gSMSW3iohNG6MjbvQ0p76bGlumdlK8KYSYFmSJwgalIHngCYL+
                uo48ejvaawZ3rPdV1B1XDCdYAzrxiuKnaWVQY49KUOqZZfGllfXWzsV+g+7WM65G
                t4QKMr1L7n06jN618hV8HgV9r7CKUXtECMyUI+dp6UfkQEl45XbcCHrzLtJsptF4
                /NBPhYRUvNeJ4rsh9bNXwSRp1EN687MLKg7iIiXFxAgNAgMBAAE=
                -----END PUBLIC KEY-----
                """,
            // END PACKAGER PUBLIC KEYS
        });

    public static IReadOnlyCollection<string> KeyIds => Keys.Keys.ToArray();

    public static string? Resolve(string publicKeyId) =>
        !string.IsNullOrWhiteSpace(publicKeyId) && Keys.TryGetValue(publicKeyId, out var pem)
            ? pem
            : null;
}
