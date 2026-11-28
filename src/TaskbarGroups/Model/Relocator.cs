using TaskbarGroups.Shell;

namespace TaskbarGroups.Model;

/// <summary>
/// Finds programs again after they were moved or renamed, so the group fixes itself.
///
/// For every item a hidden tracking link is kept in config\&lt;group&gt;\Track. Windows records NTFS
/// link-tracking data in it and can say where the item went. A shortcut can't be tracked itself
/// (Windows always follows it through to its program), so for .lnk/.url items the folder that
/// holds the shortcut is tracked instead, and a renamed shortcut is recognised by what it opens.
/// </summary>
static class Relocator
{
    static string TrackDir(Group g) => Path.Combine(g.Dir, "Track");
    static string TrackFile(Group g, ShortcutItem i) => Path.Combine(TrackDir(g), i.Key + ".lnk");

    /// <summary>
    /// Records what's needed to find an existing item later. Cheap when nothing changed.
    /// Returns true if the item's stored data changed (the group should be saved).
    /// </summary>
    public static bool Remember(Group g, ShortcutItem item, string? currentTarget = null)
    {
        if (item.IsWindowsApp || !item.Exists) return false;
        bool changed = false;
        if (item.IsShortcutFile)
        {
            var target = currentTarget ?? ShellInfo.ReadLink(item.FilePath).Target ?? "";
            if (target.Length > 0 && !string.Equals(target, item.Target, StringComparison.OrdinalIgnoreCase))
            {
                item.Target = target;
                changed = true;
            }
        }

        var track = TrackFile(g, item);
        if (!File.Exists(track))
        {
            try
            {
                Directory.CreateDirectory(TrackDir(g));
                ShellInfo.CreateTrackingLink(TrackedPath(item), track);
            }
            catch (Exception ex) { Paths.LogError(ex, "Writing tracking link for " + item.FilePath); }
        }
        return changed;
    }

    /// <summary>Points a missing item at its new location. Returns true if it was found.</summary>
    public static bool TryRelocate(Group g, ShortcutItem item)
    {
        if (item.IsWindowsApp || item.Exists) return false;
        var found = Find(g, item);
        if (found == null) return false;

        string oldTrack = TrackFile(g, item);
        string oldBase = TrackedPath(item);
        item.FilePath = found;
        string newBase = TrackedPath(item);

        // Keep a custom "Start in" folder that lived inside the moved folder working.
        if (item.WorkingDirectory.Length > 0 && IsUnder(item.WorkingDirectory, oldBase))
            item.WorkingDirectory = newBase + item.WorkingDirectory[oldBase.Length..];

        try { File.Delete(oldTrack); } catch { /* best effort */ }
        Remember(g, item);
        return true;
    }

    /// <summary>Relocates every missing item and saves the group if any were found. Returns how many.</summary>
    public static int FixGroup(Group g)
    {
        int found = g.Items.Count(i => TryRelocate(g, i));
        if (found > 0)
        {
            try { g.SaveXml(); }
            catch (Exception ex) { Paths.LogError(ex, "Saving found programs for " + g.Name); }
        }
        return found;
    }

    /// <summary>Deletes tracking links of items that are no longer in the group.</summary>
    public static void Prune(Group g)
    {
        var dir = TrackDir(g);
        if (!Directory.Exists(dir)) return;
        var keep = g.Items.Select(i => i.Key + ".lnk").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(dir, "*.lnk"))
            if (!keep.Contains(Path.GetFileName(f)))
                try { File.Delete(f); } catch { }
    }

    static string TrackedPath(ShortcutItem i) =>
        i.IsShortcutFile ? Path.GetDirectoryName(i.FilePath) ?? i.FilePath : i.FilePath;

    static bool IsUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    static string? Find(Group g, ShortcutItem item)
    {
        var track = TrackFile(g, item);
        string? Resolve() => File.Exists(track) ? ShellInfo.ResolveTrackingLink(track) : null;

        if (!item.IsShortcutFile)
        {
            var p = Resolve();
            return p != null && (File.Exists(p) || Directory.Exists(p)) ? p : null;
        }

        // Shortcut: find its folder (unchanged, or moved), then the shortcut inside it.
        string? dir = Path.GetDirectoryName(item.FilePath);
        if (dir == null || !Directory.Exists(dir)) dir = Resolve();
        if (dir == null || !Directory.Exists(dir)) return null;

        var sameName = Path.Combine(dir, Path.GetFileName(item.FilePath));
        if (File.Exists(sameName)) return sameName;

        // Renamed: the one shortcut in that folder that opens the same thing.
        if (item.Target.Length == 0) return null;
        var ext = Path.GetExtension(item.FilePath);
        var matches = Directory.EnumerateFiles(dir, "*" + ext)
            .Where(f => string.Equals(ShellInfo.ReadLink(f).Target, item.Target, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }
}
