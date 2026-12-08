using VSLauncher.Core;

namespace VSInstanceLauncher;

/// <summary>Base for the small fixed dialogs: a vertical stack of rows plus OK/Cancel.</summary>
class DialogBase : Form
{
    protected readonly TableLayoutPanel Body;
    protected readonly Button OkButton;
    protected readonly Button CancelBtn;

    public DialogBase(string title, int width = 520)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var outer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2 };
        Body = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Width = width, MinimumSize = new Size(width, 0), Dock = DockStyle.Fill };
        Body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outer.Controls.Add(Body, 0, 0);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        CancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        OkButton = new Button { Text = "OK", Width = 90, Height = 30 };
        OkButton.Click += (_, _) => { if (ValidateAndApply()) { DialogResult = DialogResult.OK; Close(); } };
        buttons.Controls.Add(CancelBtn);
        buttons.Controls.Add(OkButton);
        outer.Controls.Add(buttons, 0, 1);
        Controls.Add(outer);
        AcceptButton = OkButton;
        CancelButton = CancelBtn;
    }

    protected virtual bool ValidateAndApply() => true;

    protected Label AddLabel(string text, bool bold = false)
    {
        var l = new Label { Text = text, AutoSize = true, Margin = new Padding(0, 8, 0, 2), MaximumSize = new Size(Body.MinimumSize.Width, 0) };
        if (bold) l.Font = new Font(Font, FontStyle.Bold);
        Body.Controls.Add(l);
        return l;
    }

    protected T AddRow<T>(T c) where T : Control
    {
        c.Margin = new Padding(0, 0, 0, 2);
        if (c is not CheckBox and not FlowLayoutPanel) c.Dock = DockStyle.Fill;
        Body.Controls.Add(c);
        return c;
    }

    /// <summary>Text box + Browse button for a folder.</summary>
    protected TextBox AddFolderRow(string initial, string browseDescription)
    {
        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var tb = new TextBox { Text = initial, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 6, 0) };
        var browse = new Button { Text = "Browse…", AutoSize = true, Height = 28 };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = browseDescription, UseDescriptionForTitle = true };
            if (Directory.Exists(tb.Text)) d.InitialDirectory = tb.Text;
            if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.SelectedPath;
        };
        row.Controls.Add(tb, 0, 0);
        row.Controls.Add(browse, 1, 0);
        Body.Controls.Add(row);
        return tb;
    }
}

/// <summary>Ask for one line of text.</summary>
sealed class PromptDialog : DialogBase
{
    readonly TextBox box;
    readonly Func<string, string?>? validate;
    public string Value => box.Text.Trim();

    public PromptDialog(string title, string label, string initial, Func<string, string?>? validate = null) : base(title, 400)
    {
        this.validate = validate;
        AddLabel(label);
        box = AddRow(new TextBox { Text = initial });
        Shown += (_, _) => { box.Focus(); box.SelectAll(); };
    }

    protected override bool ValidateAndApply()
    {
        var err = validate?.Invoke(Value);
        if (err != null) { Ui.Error(this, err); return false; }
        return true;
    }

    public static string? Ask(IWin32Window owner, string title, string label, string initial, Func<string, string?>? validate = null)
    {
        using var d = new PromptDialog(title, label, initial, validate);
        return d.ShowDialog(owner) == DialogResult.OK ? d.Value : null;
    }
}

/// <summary>Pick one instance from a list.</summary>
sealed class PickInstanceDialog : DialogBase
{
    readonly ComboBox combo;
    readonly List<Instance> items;
    public Instance? Selected => combo.SelectedIndex >= 0 ? items[combo.SelectedIndex] : null;

    public PickInstanceDialog(string title, string label, List<Instance> items) : base(title, 400)
    {
        this.items = items;
        AddLabel(label);
        combo = AddRow(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
        foreach (var i in items) combo.Items.Add(i.Name);
        if (items.Count > 0) combo.SelectedIndex = 0;
    }

    public static Instance? Ask(IWin32Window owner, string title, string label, List<Instance> items)
    {
        if (items.Count == 0) { Ui.Info(owner, "There's no other instance to pick. Make one with New first."); return null; }
        using var d = new PickInstanceDialog(title, label, items);
        return d.ShowDialog(owner) == DialogResult.OK ? d.Selected : null;
    }
}

/// <summary>Game folder chooser: launcher default, a kept copy, or any folder.</summary>
sealed class GameFolderChooser : TableLayoutPanel
{
    readonly ComboBox combo;
    readonly Label versionLabel;
    readonly InstanceStore store;
    readonly List<string?> values = [];

