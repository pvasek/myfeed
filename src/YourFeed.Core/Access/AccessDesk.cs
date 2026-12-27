using System.Net.Mail;
using System.Text;
using YourFeed.Storage;

namespace YourFeed.Core.Access;

/// <summary>Someone the administrator let in.</summary>
public sealed record Approved(string Email, DateTimeOffset Since);

public sealed record ApprovedList(IReadOnlyList<Approved> People)
{
    public static readonly ApprovedList Empty = new([]);
}

public enum Approval { Added, HadAccess, NotAnAddress }

/// <summary>Who may use the app: the administrator, who comes from the settings, and the people the administrator approves.</summary>
/// <param name="store">The whole storage, not one person's part of it.</param>
/// <param name="administrator">One email address. Anything else means there is no administrator.</param>
public sealed class AccessDesk(IDocumentStore store, ISecretStore secrets, TimeProvider clock, string? administrator)
{
    private const int LongestAddress = 254;

    public string? Administrator { get; } = AddressOf(administrator);

    public bool IsAdministrator(string? email) => Administrator is not null && AddressOf(email) == Administrator;

    /// <summary>The list is read every time, so a removed person is out with their next request.</summary>
    public async Task<bool> MayEnterAsync(string? email, CancellationToken ct = default) =>
        AddressOf(email) is { } address && (address == Administrator || (await ApprovedAsync(ct)).Any(p => p.Email == address));

    public async Task<IReadOnlyList<Approved>> ApprovedAsync(CancellationToken ct = default) =>
        ((await store.ReadAsync<ApprovedList>(Documents.Approved, ct))?.Value ?? ApprovedList.Empty).People;

    /// <summary>Everyone who has a feed.</summary>
    public async Task<IReadOnlyList<string>> EveryoneAsync(CancellationToken ct = default) =>
        [.. new[] { Administrator }.OfType<string>().Concat((await ApprovedAsync(ct)).Select(p => p.Email)).Distinct()];

    public async Task<Approval> ApproveAsync(string typed, CancellationToken ct = default)
    {
        if (AddressOf(typed) is not { } email) return Approval.NotAnAddress;
        if (email == Administrator) return Approval.HadAccess;
        var result = Approval.Added;
        await store.UpdateAsync<ApprovedList>(Documents.Approved, list =>
        {
            list ??= ApprovedList.Empty;
            result = list.People.Any(p => p.Email == email) ? Approval.HadAccess : Approval.Added;
            return result == Approval.HadAccess ? list
                : new ApprovedList([.. list.People.Append(new Approved(email, clock.GetUtcNow())).OrderBy(p => p.Email, StringComparer.Ordinal)]);
        }, ct);
        return result;
    }

    /// <summary>Deletes the person's keys too. Their feed stays, in case they come back. False when the person wasn't on the list.</summary>
    public async Task<bool> RemoveAsync(string typed, CancellationToken ct = default)
    {
        var email = AddressOf(typed);
        if (email is null || (await ApprovedAsync(ct)).All(p => p.Email != email)) return false;
        // The keys first: if that fails, the person is still listed and can be removed again.
        if (email != Administrator) await KeysDesk.ForgetAsync(secrets, User.IdOf(email), ct);
        var wasThere = false;
        await store.UpdateAsync<ApprovedList>(Documents.Approved, list =>
        {
            list ??= ApprovedList.Empty;
            wasThere = list.People.Any(p => p.Email == email);
            return wasThere ? new ApprovedList([.. list.People.Where(p => p.Email != email)]) : list;
        }, ct);
        return wasThere;
    }

    /// <summary>The one form an address is stored and compared in. Nothing when the text isn't exactly one plain address.</summary>
    private static string? AddressOf(string? typed)
    {
        var text = typed?.Trim() ?? "";
        // Only ASCII, because some other letters turn into a plain one when their case changes.
        return text.Length <= LongestAddress && Ascii.IsValid(text) && !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ',' or ';' or '"')
            && MailAddress.TryCreate(text, out var address) && address.Address == text && address.Host.Contains('.') ? text.ToLowerInvariant() : null;
    }
}
