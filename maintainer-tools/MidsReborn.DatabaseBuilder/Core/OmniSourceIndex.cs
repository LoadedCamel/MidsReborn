using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

public sealed class OmniSourceIndex
{
    private readonly Dictionary<string, OmniSourceLocation> _byKey = new(DataKeyComparer.Instance);
    private readonly Dictionary<string, string> _identities = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ambiguousIdentities = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _indexedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<OmniSourceDuplicate> _duplicates = [];

    private OmniSourceIndex(ProviderId provider, string sourceRevision, string sourceRoot)
    {
        Provider = provider;
        SourceRevision = sourceRevision;
        SourceRoot = sourceRoot;
    }

    public ProviderId Provider { get; }
    public string SourceRevision { get; }
    public string SourceRoot { get; }
    public IReadOnlyCollection<OmniSourceLocation> Locations => _byKey.Values;
    public IReadOnlyList<OmniSourceDuplicate> Duplicates => _duplicates;

    public bool TryLocate(string key, out OmniSourceLocation location) => _byKey.TryGetValue(key, out location!);
    public bool IsIndexedPath(string path) => _indexedPaths.Contains(Path.GetFullPath(path));

    internal bool TryResolve(RecordKind kind, string candidate, out string key)
    {
        key = string.Empty;
        if (kind is not (RecordKind.Power or RecordKind.Powerset or RecordKind.Entity)) return false;
        var normalized = candidate.Trim();
        var expectedPrefix = Prefix(kind);
        if (normalized.StartsWith($"{expectedPrefix}:", StringComparison.OrdinalIgnoreCase) &&
            DataKey.TryParse(normalized, out var parsed))
        {
            if (!parsed.Kind.Equals(expectedPrefix, StringComparison.OrdinalIgnoreCase) || !_byKey.ContainsKey(parsed.Value)) return false;
            key = parsed.Value;
            return true;
        }

        var identityKey = $"{(int)kind}:{normalized}";
        if (_ambiguousIdentities.Contains(identityKey)) return false;
        if (_identities.TryGetValue(identityKey, out key)) return true;
        var stable = new DataKey(expectedPrefix, normalized).Value;
        if (!_byKey.ContainsKey(stable)) return false;
        key = stable;
        return true;
    }

