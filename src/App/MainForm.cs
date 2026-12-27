using VSLauncher.Core;

namespace VSInstanceLauncher;

sealed class MainForm : Form
{
    readonly InstanceStore store;
    LauncherConfig Cfg => store.Config;

    // left
    readonly ListView lvInstances;
    readonly Button btnClone, btnRename, btnDelete;
    // right
    readonly Label lblTitle, lblSub, lblWarning;
    readonly Button btnPlay, btnShortcut, btnKeepGame, btnOptions;
    readonly TabControl tabs;
    readonly ListView lvMods, lvSaves;
    readonly Label lblModsHint;
    readonly TextBox txtNotes;
    readonly ToolStripStatusLabel status;
    readonly ToolStripProgressBar progress;

    List<Instance> instances = [];
    Instance? current;
    bool populatingMods;
    bool warnedRunning;
    bool busy;
    bool inModCheck;

    public Instance? Current => current;
    public IReadOnlyList<Instance> Instances => instances;
    public ListView ModsList => lvMods;
    public ListView SavesList => lvSaves;
    public TabControl Tabs => tabs;
    public TextBox NotesBox => txtNotes;
    public Button PlayButton => btnPlay;

    public MainForm(InstanceStore store)
    {
        this.store = store;
        Text = $"{Ui.Title}  v{Ui.Version}";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1180, 720);
        MinimumSize = new Size(900, 560);
        TrySetIcon();

        // ---- menu ----
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("&New instance…", null, (_, _) => NewInstance());
        file.DropDownItems.Add("&Settings…", null, (_, _) => OpenSettings());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Open instances folder", null, (_, _) => Ui.OpenFolder(this, Cfg.InstancesRoot));
        file.DropDownItems.Add("Open game folder", null, (_, _) => Ui.OpenFolder(this, Cfg.GamePath));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("E&xit", null, (_, _) => Close());
        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("Vintage Story Mod DB", null, (_, _) => Ui.OpenUrl("https://mods.vintagestory.at/"));
        help.DropDownItems.Add("About", null, (_, _) => Ui.Info(this,
            $"{Ui.Title}\nVersion {Ui.Version}\n\nEach instance is its own Vintage Story data folder (mods, saves, settings, logs), " +
            "started with the game's --dataPath option.\n\nInstances folder:\n" + Cfg.InstancesRoot));
        menu.Items.Add(file);
        menu.Items.Add(help);
        MainMenuStrip = menu;

        // ---- status bar ----
        var statusStrip = new StatusStrip();
        status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        progress = new ToolStripProgressBar { Visible = false, Width = 200 };
        statusStrip.Items.Add(status);
        statusStrip.Items.Add(progress);
        statusStrip.Items.Add(new ToolStripStatusLabel("v" + Ui.Version) { ForeColor = SystemColors.GrayText, Name = "versionLabel" });

