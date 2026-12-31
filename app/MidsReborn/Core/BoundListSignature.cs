namespace Mids_Reborn.Core;

internal readonly record struct BoundListSignature(
    string DatabaseGeneration,
    int RootPowersetId,
    string SectionFingerprint);