    public GameFolderChooser(InstanceStore store, string? current)
    {
        this.store = store;
        ColumnCount = 2;
        AutoSize = true;
        Dock = DockStyle.Fill;
        Margin = new Padding(0);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 6, 0) };
        var browse = new Button { Text = "Browse…", AutoSize = true, Height = 28 };
        versionLabel = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 0) };
        Controls.Add(combo, 0, 0);
        Controls.Add(browse, 1, 0);
        Controls.Add(versionLabel, 0, 1);
        SetColumnSpan(versionLabel, 2);

        Add(null, $"Default game folder ({Describe(store.Config.GamePath)})");
        foreach (var (version, path) in store.KeptGames()) Add(path, $"Kept copy: Vintage Story {version}");
        if (!string.IsNullOrWhiteSpace(current) && !values.Any(v => v != null && FileOps.SamePath(v, current)))
            Add(current, $"{current} ({Describe(current)})");
        var idx = string.IsNullOrWhiteSpace(current) ? 0 : values.FindIndex(v => v != null && FileOps.SamePath(v, current!));
        combo.SelectedIndex = Math.Max(0, idx);
        combo.SelectedIndexChanged += (_, _) => UpdateLabel();
        UpdateLabel();

        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Pick a Vintage Story install folder (the one with Vintagestory.exe)", UseDescriptionForTitle = true };
            IWin32Window owner = (IWin32Window?)FindForm() ?? this;
            if (d.ShowDialog(owner) != DialogResult.OK) return;
            if (!GameInstall.IsValid(d.SelectedPath)) { Ui.Error(owner, "That folder has no Vintagestory.exe."); return; }
            var existing = values.FindIndex(v => v != null && FileOps.SamePath(v, d.SelectedPath));
            if (existing < 0) { Add(d.SelectedPath, $"{d.SelectedPath} ({Describe(d.SelectedPath)})"); existing = values.Count - 1; }
            combo.SelectedIndex = existing;
        };
    }

    static string Describe(string path) =>
        GameInstall.IsValid(path) ? "Vintage Story " + (GameInstall.Version(path) ?? "?") : "not found";

    void Add(string? value, string text)
    {
        values.Add(value);
        combo.Items.Add(text);
    }

    void UpdateLabel()
    {
        var path = Value ?? store.Config.GamePath;
        versionLabel.Text = GameInstall.IsValid(path) ? path : "Vintagestory.exe isn't in " + path;
        versionLabel.ForeColor = GameInstall.IsValid(path) ? SystemColors.GrayText : Color.Firebrick;
    }

    /// <summary>Null = use the launcher default.</summary>
    public string? Value => combo.SelectedIndex >= 0 ? values[combo.SelectedIndex] : null;
}

sealed class NewInstanceDialog : DialogBase
{
    readonly InstanceStore store;
    readonly TextBox name;
    readonly ComboBox source;
    readonly CheckBox settings, mods, saves;
    readonly GameFolderChooser game;
    readonly List<Instance> sources;
    public Instance? CreatedInstance { get; private set; }

