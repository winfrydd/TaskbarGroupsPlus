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
    /// Returns a fresh icon if the shortcut (or what it points at) changed since the cached one was
    /// made, otherwise null. Runs after the popup is on screen, so it never slows down opening.
    /// </summary>
    public static Bitmap? RefreshIfChanged(Group g, ShortcutItem item, int px)
    {
        if (!item.Exists) return null;
        var stampFile = Path.ChangeExtension(PngFile(g, item, px), ".stamp");
        string? old = null;
        try { if (File.Exists(stampFile)) old = File.ReadAllText(stampFile); } catch { }
        if (old == Stamp(item)) return null;
        return ExtractAndStore(g, item, px);
    }

    static Bitmap ExtractAndStore(Group g, ShortcutItem item, int px)
    {
        var stamp = Stamp(item);   // taken before extracting, so a change mid-way is caught next time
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
    public static string Stamp(ShortcutItem item)
    {
        if (item.IsWindowsApp || item.IsFolder) return "-";
        var parts = new List<string> { Mtime(item.FilePath) };
        if (Path.GetExtension(item.FilePath).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var icon = ShellInfo.GetLinkIconFile(item.FilePath);
            var source = icon ?? ShellInfo.GetLinkTarget(item.FilePath);
            if (source != null) parts.Add(source.ToLowerInvariant() + "@" + Mtime(source));
        }
        return string.Join("|", parts);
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
