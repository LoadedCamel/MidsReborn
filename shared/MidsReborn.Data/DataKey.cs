namespace MidsReborn.Data;

public readonly record struct DataKey
{
    public DataKey(string kind, string identity)
    {
        Kind = NormalizeKind(kind);
        Identity = NormalizeIdentity(identity);
    }

    public string Kind { get; }

    public string Identity { get; }

    public string Value => $"{Kind}:{Identity}";

    public static DataKey Parse(string value)
    {
        if (!TryParse(value, out var key))
        {
            throw new FormatException($"'{value}' is not a valid stable data key. Expected '<kind>:<identity>'.");
        }

        return key;
    }

    public static bool TryParse(string? value, out DataKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var separator = value.IndexOf(':');
        if (separator <= 0 || separator == value.Length - 1)
        {
            return false;
        }

        var kind = value[..separator].Trim();
        var identity = value[(separator + 1)..].Trim();
        if (kind.Length == 0 || identity.Length == 0)
        {
            return false;
        }

        key = new DataKey(kind, identity);
        return true;
    }

    public override string ToString() => Value;

    private static string NormalizeKind(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Trim().ToLowerInvariant();
    }

    private static string NormalizeIdentity(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Trim();
    }
}

public sealed class DataKeyComparer : IEqualityComparer<string>, IComparer<string>
{
    public static DataKeyComparer Instance { get; } = new();

    public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);

    public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj);

    public int Compare(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Compare(x, y);
}
