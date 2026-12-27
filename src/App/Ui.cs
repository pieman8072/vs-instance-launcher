using System.Diagnostics;
using Microsoft.VisualBasic.FileIO;
using VSLauncher.Core;

namespace VSInstanceLauncher;

/// <summary>Message boxes and small shell helpers. Quiet mode (self-test) logs instead of showing dialogs.</summary>
static class Ui
{
    public static bool Quiet;
    public static readonly List<string> QuietLog = [];
    public const string Title = "Vintage Story Instance Launcher";

    /// <summary>Launcher version from the csproj (e.g. "1.0.1"), without any build suffix.</summary>
    public static string Version => Application.ProductVersion.Split('+')[0];

    public static void Info(IWin32Window? owner, string text)
    {
        if (Quiet) { QuietLog.Add("INFO " + text); return; }
        MessageBox.Show(owner, text, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public static void Error(IWin32Window? owner, string text)
    {
        if (Quiet) { QuietLog.Add("ERROR " + text); return; }
        MessageBox.Show(owner, text, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public static bool Confirm(IWin32Window? owner, string text, bool defaultAnswerWhenQuiet = false)
    {
        if (Quiet) { QuietLog.Add("CONFIRM " + text); return defaultAnswerWhenQuiet; }
        return MessageBox.Show(owner, text, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }

    public static void OpenFolder(IWin32Window? owner, string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            if (Quiet) return;
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        catch (Exception ex) { Error(owner, "Couldn't open the folder: " + ex.Message); }
    }

    public static void OpenUrl(string url)
    {
        if (Quiet) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { }
    }

    /// <summary>
    /// Windows' own questions stay on, because it erases what doesn't fit in the Recycle Bin for good and only asks
    /// first with these. The self-test has nobody to answer them.
    /// </summary>
    public static UIOption RecycleDialogs => Quiet ? UIOption.OnlyErrorDialogs : UIOption.AllDialogs;

    public static void RecycleDirectory(string path) =>
        FileSystem.DeleteDirectory(path, RecycleDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);

    public static void RecycleFile(string path) =>
        FileSystem.DeleteFile(path, RecycleDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);

    public static void Recycle(string path)
    {
        if (Directory.Exists(path)) RecycleDirectory(path);
        else if (File.Exists(path)) RecycleFile(path);
    }

    /// <summary>Copying a world while the game has it open can give a broken copy, so ask first if the game is running.</summary>
    public static bool ConfirmWorldCopy(IWin32Window? owner) =>
        !GameInstall.IsGameRunning() ||
        Confirm(owner, "Vintage Story is running. A world that's open in the game can come out broken, or without your latest progress. Close the game first to be safe.\n\nCopy anyway?");

    /// <summary>Launch with the checks a player wants: game found, game updated warning.</summary>
    public static bool TryLaunch(IWin32Window? owner, InstanceStore store, Instance inst)
    {
        var change = store.GameVersionChange(inst);
        if (change != null)
        {
            var older = GameVersion.Compare(change.Value.New, change.Value.Old) < 0;
            var msg = $"\"{inst.Name}\" was last played on Vintage Story {change.Value.Old}, but its game folder now has {change.Value.New}.\n\n" +
                      (older ? "That's an older version. Worlds saved in a newer version may not open.\n\n"
                             : "Some mods may not work on the new version yet, and worlds opened in it can't go back to the old version.\n\n") +
                      "Tip: \"Keep game version\" lets an instance stay on one version while you update the main game.\n\nStart it anyway?";
            if (!Confirm(owner, msg, defaultAnswerWhenQuiet: true)) return false;
        }
        try
        {
            store.Launch(inst);
            return true;
        }
        catch (Exception ex)
        {
            Error(owner, "Couldn't start the game:\n\n" + ex.Message);
            return false;
        }
    }

    /// <summary>Make "Vintage Story - name.lnk" on the desktop (or in another folder) that starts this instance directly.</summary>
    public static string CreateShortcut(InstanceStore store, Instance inst, string? folder = null)
    {
        folder ??= Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var lnk = Path.Combine(folder, InstanceStore.SafeFolderName("Vintage Story - " + inst.Name) + ".lnk");
        var exe = Environment.ProcessPath ?? Application.ExecutablePath;
        var gameExe = GameInstall.ExePath(inst.EffectiveGamePath(store.Config));
        ShellLink.Save(lnk, exe, "--launch " + FileOps.QuoteArg(inst.Name), Path.GetDirectoryName(exe) ?? "",
            "Start Vintage Story with the " + inst.Name + " instance", File.Exists(gameExe) ? gameExe : exe);
        return lnk;
    }

    public static string Ago(DateTime? t)
    {
        if (t == null) return "never";
        var d = DateTime.Now - t.Value;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
        if (d.TotalDays < 30) return $"{(int)d.TotalDays} days ago";
        return t.Value.ToString("d MMM yyyy");
    }

    public static Button MakeButton(string text, EventHandler onClick, int width = 0)
    {
        var b = new Button { Text = text, AutoSize = width == 0, Height = 30, Margin = new Padding(3), Padding = new Padding(6, 0, 6, 0) };
        if (width > 0) b.Width = width;
        b.Click += onClick;
        return b;
    }
}
