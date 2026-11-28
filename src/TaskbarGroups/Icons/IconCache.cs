using System.Drawing;
using System.Drawing.Imaging;
using TaskbarGroups.Model;
using TaskbarGroups.Shell;

namespace TaskbarGroups.Icons;

/// <summary>
/// Program icons are pre-rendered at the exact pixel size the popup needs and stored as PNGs in
/// config\&lt;group&gt;\Icons, so opening the popup never has to ask the shell for icons.
/// Next to each PNG a .stamp file records what the icon was made from (the shortcut, its icon file,
/// its target). When any of those change, <see cref="RefreshIfChanged"/> re-renders the icon.
/// </summary>
static class IconCache
{
    public static Bitmap Get(Group g, ShortcutItem item, int px)
    {
        if (!item.Exists) return Gfx.MissingIcon(px);

        var file = PngFile(g, item, px);
        try
        {
            if (File.Exists(file)) return Gfx.LoadBitmap(file);
        }
        catch { /* corrupt cache file: rebuild below */ }

        return ExtractAndStore(g, item, px);
    }

    /// <summary>
    /// Like <see cref="Get"/> but only reads the cache, never asks the shell (safe on any thread).
    /// Null when the icon isn't cached yet.
    /// </summary>
    public static Bitmap? TryGetCached(Group g, ShortcutItem item, int px)
    {
        if (!item.Exists) return Gfx.MissingIcon(px);
        var file = PngFile(g, item, px);
        try { return File.Exists(file) ? Gfx.LoadBitmap(file) : null; }
        catch { return null; }
    }

    /// <summary>
    /// Returns a fresh icon if the shortcut (or what it points at) changed since the cached one was
    /// made, otherwise null. Runs after the popup is on screen, so it never slows down opening.
    /// </summary>
    /// <param name="link">The shortcut's target and icon file if the caller already read them.</param>
    public static Bitmap? RefreshIfChanged(Group g, ShortcutItem item, int px, (string? Target, string? IconFile)? link = null)
    {
        if (!item.Exists) return null;
        var stamp = Stamp(item, link);
        var stampFile = Path.ChangeExtension(PngFile(g, item, px), ".stamp");
        try { if (File.Exists(stampFile) && File.ReadAllText(stampFile) == stamp) return null; } catch { }
        return ExtractAndStore(g, item, px, stamp);
    }

    static Bitmap ExtractAndStore(Group g, ShortcutItem item, int px, string? stamp = null)
    {
        stamp ??= Stamp(item);   // taken before extracting, so a change mid-way is caught next time
        var bmp = Extract(item, px);
        var file = PngFile(g, item, px);
        try
        {
            Directory.CreateDirectory(g.IconCacheDir);
            bmp.Save(file, ImageFormat.Png);
            File.WriteAllText(Path.ChangeExtension(file, ".stamp"), stamp);
        }
        catch (Exception ex) { Paths.LogError(ex, "Writing icon cache " + file); }
        return bmp;
    }

    static string PngFile(Group g, ShortcutItem item, int px) => Path.Combine(g.IconCacheDir, item.IconKey(px) + ".png");

    /// <summary>
    /// Fingerprint of everything an item's icon comes from: last-write times of the file itself and,
    /// for a shortcut, its custom icon file or else its target (an app update can change its icon).
    /// Store apps and folders get a constant stamp.
    /// </summary>
    static string Stamp(ShortcutItem item, (string? Target, string? IconFile)? link = null)
    {
        if (item.IsWindowsApp || item.IsFolder) return "-";
        var stamp = Mtime(item.FilePath);
        if (Path.GetExtension(item.FilePath).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var (target, icon) = link ?? ShellInfo.ReadLink(item.FilePath);
            if ((icon ?? target) is { } source) stamp += "|" + source.ToLowerInvariant() + "@" + Mtime(source);
        }
        return stamp;
    }

    static string Mtime(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return fi.Exists ? fi.LastWriteTimeUtc.Ticks + ":" + fi.Length : "none";
        }
        catch { return "err"; }
    }

    public static Bitmap Extract(ShortcutItem item, int px) =>
        (item.Exists ? ShellInfo.GetIcon(item.ShellPath, px) : null) ?? Gfx.MissingIcon(px);

    /// <summary>Pixel sizes the popup can need on the monitors currently connected.</summary>
    public static IEnumerable<int> NeededSizes(Group g) =>
        Screen.AllScreens
            .Select(s => Native.DpiAt(new Point(s.Bounds.X + s.Bounds.Width / 2, s.Bounds.Y + s.Bounds.Height / 2)))
            .Select(dpi => (int)Math.Round(g.IconSize * dpi / 96.0))
            .Distinct();

    public static void Rebuild(Group g)
    {
        try { if (Directory.Exists(g.IconCacheDir)) Directory.Delete(g.IconCacheDir, true); }
        catch (Exception ex) { Paths.LogError(ex, "Clearing icon cache"); }

        foreach (var px in NeededSizes(g))
            foreach (var item in g.Items)
                Get(g, item, px).Dispose();
    }
}
