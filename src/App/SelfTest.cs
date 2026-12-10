using System.IO.Compression;
using System.Text.Json.Nodes;
using VSLauncher.Core;

namespace VSInstanceLauncher;

/// <summary>
/// CI check of the real exe: builds the main window and every dialog, drives the main flows against a fake
/// game folder, and writes PASS/FAIL lines plus DONE to the results file. Exit code = failures.
/// </summary>
static class SelfTest
{
    public static int Run(string outFile)
    {
        var lines = new List<string>();
        int fails = 0;
        void Check(bool ok, string what) { lines.Add((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        void Pump(int ms = 300)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(10); }
        }

        Ui.Quiet = true;
        var root = Path.Combine(Path.GetTempPath(), "vsl-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Environment.SetEnvironmentVariable("VSLAUNCHER_CONFIG_DIR", Path.Combine(root, "cfg"));
        try
        {
            // Fake game: a harmless Windows exe stands in for Vintagestory.exe (it exits straight away).
            var game = Path.Combine(root, "game");
            Directory.CreateDirectory(game);
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(game, GameInstall.ClientExe));
            var normal = Path.Combine(root, "VintagestoryData");
            Directory.CreateDirectory(Path.Combine(normal, "Mods"));
            Directory.CreateDirectory(Path.Combine(normal, "Saves"));
            File.WriteAllBytes(Path.Combine(normal, "Saves", "Test World.vcdbs"), new byte[2048]);
            File.WriteAllText(Path.Combine(normal, "clientsettings.json"), new JsonObject
            {
                ["stringListSettings"] = new JsonObject
                {
                    ["modPaths"] = new JsonArray("Mods", Path.Combine(normal, "Mods")),
                    ["disabledMods"] = new JsonArray(),
                },
            }.ToJsonString());
            MakeMod(Path.Combine(normal, "Mods", "alpha_1.0.0.zip"), "alpha", "Alpha", "1.0.0");
            var extraMod = Path.Combine(root, "beta_2.0.0.zip");
            MakeMod(extraMod, "beta", "Beta", "2.0.0");

            var cfg = new LauncherConfig { GamePath = game, NormalDataPath = normal, InstancesRoot = Path.Combine(root, "instances") };
            cfg.FillDefaults();
            cfg.Save();
            var store = new InstanceStore(cfg);
            var inst = store.Create(new CreateOptions { Name = "CI pack", Source = store.Normal(), CopySettings = true, CopyMods = true, CopySaves = true });
            store.Create(new CreateOptions { Name = "Empty one" });
            Check(store.List().Count == 3, "instances created");

            using (var form = new MainForm(store))
            {
                form.Show();
                Pump();
                Check(form.Instances.Count == 3, "main window lists normal game + 2 instances");
                Check(form.Current != null && !form.Current.IsNormal, "an instance is selected on start");
                for (int i = 0; i < form.Instances.Count; i++) { form.SelectInstance(i); Pump(100); }
                Check(true, "selecting every instance didn't throw");

                var idx = form.Instances.ToList().FindIndex(x => x.Name == "CI pack");
                form.SelectInstance(idx);
                Pump();
                Check(form.Current?.Name == "CI pack", "select CI pack");
                Check(form.ModsList.Items.Count == 1 && form.ModsList.Items[0].Checked, "mod listed and enabled");
                Check(form.SavesList.Items.Count == 1, "world listed");
                Check(form.Text.Contains("v" + Ui.Version) && Ui.Version.Count(c => c == '.') == 2, $"version shown in the title bar ({form.Text})");
                foreach (TabPage t in form.Tabs.TabPages) { form.Tabs.SelectedTab = t; Pump(50); }

                form.ModsList.Items[0].Checked = false;
                Pump();
                Check(ClientSettingsFile.Load(inst.DataPath)!.IsDisabled("alpha", "1.0.0"), "unticking a mod disables it in clientsettings.json");
                Check(!ClientSettingsFile.Load(normal)!.IsDisabled("alpha", "1.0.0"), "normal game's settings untouched by the toggle");
                Check(form.ModsList.Items.Count == 1 && !form.ModsList.Items[0].Checked, "list shows the mod disabled after refresh");
                form.ModsList.Items[0].Checked = true;
                Pump();
                Check(!ClientSettingsFile.Load(inst.DataPath)!.IsDisabled("alpha", "1.0.0"), "ticking re-enables it");

                form.AddMods([extraMod]);
                Pump();
                Check(File.Exists(Path.Combine(inst.ModsPath, "beta_2.0.0.zip")) && form.ModsList.Items.Count == 2, "add mods copies the zip in");

                Check(Ui.TryLaunch(form, store, form.Current!), "launch starts the (fake) game");
                Check(Instance.Load(inst.Folder)!.Meta.LastPlayed != null, "last played saved");
                Check(ClientSettingsFile.Load(inst.DataPath)!.ModPaths.Contains(inst.ModsPath), "modPaths point at the instance at launch");

                form.SelectInstance(0);
                Pump();
                Check(form.Current?.IsNormal == true, "normal game selectable");
                form.Close();
                Pump();
            }

            foreach (var make in new Func<Form>[]
            {
                () => new NewInstanceDialog(store, null),
                () => new NewInstanceDialog(store, store.Find("CI pack")),
                () => new InstanceOptionsDialog(store, store.Find("CI pack")!),
                () => new SettingsDialog(cfg),
                () => new PromptDialog("t", "label", "x"),
                () => new PickInstanceDialog("t", "label", store.List()),
                () => new PickSavesDialog(SaveScanner.Scan(inst.SavesPath)),
            })
            {
                using var f = make();
                f.Show();
                Pump(100);
                Check(f.Visible, "dialog opens: " + f.GetType().Name);
                f.Close();
            }

            var tmp = Path.Combine(root, "recycle-me.txt");
            File.WriteAllText(tmp, "x");
            try { Ui.Recycle(tmp); Check(!File.Exists(tmp), "send to Recycle Bin"); }
            catch (Exception ex) { lines.Add("INFO recycle bin not available on this machine: " + ex.Message); }

            foreach (var q in Ui.QuietLog) lines.Add("INFO dialog: " + q.Replace('\n', ' '));
        }
        catch (Exception ex)
        {
            fails++;
            lines.Add("FAIL unexpected exception: " + ex.ToString().Replace('\n', ' '));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
        lines.Add($"{lines.Count(l => l.StartsWith("PASS"))} passed, {fails} failed");
        lines.Add("DONE");
        File.WriteAllLines(outFile, lines);
        return fails;
    }

    static void MakeMod(string path, string id, string name, string version)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("modinfo.json").Open());
        w.Write($"{{\"type\":\"code\",\"modid\":\"{id}\",\"name\":\"{name}\",\"version\":\"{version}\",\"dependencies\":{{\"game\":\"1.22.0\"}}}}");
    }
}