        // ---- left: instance list ----
        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6 };
        lvInstances = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
            HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };
        lvInstances.Columns.Add("Instance", 170);
        lvInstances.Columns.Add("Game", 65);
        lvInstances.Columns.Add("Mods", 50, HorizontalAlignment.Right);
        lvInstances.Columns.Add("Last played", 95);
        lvInstances.SelectedIndexChanged += (_, _) => OnInstanceSelected();
        lvInstances.DoubleClick += (_, _) => Play();
        lvInstances.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F2) Rename();
            else if (e.KeyCode == Keys.Delete) DeleteInstance();
            else if (e.KeyCode == Keys.Enter) Play();
        };

        var leftButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        leftButtons.Controls.Add(Ui.MakeButton("New…", (_, _) => NewInstance()));
        leftButtons.Controls.Add(btnClone = Ui.MakeButton("Clone", (_, _) => Clone()));
        leftButtons.Controls.Add(btnRename = Ui.MakeButton("Rename", (_, _) => Rename()));
        leftButtons.Controls.Add(btnDelete = Ui.MakeButton("Delete", (_, _) => DeleteInstance()));
        var leftTitle = new Label { Text = "Instances", Dock = DockStyle.Top, Height = 28, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold) };
        split.Panel1.Padding = new Padding(8);
        split.Panel1.Controls.Add(lvInstances);
        split.Panel1.Controls.Add(leftButtons);
        split.Panel1.Controls.Add(leftTitle);

        // ---- right: header ----
        var right = split.Panel2;
        right.Padding = new Padding(8);
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        lblTitle = new Label { AutoSize = true, Font = new Font(Font.FontFamily, 16f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2) };
        lblSub = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(2, 0, 0, 4) };
        btnPlay = new Button
        {
            Text = "▶  Play", Width = 150, Height = 52, Font = new Font(Font.FontFamily, 13f, FontStyle.Bold),
            BackColor = Color.FromArgb(56, 142, 60), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Right | AnchorStyles.Top,
        };
        btnPlay.FlatAppearance.BorderSize = 0;
        btnPlay.Click += (_, _) => Play();
        var titleStack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        titleStack.Controls.Add(lblTitle);
        titleStack.Controls.Add(lblSub);
        header.Controls.Add(titleStack, 0, 0);
        header.Controls.Add(btnPlay, 1, 0);
        header.SetRowSpan(btnPlay, 1);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        actions.Controls.Add(Ui.MakeButton("Open folder", (_, _) => { if (current != null) Ui.OpenFolder(this, current.DataPath); }));
        actions.Controls.Add(Ui.MakeButton("Logs", (_, _) => { if (current != null) Ui.OpenFolder(this, current.LogsPath); }));
        actions.Controls.Add(btnShortcut = Ui.MakeButton("Desktop shortcut", (_, _) => MakeShortcut()));
        actions.Controls.Add(btnKeepGame = Ui.MakeButton("Keep game version", (_, _) => KeepGameVersion()));
        actions.Controls.Add(btnOptions = Ui.MakeButton("Options…", (_, _) => OpenOptions()));

        lblWarning = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, ForeColor = Color.FromArgb(150, 80, 0), BackColor = Color.FromArgb(255, 243, 205),
            Padding = new Padding(8, 6, 8, 6), Visible = false, MaximumSize = new Size(2000, 0),
        };

        // ---- tabs ----
        tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 5) };

        // mods tab
        var modsPage = new TabPage("Mods") { Padding = new Padding(6) };
        lvMods = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, AllowDrop = true,
            HideSelection = false, ShowItemToolTips = true,
        };
        lvMods.Columns.Add("Mod", 230);
        lvMods.Columns.Add("Version", 80);
        lvMods.Columns.Add("Mod ID", 130);
        lvMods.Columns.Add("Needs game", 85);
        lvMods.Columns.Add("File", 200);
        lvMods.Columns.Add("Notes", 220);
        lvMods.ItemCheck += OnModCheck;
        lvMods.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        lvMods.DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) AddMods(files); };
        lvMods.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveMods(); };
        lvMods.ColumnClick += (_, e) => SortMods(e.Column);
        lblModsHint = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 0, 0, 4),
            Text = "Tick = enabled. Drag mod .zip files here to add them. Mods installed or updated from the game's own mod manager go into this instance only.",
        };
        var modButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        modButtons.Controls.Add(Ui.MakeButton("Add mods…", (_, _) => BrowseAddMods()));
        modButtons.Controls.Add(Ui.MakeButton("Remove", (_, _) => RemoveMods()));
        modButtons.Controls.Add(Ui.MakeButton("Copy to instance…", (_, _) => CopyModsTo()));
        modButtons.Controls.Add(Ui.MakeButton("Copy all from…", (_, _) => CopyAllModsFrom()));
        modButtons.Controls.Add(Ui.MakeButton("Mods folder", (_, _) => { if (current != null) Ui.OpenFolder(this, current.ModsPath); }));
        modButtons.Controls.Add(Ui.MakeButton("Mod configs", (_, _) => { if (current != null) Ui.OpenFolder(this, current.ModConfigPath); }));
        modButtons.Controls.Add(Ui.MakeButton("Find mods online", (_, _) => Ui.OpenUrl("https://mods.vintagestory.at/")));
        modButtons.Controls.Add(Ui.MakeButton("Refresh", (_, _) => RefreshDetails()));
        modsPage.Controls.Add(lvMods);
        modsPage.Controls.Add(lblModsHint);
        modsPage.Controls.Add(modButtons);

        // saves tab
        var savesPage = new TabPage("Worlds") { Padding = new Padding(6) };
        lvSaves = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
        lvSaves.Columns.Add("World", 240);
        lvSaves.Columns.Add("File", 200);
        lvSaves.Columns.Add("Size", 90, HorizontalAlignment.Right);
        lvSaves.Columns.Add("Last saved", 150);
        lvSaves.ShowItemToolTips = true;
        var saveButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        saveButtons.Controls.Add(Ui.MakeButton("Copy to instance…", (_, _) => CopySavesTo()));
        saveButtons.Controls.Add(Ui.MakeButton("Import from…", (_, _) => ImportSaves()));
        saveButtons.Controls.Add(Ui.MakeButton("Delete", (_, _) => DeleteSaves()));
        saveButtons.Controls.Add(Ui.MakeButton("Saves folder", (_, _) => { if (current != null) Ui.OpenFolder(this, current.SavesPath); }));
        saveButtons.Controls.Add(Ui.MakeButton("Refresh", (_, _) => RefreshDetails()));
        savesPage.Controls.Add(lvSaves);
        savesPage.Controls.Add(saveButtons);

        // notes tab
        var notesPage = new TabPage("Notes") { Padding = new Padding(6) };
        txtNotes = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, AcceptsTab = true };
        txtNotes.Leave += (_, _) => SaveNotes();
        notesPage.Controls.Add(txtNotes);

        tabs.TabPages.Add(modsPage);
        tabs.TabPages.Add(savesPage);
        tabs.TabPages.Add(notesPage);

        right.Controls.Add(tabs);
        right.Controls.Add(lblWarning);
        right.Controls.Add(actions);
        right.Controls.Add(header);

        Controls.Add(split);
        Controls.Add(statusStrip);
        Controls.Add(menu);

        Load += (_, _) =>
        {
            split.SplitterDistance = (int)(410 * DeviceDpi / 96.0);
            ReloadInstances(Cfg.LastSelected);
            if (!GameInstall.IsValid(Cfg.GamePath))
                Ui.Info(this, "Vintage Story wasn't found in the usual place. Set your game folder in File → Settings.");
        };
        // Leaving the window (another program, or one of our dialogs) doesn't raise the notes box's Leave event.
        Deactivate += (_, _) => SaveNotes();
        // Pick up changes made while the game ran (mods updated in game, new worlds).
        Activated += (_, _) => { SaveNotes(); if (!busy && !inModCheck && !populatingMods && current != null) RefreshDetails(keepScroll: true); };
        FormClosing += (_, e) =>
        {
            if (busy && e.CloseReason == CloseReason.UserClosing)
            {
                // closing now would leave half a copy behind
                e.Cancel = true;
                Ui.Info(this, "Still copying. Wait until it's done, then close the launcher.");
                return;
            }
            SaveNotes();
            Cfg.LastSelected = current?.Name;
            try { Cfg.Save(); } catch (Exception) { }
        };
    }

    void TrySetIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe != null) Icon = Icon.ExtractAssociatedIcon(exe);
        }
        catch (Exception) { }
    }

    void SetStatus(string text) => status.Text = text;

    // ================= instances =================

    public void ReloadInstances(string? select = null)
    {
        SaveNotes();
        select ??= current?.Name;
        current = null; // force the details to refresh with the reloaded instance
        instances = store.List();
        lvInstances.BeginUpdate();
        lvInstances.Items.Clear();
        var defaultVersion = GameInstall.Version(Cfg.GamePath);
        foreach (var inst in instances)
        {
            var game = inst.EffectiveGamePath(Cfg);
            var version = FileOps.SamePath(game, Cfg.GamePath) ? defaultVersion : GameInstall.Version(game);
            int modCount = 0;
            try { if (Directory.Exists(inst.ModsPath)) modCount = Directory.EnumerateFileSystemEntries(inst.ModsPath).Count(p => Directory.Exists(p) || p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)); }
            catch (Exception) { }
            var item = new ListViewItem(inst.Name) { Tag = inst };
            item.SubItems.Add(inst.MetaUnread ? "?" : version ?? "?");
            item.SubItems.Add(modCount.ToString());
            item.SubItems.Add(Ui.Ago(inst.Meta.LastPlayed));
            if (inst.IsNormal) item.Font = new Font(lvInstances.Font, FontStyle.Italic);
            if (!GameInstall.IsValid(game) || inst.MetaUnread) item.ForeColor = Color.Firebrick;
            lvInstances.Items.Add(item);
        }
        lvInstances.EndUpdate();

        var idx = select == null ? -1 : instances.FindIndex(i => string.Equals(i.Name, select, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = instances.Count > 1 ? 1 : 0;
        lvInstances.Items[idx].Selected = true;
        lvInstances.Items[idx].Focused = true;
        lvInstances.EnsureVisible(idx);
        SetStatus($"{instances.Count - 1} instance(s) in {Cfg.InstancesRoot}");
    }

    public void SelectInstance(int index)
    {
        if (index < 0 || index >= lvInstances.Items.Count) return;
        lvInstances.Items[index].Selected = true;
    }

    void OnInstanceSelected()
    {
        if (lvInstances.SelectedItems.Count == 0) return;
        var next = (Instance)lvInstances.SelectedItems[0].Tag!;
        if (current != null && current.Folder == next.Folder) return;
        SaveNotes();
        current = next;
        RefreshDetails();
    }

    void RefreshDetails(bool keepScroll = false)
    {
        var inst = current;
        if (inst == null) return;
        if (!inst.IsNormal && !Directory.Exists(inst.Folder)) { ReloadInstances(); return; }
        if (inst.MetaUnread && Instance.Load(inst.Folder) is { MetaUnread: false } readable) { ReloadInstances(readable.Name); return; }

        var game = inst.EffectiveGamePath(Cfg);
        var version = GameInstall.Version(game);
        lblTitle.Text = inst.Name;
        lblSub.Text = (GameInstall.IsValid(game) ? $"Vintage Story {version ?? "?"}" : "Game not found") +
                      (inst.Meta.GamePath != null ? " (own game folder)" : "") + "   •   " + inst.DataPath;

        btnClone.Enabled = btnShortcut.Enabled = !inst.MetaUnread;
        btnDelete.Enabled = !inst.IsNormal;
        btnRename.Enabled = btnKeepGame.Enabled = btnOptions.Enabled = !inst.IsNormal && !inst.MetaUnread;
        btnPlay.Enabled = GameInstall.IsValid(game) && !inst.MetaUnread;

        // warnings
        var warnings = new List<string>();
        if (inst.MetaUnread) warnings.Add(Instance.UnreadText + " Its worlds and mods are fine. Close that program and press Refresh.");
        if (!GameInstall.IsValid(game)) warnings.Add($"Vintagestory.exe isn't in \"{game}\". Fix it in Options (or File → Settings for the default).");
        var change = store.GameVersionChange(inst);
        if (change != null) warnings.Add($"The game has changed from {change.Value.Old} to {change.Value.New} since this instance was last played. Check your mods still work, or use \"Keep game version\" next time before updating.");
        if (!inst.IsNormal && !ClientSettingsFile.Exists(inst.DataPath))
            warnings.Add("This instance hasn't been started yet: you'll log in and pick settings the first time. Mods can be enabled/disabled after the first start.");
        lblWarning.Text = string.Join("\n", warnings);
        lblWarning.Visible = warnings.Count > 0;

        txtNotes.Text = inst.IsNormal ? "" : inst.Meta.Notes ?? "";
        txtNotes.Enabled = !inst.IsNormal && !inst.MetaUnread;
        txtNotes.PlaceholderText = inst.IsNormal ? "Notes can't be kept for the normal game." : "Notes about this instance (modpack, server, ideas...)";

        RefreshMods(version, keepScroll);
        RefreshSaves();
    }

    void RefreshMods(string? gameVersion, bool keepScroll)
    {
        var inst = current!;
        var topIndex = keepScroll && lvMods.TopItem != null ? lvMods.TopItem.Index : 0;
        var selected = lvMods.SelectedItems.Cast<ListViewItem>().Select(i => ((ModEntry)i.Tag!).FullPath).ToHashSet();
        var mods = ModScanner.Scan(inst.ModsPath);
        var dups = ModScanner.Duplicates(mods);
        ClientSettingsFile? cs = null;
        try { cs = ClientSettingsFile.Load(inst.DataPath); } catch (Exception) { }

        populatingMods = true;
        lvMods.BeginUpdate();
        lvMods.Items.Clear();
        int enabled = 0;
        foreach (var m in mods)
        {
            var notes = new List<string>();
            var item = new ListViewItem(m.DisplayName) { Tag = m, UseItemStyleForSubItems = false };
            item.SubItems.Add(m.Version ?? "");
            item.SubItems.Add(m.ModId ?? "");
            var needs = item.SubItems.Add(m.GameDependency ?? "");
            item.SubItems.Add(m.FileName);
            var disabled = m.ModId != null && cs != null && cs.IsDisabled(m.ModId, m.Version);
            item.Checked = !disabled;
            if (!disabled) enabled++;

            if (m.Problem != null) { notes.Add(m.Problem); item.ForeColor = Color.Firebrick; }
            if (m.ModId != null && dups.Contains(m.ModId)) { notes.Add("More than one version installed"); item.BackColor = Color.FromArgb(255, 236, 200); }
            if (gameVersion != null && m.GameDependency != null && GameVersion.Compare(m.GameDependency, gameVersion) > 0)
            {
                notes.Add($"Needs game {m.GameDependency}+");
                needs.ForeColor = Color.Firebrick;
            }
            else if (gameVersion != null && m.GameDependency != null && GameVersion.MinorOf(m.GameDependency) is { } mm &&
                     GameVersion.MinorOf(gameVersion) is { } gm && GameVersion.Compare(mm, gm) < 0)
            {
                notes.Add($"Made for {mm}, may not work on {gm}");
                needs.ForeColor = Color.DarkOrange;
            }
            var missing = ModScanner.MissingDependencies(m, mods);
            if (missing.Count > 0) notes.Add("Missing: " + string.Join(", ", missing));
            if (disabled) item.ForeColor = SystemColors.GrayText;
            item.SubItems.Add(string.Join("; ", notes));
            item.ToolTipText = string.Join("\n", new[] { m.DisplayName + (m.Version != null ? " " + m.Version : ""), m.Authors != null ? "by " + m.Authors : null, m.Description, m.Side != null ? "Side: " + m.Side : null }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            if (selected.Contains(m.FullPath)) item.Selected = true;
            lvMods.Items.Add(item);
        }
        lvMods.EndUpdate();
        populatingMods = false;
        if (keepScroll && topIndex > 0 && topIndex < lvMods.Items.Count) lvMods.TopItem = lvMods.Items[topIndex];
        tabs.TabPages[0].Text = $"Mods ({enabled}/{mods.Count})";
    }

    void RefreshSaves()
    {
        var inst = current!;
        lvSaves.BeginUpdate();
        lvSaves.Items.Clear();
        foreach (var s in SaveScanner.Scan(inst.SavesPath))
        {
            var item = new ListViewItem(s.Name) { Tag = s };
            item.SubItems.Add(s.FileName);
            item.SubItems.Add(FileOps.FormatSize(s.Size));
            item.ToolTipText = s.WorldName == null
                ? "Couldn't read the world name from inside this save (is the game using it?), so the file name is shown."
                : $"\"{s.WorldName}\" is the name shown in game; the file is {s.FileName}.";
            item.SubItems.Add(s.Modified.ToString("g"));
            lvSaves.Items.Add(item);
        }
        lvSaves.EndUpdate();
        tabs.TabPages[1].Text = $"Worlds ({lvSaves.Items.Count})";
    }

    void SaveNotes()
    {
        if (current == null || current.IsNormal) return;
        var text = string.IsNullOrWhiteSpace(txtNotes.Text) ? null : txtNotes.Text;
        if (text == current.Meta.Notes) return;
        current.Meta.Notes = text;
        try { current.SaveMeta(); } catch (Exception) { }
    }

    List<Instance> OtherInstances() => instances.Where(i => current == null || i.Folder != current.Folder).ToList();

    // ================= actions =================

    void Play()
    {
        if (current == null) return;
        SaveNotes();
        if (Ui.TryLaunch(this, store, current))
        {
            SetStatus($"Started {current.Name}");
            if (Cfg.CloseOnLaunch && !Ui.Quiet) { Close(); return; }
            ReloadInstances(current.Name);
        }
    }

    void NewInstance()
    {
        using var d = new NewInstanceDialog(store, current);
        if (d.ShowDialog(this) == DialogResult.OK && d.Options != null) CreateInstance(d.Options);
    }

    public void CreateInstance(CreateOptions o) =>
        RunBusy($"Creating {o.Name}…", () => store.Create(o), created =>
        {
            ReloadInstances(created.Name);
            SetStatus($"Created {created.Name}");
        });

    void Clone()
    {
        if (current == null) return;
        var src = current;
        var name = PromptDialog.Ask(this, "Clone instance", $"Name for the copy of \"{src.Name}\" (mods, worlds and settings are all copied):",
            src.IsNormal ? "My game copy" : src.Name + " copy", n => store.ValidateName(n));
        if (name != null) CloneTo(src, name);
    }

    public void CloneTo(Instance src, string name)
    {
        if (!Ui.ConfirmWorldCopy(this)) return;
        RunBusy($"Copying {src.Name}…", () => store.Clone(src, name), created => ReloadInstances(created.Name));
    }

    void Rename()
    {
        if (current == null || current.IsNormal) return;
        var inst = current;
        var name = PromptDialog.Ask(this, "Rename instance", "New name:", inst.Name, n => store.ValidateName(n, inst));
        if (name == null || name == inst.Name) return;
        try
        {
            var renamed = store.Rename(inst, name);
            current = null;
            ReloadInstances(renamed.Name);
            Ui.Info(this, "Renamed. Desktop shortcuts made for the old name won't work any more; make a new one with \"Desktop shortcut\".");
        }
        catch (IOException ex)
        {
            Ui.Error(this, "The name was changed, but the folder couldn't be renamed (is the game or a file from it open?).\n\n" + ex.Message);
            current = null;
            ReloadInstances(name);
        }
        catch (Exception ex) { Ui.Error(this, ex.Message); }
    }

    void DeleteInstance()
    {
        if (current == null || current.IsNormal) return;
        var inst = current;
        var size = FileOps.FormatSize(FileOps.DirectorySize(inst.Folder));
        if (!Ui.Confirm(this, $"Delete \"{inst.Name}\"?\n\nIts mods, worlds and settings ({size}) go to the Recycle Bin, so you can still restore them from there. If they don't fit in it, Windows asks before erasing them for good.")) return;
        try
        {
            Ui.RecycleDirectory(inst.Folder);
            current = null;
            ReloadInstances();
            SetStatus($"Deleted {inst.Name}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Ui.Error(this, "Couldn't delete it (is the game still running?):\n\n" + ex.Message); }
    }

    void MakeShortcut()
    {
        if (current == null) return;
        try
        {
            var lnk = Ui.CreateShortcut(store, current);
            Ui.Info(this, $"Made \"{Path.GetFileName(lnk)}\" on your desktop. It starts this instance straight away.\n\nKeep the launcher exe where it is, because the shortcut points at it.");
        }
        catch (Exception ex) { Ui.Error(this, "Couldn't make the shortcut: " + ex.Message); }
    }

    void KeepGameVersion()
    {
        if (current == null || current.IsNormal) return;
        var inst = current;
        var game = inst.EffectiveGamePath(Cfg);
        var version = GameInstall.Version(game);
        if (version == null) { Ui.Error(this, "Couldn't read the game version from that game folder."); return; }
        var target = store.KeptGamePath(version);
        if (inst.Meta.GamePath != null && FileOps.SamePath(inst.Meta.GamePath, target))
        {
            Ui.Info(this, $"\"{inst.Name}\" already has its own copy of Vintage Story {version}. Updating the main game won't change it.");
            return;
        }
        var exists = GameInstall.IsValid(target);
        var msg = exists
            ? $"There's already a kept copy of Vintage Story {version}. Point \"{inst.Name}\" at it, so updating the main game won't change this instance?"
            : $"Copy Vintage Story {version} ({FileOps.FormatSize(FileOps.DirectorySize(game))}) into the launcher's folder and point \"{inst.Name}\" at it?\n\n" +
              "Updating the main game later won't change this instance. Other instances can use the same copy (pick it in Options).";
        if (!Ui.Confirm(this, msg, defaultAnswerWhenQuiet: true)) return;
        var prog = new Progress<(int Done, int Total)>(p =>
        {
            progress.Maximum = Math.Max(1, p.Total);
            progress.Value = Math.Min(p.Done, progress.Maximum);
        });
        RunBusy($"Copying Vintage Story {version}…", () => store.KeepGameVersion(inst, prog), _ =>
        {
            ReloadInstances(inst.Name);
            SetStatus($"{inst.Name} now uses its own copy of Vintage Story {version}");
        });
    }

    void OpenOptions()
    {
        if (current == null || current.IsNormal) return;
        using var d = new InstanceOptionsDialog(store, current);
        if (d.ShowDialog(this) == DialogResult.OK) ReloadInstances(current.Name);
    }

    void OpenSettings()
    {
        using var d = new SettingsDialog(Cfg);
        if (d.ShowDialog(this) == DialogResult.OK) { current = null; ReloadInstances(); }
    }

    /// <summary>Run slow file work off the UI thread with the window disabled.</summary>
    async void RunBusy<T>(string what, Func<T> work, Action<T> done)
    {
        if (busy) return;
        busy = true;
        UseWaitCursor = true;
        foreach (Control c in Controls) if (c is SplitContainer or MenuStrip) c.Enabled = false;
        progress.Value = 0;
        progress.Visible = true;
        SetStatus(what);
        try
        {
            var result = await Task.Run(work);
            done(result);
        }
        catch (Exception ex) { Ui.Error(this, "That didn't work:\n\n" + ex.Message); SetStatus("Failed: " + ex.Message); }
        finally
        {
            foreach (Control c in Controls) if (c is SplitContainer or MenuStrip) c.Enabled = true;
            progress.Visible = false;
            UseWaitCursor = false;
            busy = false;
        }
    }

    public bool IsBusy => busy;

    // ================= mods =================

    void OnModCheck(object? sender, ItemCheckEventArgs e)
    {
        if (populatingMods || current == null) return;
        inModCheck = true;
        try { HandleModCheck(e); }
        finally { inModCheck = false; }
    }

    void HandleModCheck(ItemCheckEventArgs e)
    {
        if (current == null) return;
        var item = lvMods.Items[e.Index];
        var mod = (ModEntry)item.Tag!;
        var enable = e.NewValue == CheckState.Checked;
        if (mod.ModId == null)
        {
            e.NewValue = e.CurrentValue;
            Ui.Info(this, "This mod has no readable modinfo.json, so the game can't switch it off. Remove it instead.");
            return;
        }
        ClientSettingsFile? cs;
        try { cs = ClientSettingsFile.Load(current.DataPath); }
        catch (Exception ex) { e.NewValue = e.CurrentValue; Ui.Error(this, "Couldn't read clientsettings.json: " + ex.Message); return; }
        if (cs == null)
        {
            e.NewValue = e.CurrentValue;
            Ui.Info(this, "Start this instance once first. The game creates its settings file on the first start, and that's where enabled/disabled mods are kept.");
            return;
        }
        if (!warnedRunning && GameInstall.IsGameRunning())
        {
            warnedRunning = true;
            Ui.Info(this, "Vintage Story is running. Close it before changing mods, because the game saves its settings when it closes and would undo this change.");
        }
        cs.SetDisabled(mod.ModId, mod.Version, !enable);
        try { cs.Save(); }
        catch (Exception ex) { e.NewValue = e.CurrentValue; Ui.Error(this, "Couldn't save: " + ex.Message); return; }
        item.ForeColor = enable ? (mod.Problem != null ? Color.Firebrick : SystemColors.WindowText) : SystemColors.GrayText;
        var inst = current;
        BeginInvoke(() => { if (current == inst) RefreshMods(GameInstall.Version(inst.EffectiveGamePath(Cfg)), keepScroll: true); });
    }

    void BrowseAddMods()
    {
        if (current == null) return;
        using var d = new OpenFileDialog { Title = "Add mods to " + current.Name, Filter = "Vintage Story mods (*.zip;*.dll;*.cs)|*.zip;*.dll;*.cs|All files|*.*", Multiselect = true };
        if (d.ShowDialog(this) == DialogResult.OK) AddMods(d.FileNames);
    }

    public void AddMods(IEnumerable<string> paths)
    {
        if (current == null) return;
        int added = 0;
        var replaced = new List<string>();
        var existing = ModScanner.Scan(current.ModsPath);
        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p) && !File.Exists(Path.Combine(p, "modinfo.json"))) continue;
                var target = Path.Combine(current.ModsPath, Path.GetFileName(p.TrimEnd('\\', '/')));
                if (FileOps.SamePath(Path.GetDirectoryName(p.TrimEnd('\\', '/')) ?? "", current.ModsPath)) continue;
                // Same mod, other version: offer to replace the old file.
                var incoming = p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ModScanner.ReadZip(p) : null;
                var old = incoming?.ModId == null ? null : existing.FirstOrDefault(m => string.Equals(m.ModId, incoming.ModId, StringComparison.OrdinalIgnoreCase) && !FileOps.SamePath(m.FullPath, target));
                var replaceOld = old != null && Ui.Confirm(this, $"{incoming!.DisplayName} {old.Version} is already installed. Replace it with {incoming.Version}?\n\n(The old file goes to the Recycle Bin.)", true);
                if ((File.Exists(target) || Directory.Exists(target)) && !Ui.Confirm(this, $"{Path.GetFileName(target)} is already in this instance. Overwrite it?", true)) continue;
                var oldFolder = FileOps.InstallMod(p, current.ModsPath);
                added++;
                // only once the new one is in place
                try
                {
                    if (oldFolder != null) Ui.Recycle(oldFolder);
                    if (replaceOld)
                    {
                        Ui.Recycle(old!.FullPath);
                        replaced.Add(incoming!.DisplayName);
                    }
                }
                catch (Exception ex) { Ui.Error(this, $"Added {Path.GetFileName(target)}, but the old version is still in the list. Remove it there.\n\n{ex.Message}"); }
            }
            catch (Exception ex) { Ui.Error(this, $"Couldn't add {Path.GetFileName(p)}: {ex.Message}"); }
        }
        RefreshDetails(keepScroll: true);
        ReloadListCountsOnly();
        SetStatus($"Added {added} mod(s) to {current.Name}" + (replaced.Count > 0 ? $" (replaced old versions of {string.Join(", ", replaced)})" : ""));
    }

    List<ModEntry> SelectedMods() => lvMods.SelectedItems.Cast<ListViewItem>().Select(i => (ModEntry)i.Tag!).ToList();

    void RemoveMods()
    {
        if (current == null) return;
        var sel = SelectedMods();
        if (sel.Count == 0) { Ui.Info(this, "Select the mods to remove first."); return; }
        var names = string.Join("\n", sel.Take(12).Select(m => "• " + m.DisplayName)) + (sel.Count > 12 ? $"\n…and {sel.Count - 12} more" : "");
        if (!Ui.Confirm(this, $"Remove {sel.Count} mod(s) from \"{current.Name}\"?\n\n{names}\n\nThey go to the Recycle Bin. Their config files are kept.", true)) return;
        foreach (var m in sel)
        {
            try { Ui.Recycle(m.FullPath); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Ui.Error(this, $"Couldn't remove {m.FileName}: {ex.Message}"); }
        }
        RefreshDetails(keepScroll: true);
        ReloadListCountsOnly();
    }

    void CopyModsTo()
    {
        if (current == null) return;
        var sel = SelectedMods();
        if (sel.Count == 0) { Ui.Info(this, "Select the mods to copy first."); return; }
        var target = PickInstanceDialog.Ask(this, "Copy mods", $"Copy {sel.Count} mod(s) to:", OtherInstances());
        if (target == null) return;
        int n = 0;
        foreach (var m in sel)
        {
            try
            {
                FileOps.CopyInto(m.FullPath, target.ModsPath, overwrite: true);
                n++;
                if (m.ModId != null)
                {
                    var cfgFile = Path.Combine(current.ModConfigPath, m.ModId + ".json");
                    var dest = Path.Combine(target.ModConfigPath, m.ModId + ".json");
                    if (File.Exists(cfgFile) && !File.Exists(dest)) FileOps.CopyInto(cfgFile, target.ModConfigPath, overwrite: false);
                }
            }
            catch (Exception ex) { Ui.Error(this, $"Couldn't copy {m.FileName}: {ex.Message}"); }
        }
        ReloadListCountsOnly();
        SetStatus($"Copied {n} mod(s) to {target.Name}");
    }

    void CopyAllModsFrom()
    {
        if (current == null) return;
        var src = PickInstanceDialog.Ask(this, "Copy mods", "Copy every mod (and its configs) from:", OtherInstances());
        if (src == null) return;
        var target = current;
        RunBusy($"Copying mods from {src.Name}…", () =>
        {
            FileOps.CopyDirectory(src.ModsPath, target.ModsPath, overwrite: false);
            FileOps.CopyDirectory(src.ModConfigPath, target.ModConfigPath, overwrite: false);
            return true;
        }, _ =>
        {
            RefreshDetails();
            ReloadListCountsOnly();
            SetStatus($"Copied mods from {src.Name}. Files that already existed here were left as they were.");
        });
    }

    int sortColumn = -1;
    bool sortAsc = true;
    void SortMods(int column)
    {
        sortAsc = column == sortColumn ? !sortAsc : true;
        sortColumn = column;
        lvMods.ListViewItemSorter = Comparer<object>.Create((a, b) =>
        {
            var x = ((ListViewItem)a).SubItems[column].Text;
            var y = ((ListViewItem)b).SubItems[column].Text;
            var r = column is 1 or 3 ? GameVersion.Compare(x, y) : 0;
            if (r == 0) r = string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            return sortAsc ? r : -r;
        }) as System.Collections.IComparer;
        lvMods.Sort();
    }

    /// <summary>Update the Mods column on the left without re-selecting.</summary>
    void ReloadListCountsOnly()
    {
        foreach (ListViewItem item in lvInstances.Items)
        {
            var inst = (Instance)item.Tag!;
            try
            {
                var n = Directory.Exists(inst.ModsPath) ? Directory.EnumerateFileSystemEntries(inst.ModsPath).Count(p => Directory.Exists(p) || p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) : 0;
                item.SubItems[2].Text = n.ToString();
            }
            catch (Exception) { }
        }
    }

    // ================= saves =================

    List<SaveEntry> SelectedSaves() => lvSaves.SelectedItems.Cast<ListViewItem>().Select(i => (SaveEntry)i.Tag!).ToList();

    void CopySavesTo()
    {
        if (current == null) return;
        var sel = SelectedSaves();
        if (sel.Count == 0) { Ui.Info(this, "Select the worlds to copy first."); return; }
        var target = PickInstanceDialog.Ask(this, "Copy worlds", $"Copy {sel.Count} world(s) to:", OtherInstances());
        if (target == null) return;
        CopySaves(sel, target);
    }

    void ImportSaves()
    {
        if (current == null) return;
        var src = PickInstanceDialog.Ask(this, "Import worlds", "Import worlds from:", OtherInstances());
        if (src == null) return;
        var saves = SaveScanner.Scan(src.SavesPath);
        if (saves.Count == 0) { Ui.Info(this, $"\"{src.Name}\" has no worlds."); return; }
        using var d = new PickSavesDialog(saves);
        if (d.ShowDialog(this) != DialogResult.OK || d.Selected.Count == 0) return;
        CopySaves(d.Selected, current);
    }

    public void CopySaves(List<SaveEntry> saves, Instance target)
    {
        if (!Ui.ConfirmWorldCopy(this)) return;
        var clashes = saves.Where(s => File.Exists(Path.Combine(target.SavesPath, s.FileName))).ToList();
        if (clashes.Count > 0 && !Ui.Confirm(this, $"{string.Join(", ", clashes.Select(c => c.Name))} already exist(s) in \"{target.Name}\". Overwrite?\n\n(No = skip those.)"))
            saves = saves.Except(clashes).ToList();
        if (saves.Count == 0) return;
        RunBusy($"Copying {saves.Count} world(s) to {target.Name}…", () => WorldCopy.CopyAll(saves.Select(s => s.FullPath), target.SavesPath), r =>
        {
            var problems = new List<string>();
            foreach (var old in r.Replaced)
            {
                try { Ui.RecycleFile(old); }
                catch (Exception) { problems.Add($"The old version couldn't go to the Recycle Bin. It's still there as {Path.GetFileName(old)}."); }
            }
            foreach (var f in r.Failed) problems.Add($"Not copied, nothing was changed: {f}");
            RefreshDetails(keepScroll: true);
            SetStatus($"Copied {r.Copied} world(s) to {target.Name}. Worlds made with mods need the same mods in that instance.");
            if (problems.Count > 0) Ui.Error(this, string.Join("\n\n", problems));
        });
    }

    void DeleteSaves()
    {
        if (current == null) return;
        var sel = SelectedSaves();
        if (sel.Count == 0) { Ui.Info(this, "Select the worlds to delete first."); return; }
        if (!Ui.Confirm(this, $"Delete {string.Join(", ", sel.Select(s => s.Name))} from \"{current.Name}\"?\n\nThey go to the Recycle Bin.")) return;
        foreach (var s in sel)
        {
            try { Ui.RecycleFile(s.FullPath); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Ui.Error(this, $"Couldn't delete {s.Name}: {ex.Message}"); }
        }
        RefreshDetails(keepScroll: true);
    }
}

sealed class PickSavesDialog : DialogBase
{
    readonly CheckedListBox list;
    readonly List<SaveEntry> saves;
    public List<SaveEntry> Selected => list.CheckedIndices.Cast<int>().Select(i => saves[i]).ToList();

    public PickSavesDialog(List<SaveEntry> saves) : base("Pick worlds", 420)
    {
        this.saves = saves;
        AddLabel("Worlds to import:");
        list = AddRow(new CheckedListBox { Height = 220, CheckOnClick = true });
        foreach (var s in saves)
            list.Items.Add($"{s.Name}   ({(s.Name != s.FileStem ? s.FileName + ", " : "")}{FileOps.FormatSize(s.Size)}, {s.Modified:g})");
    }
}
