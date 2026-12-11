namespace VirtuaSwitcher.Models;

/// <summary>One monitor in a preset's saved layout, in desktop pixels. Used to draw the layout.</summary>
public record MonitorInfo(string Name, int X, int Y, int Width, int Height, int RefreshHz, bool IsPrimary)
{
    public string Mode => RefreshHz > 0 ? $"{Width} × {Height} · {RefreshHz} Hz" : $"{Width} × {Height}";
}
