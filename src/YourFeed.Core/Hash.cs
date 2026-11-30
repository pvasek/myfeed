using System.Security.Cryptography;
using System.Text;

namespace YourFeed.Core;

public static class Hash
{
    /// <summary>A short stable ID derived from its parts.</summary>
    public static string Of(params string[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts))))[..24];
}
