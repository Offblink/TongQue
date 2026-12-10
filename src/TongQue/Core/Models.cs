using System.Text.Json.Serialization;

namespace TongQue.Core;

/// <summary>PBKDF2 哈希记录，PIN、密保答案、恢复码共用。</summary>
public sealed class PinRecord
{
    public string Algo { get; set; } = "PBKDF2-SHA256";
    public int Iterations { get; set; } = PinHasher.DefaultIterations;
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
}

public sealed class SecurityQuestion
{
    public string Question { get; set; } = "";
    public bool Custom { get; set; }
    public int Iterations { get; set; } = PinHasher.DefaultIterations;
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
}

public sealed class Rule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "exe";
    public string Match { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public PinRecord? Pin { get; set; }

    [JsonIgnore]
    public bool HasOwnPin => Pin is not null;
}

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public PinRecord? Pin { get; set; }
    public SecurityQuestion? SecurityQuestion { get; set; }
    public PinRecord? Recovery { get; set; }
    public List<Rule> Rules { get; set; } = new();
    public int GraceSeconds { get; set; } = 60;
    public DateTimeOffset? PausedUntil { get; set; }
    public int PinLength { get; set; } = 6;
    public bool Autostart { get; set; }
    public string LogLevel { get; set; } = "info";
}
