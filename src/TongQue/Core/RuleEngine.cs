namespace TongQue.Core;

/// <summary>纯匹配逻辑：路径 / AUMID、启用状态、宽限。</summary>
public sealed class RuleEngine
{
    private readonly Dictionary<string, DateTimeOffset> _grace = new(StringComparer.Ordinal);

    public Rule? Match(ForegroundInfo info, IEnumerable<Rule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Enabled && Matches(rule, info))
                return rule;
        }

        return null;
    }

    public static bool Matches(Rule rule, ForegroundInfo info) => rule.Kind switch
    {
        "package" => PackageMatches(rule.Match, info.Aumid),
        _ => info.Path is not null &&
             string.Equals(NormalizePath(rule.Match), NormalizePath(info.Path), StringComparison.OrdinalIgnoreCase),
    };

    public static bool PackageMatches(string ruleMatch, string? aumid)
    {
        if (string.IsNullOrWhiteSpace(ruleMatch) || string.IsNullOrEmpty(aumid))
            return false;

        if (string.Equals(ruleMatch, aumid, StringComparison.OrdinalIgnoreCase))
            return true;

        var bang = aumid.IndexOf('!');
        var familyName = bang > 0 ? aumid[..bang] : aumid;
        return string.Equals(ruleMatch, familyName, StringComparison.OrdinalIgnoreCase);
    }

    public void GrantGrace(string ruleId, int seconds)
    {
        if (seconds <= 0)
        {
            _grace.Remove(ruleId);
            return;
        }

        _grace[ruleId] = DateTimeOffset.Now.AddSeconds(seconds);
    }

    public bool InGrace(string ruleId, DateTimeOffset now) =>
        _grace.TryGetValue(ruleId, out var until) && until > now;

    public void ClearGrace(string ruleId) => _grace.Remove(ruleId);

    public void ClearAll() => _grace.Clear();

    private static string NormalizePath(string path)
    {
        var value = path.Trim();
        if (value.StartsWith(@"\\?\", StringComparison.Ordinal))
            value = value[4..];

        return value.TrimEnd(' ', '.');
    }
}
