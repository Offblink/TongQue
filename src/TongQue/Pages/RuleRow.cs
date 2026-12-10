using Microsoft.UI.Xaml;

namespace TongQue.Pages;

public sealed class RuleRow
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Match { get; init; } = "";
    public bool Enabled { get; set; }
    public Visibility PinVisibility { get; init; }
    public Visibility StoreVisibility { get; init; }

    public string AccessibleName =>
        (PinVisibility == Visibility.Visible ? $"{Name}，{Match}，有独立 PIN" : $"{Name}，{Match}");
}
