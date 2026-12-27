namespace YourFeed.Core.Sources;

/// <summary>Someone or some organisation the reader follows.</summary>
public sealed record Person(string Id, string Name, string? XHandle)
{
    /// <summary>No longer followed. Kept, because the names of older items come from here.</summary>
    public bool IsRemoved { get; init; }

    public static string IdFor(string handle) => Hash.Of("person", handle.TrimStart('@').ToLowerInvariant());
}

public sealed record PeopleList(IReadOnlyList<Person> People)
{
    public static readonly PeopleList Empty = new([]);
}

/// <summary>Matches that turned out to be someone else. They are never suggested again.</summary>
public sealed record Rejections(IReadOnlyList<Rejections.Match> Matches)
{
    /// <param name="Where">An address, a host, or nothing for the whole kind.</param>
    public sealed record Match(string Handle, ChannelKind Kind, string Where);

    public static readonly Rejections Empty = new([]);

    public bool Has(string handle, ChannelKind kind, string address) => Matches.Any(m =>
        m.Kind == kind && string.Equals(m.Handle, handle.TrimStart('@'), StringComparison.OrdinalIgnoreCase)
        && (m.Where == "" || m.Where == new Uri(address).Host || (m.Where.Contains("://") && WebAddress.Key(m.Where) == WebAddress.Key(address))));
}
