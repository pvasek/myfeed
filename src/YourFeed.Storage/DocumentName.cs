using System.Text.RegularExpressions;

namespace YourFeed.Storage;

internal static partial class DocumentName
{
    /// <summary>Names are plain relative paths. Anything that could leave the store is refused.</summary>
    public static string Check(string name) =>
        Allowed().IsMatch(name) ? name : throw new ArgumentException($"Not a document name: '{name}'", nameof(name));

    [GeneratedRegex(@"^[A-Za-z0-9_-][A-Za-z0-9._-]*(/[A-Za-z0-9_-][A-Za-z0-9._-]*)*$")]
    private static partial Regex Allowed();
}
