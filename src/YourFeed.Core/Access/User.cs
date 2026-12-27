using YourFeed.Storage;

namespace YourFeed.Core.Access;

/// <summary>Someone with access, who has a feed of their own.</summary>
public static class User
{
    /// <summary>A name for folders and secrets that doesn't show the address.</summary>
    public static string IdOf(string email) => Hash.Of("user", email.Trim().ToLowerInvariant());

    /// <summary>Everything that belongs to one person, and nothing else.</summary>
    public static IDocumentStore StoreOf(IDocumentStore all, string userId) => new SubStore(all, "users/" + userId);
}
