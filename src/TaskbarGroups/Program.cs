using System.Drawing;
using TaskbarGroups.Editor;
using TaskbarGroups.Model;
using TaskbarGroups.Popup;
using TaskbarGroups.Shell;

namespace TaskbarGroups;

static class Program
{
    public static bool TestMode;

    /// <summary>
    ///   TaskbarGroups.exe              → editor
    ///   TaskbarGroups.exe &lt;group&gt;      → popup for that group (what taskbar pins run)
    ///   TaskbarGroups.exe --edit &lt;group&gt; → editor, opening that group
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        // DPI awareness first, so the pointer position and monitor DPI below are real pixels on
        // scaled displays (ApplicationConfiguration.Initialize would set the same mode, but later).
        Native.SetProcessDpiAwarenessContext(Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        // Grab the pointer position first thing: it's where the user clicked the taskbar button.
        Native.GetCursorPos(out var cp);
        var cursor = new Point(cp.X, cp.Y);
        Timing.Mark("main");

        // Popup: read the group and its icons on another thread while Windows Forms starts up.
        bool popup = args.Length > 0 && !args[0].StartsWith("--");
        var preload = popup ? Task.Run(() => PopupForm.Preload(args[0], cursor)) : null;

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Fatal(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fatal(e.ExceptionObject as Exception);
        ApplicationConfiguration.Initialize();
        Timing.Mark("init");

        if (args.Length > 0 && args[0] == "--shot") return Testing.Run(args[1..]);
        if (args.Length >= 3 && args[0] == "--apply-update") return Updater.Apply(args[1], args[2]);
        if (args.Length > 0 && args[0] == "--start-menu") return StartMenu(add: true);
        if (args.Length > 0 && args[0] == "--remove-start-menu") return StartMenu(add: false);
        if (preload != null) return RunPopup(args[0], cursor, preload);
        return RunEditor(args.Length >= 2 && args[0] == "--edit" ? args[1] : null);
    }

    static int RunPopup(string name, Point cursor, Task<PopupForm.Preloaded> preload)
    {
        Native.SetCurrentProcessExplicitAppUserModelID(Paths.AumidPrefix + name);

        var data = preload.GetAwaiter().GetResult();   // never throws: Preload logs and returns empty
        var g = data.Group;
        Timing.Mark("loaded");

        if (g == null || g.Items.Count == 0)
        {
            if (g == null)
                DarkPrompt.Show(null, "This group is gone", $"\"{name}\" doesn't exist anymore. Unpin this button, or make the group again.", "OK");
            else
                DarkPrompt.Show(null, "This group is empty", $"Open {Paths.AppName} to add programs to \"{g.DisplayName}\".", "OK");
            return 1;
        }

        Application.Run(new PopupForm(g, cursor, icons: data.Icons));
        return 0;
    }

    static int RunEditor(string? editName)
    {
        Native.SetCurrentProcessExplicitAppUserModelID(Paths.EditorAumid);
        Application.SetColorMode(SystemColorMode.Dark);

        using var mutex = new Mutex(true, @"Local\TaskbarGroups.Editor." + Paths.AppDir.GetHashCode(), out bool first);
        if (!first)
        {
            var hwnd = Native.FindWindow(null, MainForm.WindowTitle);
            if (hwnd != IntPtr.Zero)
            {
                if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9 /* SW_RESTORE */);
                Native.SetForegroundWindow(hwnd);
            }
            return 0;
        }

        Updater.CleanUp();
        Application.Run(new MainForm(editName));
        return 0;
    }

    /// <summary>Start menu entry for the editor (used by the installer), with the editor's AppUserModelID.</summary>
    static int StartMenu(bool add)
    {
        string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Paths.AppName + ".lnk");
        try
        {
            if (add) ShellInfo.CreateShortcut(lnk, Paths.ExePath, "", Paths.AppDir, Paths.ExePath, Paths.EditorAumid,
                "Put several programs behind one taskbar button");
            else if (File.Exists(lnk)) File.Delete(lnk);
            return 0;
        }
        catch (Exception ex) { Paths.LogError(ex, "Start menu shortcut"); return 1; }
    }

    static void Fatal(Exception? ex)
    {
        if (ex == null) return;
        Paths.LogError(ex, "Unhandled");
        // Plain message box on purpose: it works even if the app's own windows are what broke.
        MessageBox.Show($"Something went wrong:\n\n{ex.Message}\n\nDetails were saved to:\n{Paths.ErrorLog}",
            Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