    public NewInstanceDialog(InstanceStore store, Instance? preselectSource) : base("New instance")
    {
        this.store = store;
        sources = store.List();
        AddLabel("Name", bold: true);
        name = AddRow(new TextBox { Text = SuggestName() });

        AddLabel("Start from", bold: true);
        source = AddRow(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
        source.Items.Add("Nothing (a fresh, empty instance)");
        foreach (var s in sources) source.Items.Add(s.IsNormal ? "My normal game (VintagestoryData)" : s.Name);
        var pre = preselectSource == null ? 1 : sources.FindIndex(s => s.Folder == preselectSource.Folder) + 1;
        source.SelectedIndex = Math.Max(1, pre);

        settings = AddRow(new CheckBox { Text = "Settings, controls and login (so you don't have to log in again)", Checked = true, AutoSize = true });
        mods = AddRow(new CheckBox { Text = "Mods and mod configs", AutoSize = true });
        saves = AddRow(new CheckBox { Text = "Worlds (saves and maps)", AutoSize = true });
        source.SelectedIndexChanged += (_, _) => UpdateChecks();
        UpdateChecks();

        AddLabel("Game version", bold: true);
        game = AddRow(new GameFolderChooser(store, preselectSource is { IsNormal: false } ? preselectSource.Meta.GamePath : null));
        AddLabel("Each instance has its own Mods, Saves, ModConfig, settings and logs. Nothing is shared unless you copy it.").ForeColor = SystemColors.GrayText;
        OkButton.Text = "Create";
        Shown += (_, _) => { name.Focus(); name.SelectAll(); };
    }

    string SuggestName()
    {
        for (int n = 1; ; n++)
        {
            var s = n == 1 ? "My modpack" : $"My modpack {n}";
            if (store.ValidateName(s) == null) return s;
        }
    }

    void UpdateChecks()
    {
        var enabled = source.SelectedIndex > 0;
        settings.Enabled = mods.Enabled = saves.Enabled = enabled;
    }

    protected override bool ValidateAndApply()
    {
        var err = store.ValidateName(name.Text);
        if (err != null) { Ui.Error(this, err); return false; }
        try
        {
            UseWaitCursor = true;
            CreatedInstance = store.Create(new CreateOptions
            {
                Name = name.Text.Trim(),
                Source = source.SelectedIndex > 0 ? sources[source.SelectedIndex - 1] : null,
                CopySettings = settings.Checked,
                CopyMods = mods.Checked,
                CopySaves = saves.Checked,
                GamePath = game.Value,
            });
            return true;
        }
        catch (Exception ex)
        {
            Ui.Error(this, "Couldn't create the instance:\n\n" + ex.Message);
            return false;
        }
        finally { UseWaitCursor = false; }
    }
}

sealed class InstanceOptionsDialog : DialogBase
{
    readonly Instance inst;
    readonly GameFolderChooser game;
    readonly TextBox args;

    public InstanceOptionsDialog(InstanceStore store, Instance inst) : base("Options: " + inst.Name)
    {
        this.inst = inst;
        AddLabel("Game version", bold: true);
        game = AddRow(new GameFolderChooser(store, inst.Meta.GamePath));
        AddLabel("Extra game arguments (advanced, optional)", bold: true);
        args = AddRow(new TextBox { Text = inst.Meta.ExtraArgs ?? "", PlaceholderText = "e.g. --tracelog" });
        AddLabel("Data folder", bold: true);
        AddRow(new TextBox { Text = inst.DataPath, ReadOnly = true });
    }

    protected override bool ValidateAndApply()
    {
        inst.Meta.GamePath = game.Value;
        inst.Meta.ExtraArgs = string.IsNullOrWhiteSpace(args.Text) ? null : args.Text.Trim();
        try { inst.SaveMeta(); return true; }
        catch (Exception ex) { Ui.Error(this, "Couldn't save: " + ex.Message); return false; }
    }
}

sealed class SettingsDialog : DialogBase
{
    readonly LauncherConfig cfg;
    readonly TextBox gamePath, instancesRoot, normalData;
    readonly CheckBox closeOnLaunch;

    public SettingsDialog(LauncherConfig cfg) : base("Launcher settings", 560)
    {
        this.cfg = cfg;
        AddLabel("Default game folder (has Vintagestory.exe)", bold: true);
        gamePath = AddFolderRow(cfg.GamePath, "Pick your Vintage Story install folder");
        AddLabel("Instances folder (one sub-folder per instance)", bold: true);
        instancesRoot = AddFolderRow(cfg.InstancesRoot, "Pick where instances are kept");
        AddLabel("Changing this doesn't move existing instances; move the folders yourself if you want them in the new place.").ForeColor = SystemColors.GrayText;
        AddLabel("Normal game data folder", bold: true);
        normalData = AddFolderRow(cfg.NormalDataPath, "Pick your VintagestoryData folder");
        closeOnLaunch = AddRow(new CheckBox { Text = "Close the launcher after starting the game", Checked = cfg.CloseOnLaunch, AutoSize = true, Margin = new Padding(0, 10, 0, 0) });
    }

    protected override bool ValidateAndApply()
    {
        if (!GameInstall.IsValid(gamePath.Text) &&
            !Ui.Confirm(this, "There's no Vintagestory.exe in that game folder. Save anyway?")) return false;
        cfg.GamePath = gamePath.Text.Trim();
        cfg.InstancesRoot = instancesRoot.Text.Trim();
        cfg.NormalDataPath = normalData.Text.Trim();
        cfg.CloseOnLaunch = closeOnLaunch.Checked;
        cfg.FillDefaults();
        try { cfg.Save(); return true; }
        catch (Exception ex) { Ui.Error(this, "Couldn't save settings: " + ex.Message); return false; }
    }
}
