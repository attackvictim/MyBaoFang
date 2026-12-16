namespace BootCustomizer;

sealed partial class MainForm
{
    sealed class Choice
    {
        public int Value;
        public string Text;
        public override string ToString() => Text;
    }

    readonly Dictionary<SettingField, Control> settingControls = new();
    readonly Button writeSettings = new() { Text = "Write changes to radio", AutoSize = true, Enabled = false };
    readonly Label settingsInfo = new() { AutoSize = true, Padding = new Padding(10, 6, 0, 0), Text = "Read the radio's settings first." };
    byte[] loadedSettings;

    TabPage BuildSettingsTab()
    {
        var page = new TabPage("Settings") { Padding = new Padding(8) };
        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(4) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        string group = null;
        foreach (var f in RadioSettings.Fields)
        {
            if (f.Group != group)
            {
                group = f.Group;
                var heading = new Label
                {
                    Text = group, AutoSize = true, Font = new Font(Font, FontStyle.Bold),
                    Padding = new Padding(0, grid.RowCount == 0 ? 0 : 10, 0, 2),
                };
                grid.Controls.Add(heading, 0, grid.RowCount);
                grid.SetColumnSpan(heading, 2);
                grid.RowCount++;
            }
            grid.Controls.Add(new Label { Text = $"{f.Name}  ({f.RadioLabel})", AutoSize = true, Padding = new Padding(0, 5, 12, 0) }, 0, grid.RowCount);
            Control c;
            if (f.IsBool)
                c = new CheckBox { Text = "On", AutoSize = true, Enabled = false };
            else
            {
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Enabled = false };
                foreach (var (v, t) in f.Choices) combo.Items.Add(new Choice { Value = v, Text = t });
                c = combo;
            }
            if (c is CheckBox cb) cb.CheckedChanged += (_, _) => UpdateSettingsButtons();
            if (c is ComboBox cbx) cbx.SelectedIndexChanged += (_, _) => UpdateSettingsButtons();
            settingControls[f] = c;
            grid.Controls.Add(c, 1, grid.RowCount);
            grid.RowCount++;
        }

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(grid);

        writeSettings.Click += async (_, _) => await WriteSettingsAsync();
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false };
        row.Controls.AddRange(new Control[] { RadioAction("Read settings from radio", ReadSettingsAsync), writeSettings, settingsInfo });

        page.Controls.Add(scroll);
        page.Controls.Add(row);
        return page;
    }

    int ShownValue(SettingField f) => settingControls[f] switch
    {
        CheckBox cb => cb.Checked ? 1 : 0,
        ComboBox combo => ((Choice)combo.SelectedItem)?.Value ?? -1,
        _ => -1,
    };

    static int StoredValue(SettingField f, byte[] settings) => f.IsBool ? (settings[f.Offset] != 0 ? 1 : 0) : settings[f.Offset];

    List<(SettingField Field, int From, int To)> PendingSettingChanges()
    {
        var changes = new List<(SettingField, int, int)>();
        if (loadedSettings == null) return changes;
        foreach (var f in RadioSettings.Fields)
        {
            if (f.ReadOnly) continue;
            int from = StoredValue(f, loadedSettings), to = ShownValue(f);
            if (to >= 0 && to != from) changes.Add((f, from, to));
        }
        return changes;
    }

    static string Describe(SettingField f, int v) =>
        f.IsBool ? (v != 0 ? "on" : "off") : f.Choices.FirstOrDefault(c => c.Value == v).Text ?? v.ToString();

    void UpdateSettingsButtons()
    {
        int n = PendingSettingChanges().Count;
        writeSettings.Enabled = !busy && loadedSettings != null && n > 0;
        if (loadedSettings != null)
            settingsInfo.Text = n == 0 ? "No changes." : $"{n} change{(n == 1 ? "" : "s")} not written yet.";
    }

    void ShowSettings(byte[] settings)
    {
        loadedSettings = (byte[])settings.Clone();
        foreach (var (f, c) in settingControls)
        {
            int v = StoredValue(f, settings);
            if (c is CheckBox cb) cb.Checked = v != 0;
            else if (c is ComboBox combo)
            {
                var match = combo.Items.Cast<Choice>().FirstOrDefault(x => x.Value == v);
                if (match == null)
                    combo.Items.Add(match = new Choice { Value = v, Text = $"Other ({v})" });
                combo.SelectedItem = match;
            }
            c.Enabled = !f.ReadOnly;
        }
        UpdateSettingsButtons();
    }

    async Task ReadSettingsAsync()
    {
        byte[] settings = null;
        if (await RunOnRadio("Reading settings", (cps, port, bar) => settings = cps.ReadSettings()))
        {
            ShowSettings(settings);
            Log("Settings read from the radio. Change what you like, then press \"Write changes to radio\".");
        }
    }

    async Task WriteSettingsAsync()
    {
        var changes = PendingSettingChanges();
        if (changes.Count == 0) return;
        var list = string.Join("\n", changes.Select(c => $"  {c.Field.Name}: {Describe(c.Field, c.From)} → {Describe(c.Field, c.To)}"));
        if (MessageBox.Show(this, $"Write these changes to the radio on {portBox.SelectedItem}?\n\n{list}\n\n" +
                                  "The radio's current settings are backed up first.",
                            "Write settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        byte[] written = null;
        bool ok = await RunOnRadio("Writing settings", (cps, port, bar) =>
        {
            // Apply only the changed fields, onto what the radio holds right now.
            var before = cps.ReadSettings();
            var backup = BackupPath(port);
            File.WriteAllBytes(backup, before);
            Log($"Settings backed up to backups\\{Path.GetFileName(backup)}.");
            var after = (byte[])before.Clone();
            foreach (var (f, _, to) in changes) after[f.Offset] = (byte)to;
            cps.WriteSettingsVerified(before, after);
            written = after;
            foreach (var (f, from, to) in changes) Log($"  {f.Name}: {Describe(f, from)} → {Describe(f, to)}");
            Log("Settings written and read back: they match.");
        });
        if (ok) ShowSettings(written);
    }
}
