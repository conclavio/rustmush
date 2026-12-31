using System.Drawing;
using System.Text.Json;
using TacSimShot.Models;

namespace TacSimShot.Session;

/// <summary>
/// Persisted Studio main-window geometry stored under <c>%LOCALAPPDATA%\tacsim-shot\window-state.json</c>
/// so window size, position, maximized state, and pane splitters carry across git checkouts and worktrees.
/// </summary>
public sealed class MainWindowState
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
    public int? OuterSplitterDistance { get; set; }
    public int? InnerSplitterDistance { get; set; }
}

public static class WindowStateStore
{
    public static string DefaultPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "tacsim-shot",
            "window-state.json");

    public static MainWindowState? Load(string? path = null)
    {
        string target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        if (!File.Exists(target)) return null;
        try
        {
            string json = File.ReadAllText(target);
            var state = JsonSerializer.Deserialize<MainWindowState>(json, TacSimJsonOptions.Pretty);
            if (state == null || state.Width <= 0 || state.Height <= 0) return null;
            return state;
        }
        catch
        {
            return null;
        }
    }

    public static bool Save(MainWindowState state, string? path = null)
    {
        if (state.Width <= 0 || state.Height <= 0) return false;
        string target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        try
        {
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AtomicFile.Write(target, JsonSerializer.Serialize(state, TacSimJsonOptions.Pretty));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Validates saved bounds against the current active monitor working areas and clamps them
    /// so disconnecting a monitor or changing display scaling never strands the Studio window off-screen.
    /// </summary>
    public static bool TryResolveRestoredBounds(
        MainWindowState? saved,
        IReadOnlyList<Rectangle> workingAreas,
        Size minimumSize,
        out Rectangle resolvedBounds,
        out bool maximized)
    {
        resolvedBounds = Rectangle.Empty;
        maximized = false;
        if (saved == null || workingAreas.Count == 0) return false;
        if (saved.Width < 300 || saved.Height < 240) return false;

        var raw = new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);

        // Pick the monitor with the largest overlap with the saved rectangle
        Rectangle bestArea = Rectangle.Empty;
        long bestOverlap = 0;
        foreach (var area in workingAreas)
        {
            var inter = Rectangle.Intersect(raw, area);
            long overlap = inter.Width > 0 && inter.Height > 0 ? (long)inter.Width * inter.Height : 0;
            if (overlap > bestOverlap)
            {
                bestOverlap = overlap;
                bestArea = area;
            }
        }

        // If the saved window is no longer visible on any connected monitor, fall back to primary area
        // while still honoring the user's preferred Width/Height clamped to the monitor.
        if (bestArea.IsEmpty)
        {
            bestArea = workingAreas[0];
            int w = Math.Clamp(saved.Width, Math.Min(minimumSize.Width, bestArea.Width), bestArea.Width);
            int h = Math.Clamp(saved.Height, Math.Min(minimumSize.Height, bestArea.Height), bestArea.Height);
            int x = bestArea.Left + (bestArea.Width - w) / 2;
            int y = bestArea.Top + (bestArea.Height - h) / 2;
            resolvedBounds = new Rectangle(x, y, w, h);
            maximized = saved.Maximized;
            return true;
        }

        int clampedW = Math.Clamp(saved.Width, Math.Min(minimumSize.Width, bestArea.Width), bestArea.Width);
        int clampedH = Math.Clamp(saved.Height, Math.Min(minimumSize.Height, bestArea.Height), bestArea.Height);
        int clampedX = Math.Clamp(saved.X, bestArea.Left, Math.Max(bestArea.Left, bestArea.Right - clampedW));
        int clampedY = Math.Clamp(saved.Y, bestArea.Top, Math.Max(bestArea.Top, bestArea.Bottom - clampedH));
        resolvedBounds = new Rectangle(clampedX, clampedY, clampedW, clampedH);
        maximized = saved.Maximized;
        return true;
    }
}
