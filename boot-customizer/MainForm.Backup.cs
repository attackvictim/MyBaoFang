namespace BootCustomizer;

sealed partial class MainForm
{
    TabPage BuildBackupTab()
    {
        var page = new TabPage("Backup && restore") { Padding = new Padding(12) };
        var text = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(700, 0),
            Text = "A backup holds the whole setup: all 1000 channels, the VFO, every setting (including the boot " +
                   "tune, Band scan modes and TXINH), DTMF contacts, FM presets, the boot picture and the add-on " +
                   "apps, in one .uv5rm file (a ZIP you can open). Reading a whole radio takes under a minute.\n\n" +
                   "\"Copy one radio to another\" reads the first radio, then asks you to plug in the second and " +
                   "gives it the exact same setup. Before anything is written, the second radio's current contents " +
                   "are saved to the \"backups\" folder automatically.\n\n" +
                   "Each radio keeps its own factory calibration (power, squelch and battery readings are tuned per " +
                   "radio) and its TEXT message history. Every backup also saves the radio's calibration for " +
                   "safekeeping (calibration.bin); it is never written to any radio. The radio offers no way to copy its own DTMF ID or which " +
                   "channel was last selected.",
        };
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 12, 0, 0) };
        row.Controls.Add(RadioAction("Copy one radio to another…", CloneAsync));
        row.Controls.Add(RadioAction("Back up radio to file…", BackupAsync));
        row.Controls.Add(RadioAction("Restore backup to radio…", RestoreAsync));
        page.Controls.Add(row);
        page.Controls.Add(text);
        return page;
    }

    async Task BackupAsync()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "UV-5RM backup (*.uv5rm)|*.uv5rm",
            FileName = $"radio_backup_{DateTime.Now:yyyyMMdd_HHmm}.uv5rm",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RadioBackup backup = null;
        if (await RunOnRadio("Backing up the radio", (cps, port, bar) => backup = RadioBackup.Read(cps, bar, 0, 100)))
        {
            backup.Save(dlg.FileName);
            Log($"Backup saved: {Path.GetFileName(dlg.FileName)} ({backup.UsedChannels} channels in use).");
        }
    }

    async Task CloneAsync()
    {
        if (MessageBox.Show(this,
                "Step 1 of 2: connect the radio to copy FROM.\n\nTurn it on at its main screen, plug in the cable, then click OK.",
                "Copy one radio to another", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return;
        RadioBackup source = null;
        if (!await RunOnRadio("Reading the first radio", (cps, port, bar) => source = RadioBackup.Read(cps, bar, 0, 100)))
            return;
        var sourcePath = Path.Combine(BackupDir(), $"copy_source_{DateTime.Now:yyyyMMdd_HHmmss}.uv5rm");
        source.Save(sourcePath);
        Log($"First radio read ({source.UsedChannels} channels, apps: {string.Join(", ", source.Apps.Where(a => a != null).Select(RadioBackup.AppName))}). " +
            $"Saved as backups\\{Path.GetFileName(sourcePath)}.");

        if (MessageBox.Show(this,
                "Step 2 of 2: connect the radio to copy TO.\n\nUnplug the first radio, plug the cable into the second one, " +
                "turn it on at its main screen, then click OK.\n\nEverything on the second radio will be replaced with the " +
                "first radio's setup (its own calibration is kept). Its current contents are backed up first.",
                "Copy one radio to another", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
        {
            Log("Copy cancelled before writing anything. The first radio's backup is kept.");
            return;
        }
        await RestoreWithSafetyBackup(source, AllParts(source));
    }

    static RestoreParts AllParts(RadioBackup b) =>
        RestoreParts.Channels | RestoreParts.Settings | RestoreParts.Vfo | RestoreParts.Contacts |
        RestoreParts.FmPresets | RestoreParts.Picture | (b.Apps != null ? RestoreParts.Apps : RestoreParts.None);

    async Task RestoreWithSafetyBackup(RadioBackup backup, RestoreParts parts)
    {
        await RunOnRadio("Writing the setup", (cps, port, bar) =>
        {
            Log("Saving this radio's current contents first…");
            var safety = RadioBackup.Read(cps, bar, 0, 100);
            var safetyPath = Path.Combine(BackupDir(), $"before_restore_{port}_{DateTime.Now:yyyyMMdd_HHmmss}.uv5rm");
            safety.Save(safetyPath);
            Log($"Saved to backups\\{Path.GetFileName(safetyPath)}.");
            backup.Restore(cps, parts, bar, Log);
        });
    }

    async Task RestoreAsync()
    {
        using var open = new OpenFileDialog { Filter = "UV-5RM backup (*.uv5rm)|*.uv5rm" };
        if (open.ShowDialog(this) != DialogResult.OK) return;
        RadioBackup backup;
        try { backup = RadioBackup.Load(open.FileName); }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            MessageBox.Show(this, ex.Message, "Not a usable backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var parts = AskRestoreParts(backup, Path.GetFileName(open.FileName));
        if (parts == RestoreParts.None) return;
        string appWarning = parts.HasFlag(RestoreParts.Apps)
            ? "\n\nThis backup contains native add-on apps. Restore apps only from a backup you made or a source you trust."
            : "";
        if (MessageBox.Show(this,
                $"Overwrite the chosen parts on the radio connected to {portBox.SelectedItem}?\n\n" +
                "Its current contents are backed up first. Don't unplug the cable or turn the radio off until it's done." +
                appWarning,
                "Restore backup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        await RestoreWithSafetyBackup(backup, parts);
    }

    RestoreParts AskRestoreParts(RadioBackup backup, string fileName)
    {
        using var dlg = new Form
        {
            Text = "Restore backup", ClientSize = new Size(420, 360), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, Font = Font,
        };
        var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(12) };
        list.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(390, 0),
            Text = $"{fileName}\n{backup.Info}\n{backup.UsedChannels} channels in use.\n\nWhat should be written to the radio?",
        });
        var boxes = new (CheckBox Box, RestoreParts Part)[]
        {
            (new CheckBox { Text = $"Channels (all 1000 slots, {backup.UsedChannels} in use)", Checked = true, AutoSize = true }, RestoreParts.Channels),
            (new CheckBox { Text = "Settings (keeps this radio's battery calibration)", Checked = true, AutoSize = true }, RestoreParts.Settings),
            (new CheckBox { Text = "VFO frequencies", Checked = true, AutoSize = true }, RestoreParts.Vfo),
            (new CheckBox { Text = "DTMF contacts", Checked = true, AutoSize = true }, RestoreParts.Contacts),
            (new CheckBox { Text = "FM radio presets", Checked = true, AutoSize = true }, RestoreParts.FmPresets),
            (new CheckBox { Text = "Boot picture", Checked = true, AutoSize = true }, RestoreParts.Picture),
            (backup.Apps == null
                ? new CheckBox { Text = "Add-on apps (not in this older backup)", Checked = false, Enabled = false, AutoSize = true }
                : new CheckBox
                {
                    Text = "Add-on apps: " + string.Join(", ", backup.Apps.Where(a => a != null).Select(RadioBackup.AppName)),
                    Checked = true, AutoSize = true, MaximumSize = new Size(390, 0),
                }, RestoreParts.Apps),
        };
        foreach (var (box, _) in boxes) list.Controls.Add(box);
        var ok = new Button { Text = "Next", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        dlg.Controls.Add(list);
        dlg.Controls.Add(buttons);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        if (dlg.ShowDialog(this) != DialogResult.OK) return RestoreParts.None;
        return boxes.Where(b => b.Box.Checked).Aggregate(RestoreParts.None, (acc, b) => acc | b.Part);
    }
}