    public async Task<PackageRecord> LoadExactAsync(
        string key,
        MaterializationReason reason,
        CancellationToken cancellationToken)
    {
        if (!_byKey.TryGetValue(key, out var location))
            throw new KeyNotFoundException($"Omni source index does not contain '{key}'.");
        var path = Path.Combine(SourceRoot, location.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var records = await new OmniRecordNormalizer().ReadAsync(SourceRoot, path, cancellationToken).ConfigureAwait(false);
        var record = records.Select(item => item.Record).SingleOrDefault(item => DataKeyComparer.Instance.Equals(item.Key, key))
                     ?? throw new InvalidDataException($"Indexed Omni location '{location.RelativePath}' no longer contains '{key}'.");
        if (!record.SourceHash.Equals(location.SourceHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Indexed Omni source '{location.RelativePath}' changed while the build was running.");
        record.Properties.Add(new DataProperty { Name = "materialization_reason", Value = DataValue.From(reason.ToString()) });
        return record;
    }

    public static async Task<OmniSourceIndex> BuildAsync(
        ProviderId provider,
        string sourceRoot,
        IEnumerable<string> files,
        CancellationToken cancellationToken)
    {
        var index = new OmniSourceIndex(provider, OmniRecordNormalizer.ReadSourceRevision(sourceRoot), Path.GetFullPath(sourceRoot));
        foreach (var path in files.OrderBy(path => Path.GetRelativePath(sourceRoot, path), StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(sourceRoot, path).Replace('\\', '/');
            if (!IsIndexedCandidate(relative)) continue;
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 256
            });
            if (!TryCreateLocation(relative, document.RootElement, bytes, out var location)) continue;
            if (!index._byKey.TryAdd(location.Key, location))
            {
                var first = index._byKey[location.Key];
                index._duplicates.Add(new OmniSourceDuplicate(
                    location.Key,
                    first.RelativePath,
                    location.RelativePath,
                    first.SourceHash.Equals(location.SourceHash, StringComparison.OrdinalIgnoreCase)));
            }
            index._indexedPaths.Add(Path.GetFullPath(path));
            index.AddIdentity(location.Kind, DataKey.Parse(location.Key).Identity, location.Key);
            index.AddIdentity(location.Kind, location.Key, location.Key);
        }
        return index;
    }

    private void AddIdentity(RecordKind kind, string identity, string key)
    {
        var identityKey = $"{(int)kind}:{identity}";
        if (_identities.TryGetValue(identityKey, out var existing) && !DataKeyComparer.Instance.Equals(existing, key))
            _ambiguousIdentities.Add(identityKey);
        else
            _identities[identityKey] = key;
    }

    private static bool IsIndexedCandidate(string relative)
    {
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return false;
        if (segments[0].Equals("entities", StringComparison.OrdinalIgnoreCase)) return true;
        if (!segments[0].Equals("powers", StringComparison.OrdinalIgnoreCase)) return false;
        var file = segments[^1];
        return !file.Equals("index.json", StringComparison.OrdinalIgnoreCase) || segments.Length >= 4;
    }

    private static bool TryCreateLocation(string relative, JsonElement root, byte[] bytes, out OmniSourceLocation location)
    {
        location = default!;
        if (root.ValueKind != JsonValueKind.Object) return false;
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var top = segments[0];
        RecordKind kind;
        string identity;
        string category;
        if (top.Equals("entities", StringComparison.OrdinalIgnoreCase))
        {
            kind = RecordKind.Entity;
            identity = FirstString(root, "internal_name", "name");
            category = "entities";
        }
        else if (Path.GetFileName(relative).Equals("index.json", StringComparison.OrdinalIgnoreCase))
        {
            kind = RecordKind.Powerset;
            identity = FirstString(root, "display_fullname");
            if (string.IsNullOrWhiteSpace(identity)) identity = $"{segments[^3]}.{FirstString(root, "name")}";
            category = segments[^3];
        }
        else
        {
            kind = RecordKind.Power;
            identity = FirstString(root, "full_name");
            category = identity.Split('.').FirstOrDefault() ?? segments.ElementAtOrDefault(1) ?? string.Empty;
        }
        if (string.IsNullOrWhiteSpace(identity)) return false;
        var key = new DataKey(Prefix(kind), identity).Value;
        location = new OmniSourceLocation(
            key,
            kind,
            relative,
            category,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            FirstString(root, "display_name", "name"),
            kind == RecordKind.Power ? FirstString(root, "powerset") : string.Empty,
            FirstString(root, "icon"),
            FirstString(root, "show_in_inventory"),
            FirstBoolean(root, "show_in_info"),
            FirstBoolean(root, "show_in_manage"),
            kind == RecordKind.Power && FirstBoolean(root, "auto_issue"),
            kind is RecordKind.Power or RecordKind.Powerset ? FirstString(root, "requires") : string.Empty);
        return true;
    }

    private static string FirstString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString()!;
        return string.Empty;
    }

    private static bool FirstBoolean(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string Prefix(RecordKind kind) => kind switch
    {
        RecordKind.Power => "power",
        RecordKind.Powerset => "powerset",
        RecordKind.Entity => "entity",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only powers, powersets, and entities are indexed on demand.")
    };
}

public sealed record OmniSourceLocation(
    string Key,
    RecordKind Kind,
    string RelativePath,
    string SourceCategory,
    string SourceHash,
    string DisplayName,
    string PowersetIdentity,
    string Icon,
    string ShowInInventory,
    bool ShowInInfo,
    bool ShowInManage,
    bool AutoIssue,
    string Requires);

public sealed record OmniSourceDuplicate(
    string Key,
    string FirstRelativePath,
    string DuplicateRelativePath,
    bool Equivalent);

public enum MaterializationReason
{
    PlayableRoot = 0,
    CatalogRoot = 1,
    ProviderSystemRoot = 2,
    PlannerStatePrerequisite = 3,
    MechanicalDependency = 4,
    LegacyCompatibility = 5,
    StructuralContainer = 6,
    AutomaticInherentCandidate = 7,
    ReviewedHiddenFamily = 8,
    RedirectInfrastructure = 9,
    ReviewedHiddenPower = 10
}
