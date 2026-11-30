using System.Text.RegularExpressions;

namespace YourFeed.Channels.Sites;

/// <summary>What a site's robots.txt says about a path. The longest rule that matches counts, and Allow wins a tie.</summary>
public static class RobotRules
{
    public static bool Allows(string rules, string path)
    {
        var (applies, inRules) = (false, false);
        var best = (Length: -1, Allow: true);
        foreach (var line in rules.Split('\n').Select(l => l.Split('#')[0].Trim()).Where(l => l.Contains(':')))
        {
            var (field, value) = (line[..line.IndexOf(':')].Trim().ToLowerInvariant(), line[(line.IndexOf(':') + 1)..].Trim());
            if (field == "user-agent")
            {
                if (inRules) (applies, inRules) = (false, false); // a new group
                applies |= value == "*" || value.Equals("FeedReader", StringComparison.OrdinalIgnoreCase);
            }
            else if (field is "allow" or "disallow")
            {
                inRules = true;
                if (!applies || value == "" || !Matches(value, path)) continue;
                if (value.Length > best.Length || (value.Length == best.Length && field == "allow")) best = (value.Length, field == "allow");
            }
        }
        return best.Allow;
    }

    private static bool Matches(string rule, string path)
    {
        var end = rule.EndsWith('$') ? "$" : "";
        return Regex.IsMatch(path, "^" + Regex.Escape(rule.TrimEnd('$')).Replace("\\*", ".*") + end, RegexOptions.None, TimeSpan.FromMilliseconds(200));
    }
}
