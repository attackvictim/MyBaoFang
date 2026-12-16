using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO.Ports;
using System.Media;

namespace BootCustomizer;

sealed partial class MainForm : Form
{
    readonly ComboBox portBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    readonly ProgressBar progress = new() { Dock = DockStyle.Bottom, Height = 14 };
    readonly List<Control> radioButtons = new();

    // picture tab
    readonly PictureBox preview = new() { Width = 320, Height = 256, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.Black };
    readonly RadioButton fitWhole = new() { Text = "Fit whole picture (black bars)", Checked = true, AutoSize = true };
    readonly RadioButton fitFill = new() { Text = "Fill the screen (crop edges)", AutoSize = true };
    readonly RadioButton fitStretch = new() { Text = "Stretch to fill", AutoSize = true };
    readonly CheckBox showLogo = new() { Text = "Show this picture at power-on", Checked = true, AutoSize = true };
    readonly Label imageInfo = new() { AutoSize = true, MaximumSize = new Size(300, 0), Text = "No picture loaded." };
    readonly Button uploadImage = new() { Text = "Upload picture to radio", AutoSize = true, Enabled = false };
    readonly Button savePicture = new() { Text = "Save picture…", AutoSize = true, Enabled = false };

    // tune tab
    readonly ComboBox presetBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
    readonly TextBox tuneText = new()
    {
        Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Dock = DockStyle.Fill,
        Font = new Font(FontFamily.GenericMonospace, 10f),
    };
    readonly Label tuneInfo = new() { AutoSize = true };
    readonly CheckBox playTune = new() { Text = "Play the tune at power-on", Checked = true, AutoSize = true };
    readonly Button uploadTune = new() { Text = "Upload tune to radio", AutoSize = true };

    Bitmap source;
    byte[] logoBytes;
    Tune tune;
    SoundPlayer player;
    bool busy;

    public MainForm()
    {
        Text = "UV-5RM Boot Customizer";
        ClientSize = new Size(780, 660);
        MinimumSize = new Size(760, 620);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6), WrapContents = false };
        var refresh = new Button { Text = "Refresh", AutoSize = true };
        refresh.Click += (_, _) => RefreshPorts();
        top.Controls.Add(new Label { Text = "Radio port:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        top.Controls.Add(portBox);
        top.Controls.Add(refresh);
        top.Controls.Add(new Label
        {
            Text = "Radio ON at its main screen (not flash mode).",
            AutoSize = true, Padding = new Padding(8, 6, 0, 0), ForeColor = Color.DimGray,
        });

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildImageTab());
        tabs.TabPages.Add(BuildTuneTab());
        tabs.TabPages.Add(BuildSettingsTab());
        tabs.TabPages.Add(BuildBackupTab());

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 150, Padding = new Padding(6) };
        bottom.Controls.Add(log);
        bottom.Controls.Add(progress);

        Controls.Add(tabs);
        Controls.Add(bottom);
        Controls.Add(top);

        RefreshPorts();
        foreach (var p in Tune.Presets) presetBox.Items.Add(p.Name);
        presetBox.SelectedIndex = 0;
        Log("Ready. Back-ups of the radio's settings go in the \"backups\" folder next to this program.");
    }

    /// <summary>A button that talks to the radio, so it's greyed out while another operation runs.</summary>
    Button RadioAction(string text, Func<Task> onClick)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += async (_, _) => await onClick();
        radioButtons.Add(b);
        return b;
    }

    TabPage BuildImageTab()
    {
        var page = new TabPage("Boot picture") { Padding = new Padding(8) };
        var open = new Button { Text = "Open picture…", AutoSize = true };
        open.Click += (_, _) => OpenPicture();
        savePicture.Click += (_, _) => SavePicture();
        foreach (var rb in new[] { fitWhole, fitFill, fitStretch })
            rb.CheckedChanged += (_, _) => { if (rb.Checked) RenderImage(); };
        uploadImage.Click += async (_, _) => await UploadImageAsync();

        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(12, 0, 0, 0) };
        side.Controls.AddRange(new Control[]
        {
            open, RadioAction("Read picture from radio", ReadPictureAsync), savePicture, Spacer(),
            new Label { Text = "How to place it on the 160 x 128 screen:", AutoSize = true },
            fitWhole, fitFill, fitStretch, Spacer(), showLogo, Spacer(), uploadImage, Spacer(), imageInfo,
        });

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        left.Controls.Add(preview);
        left.Controls.Add(new Label { Text = "Preview at 2x, in the radio's own colours.", AutoSize = true, ForeColor = Color.DimGray });
        layout.Controls.Add(left, 0, 0);
        layout.Controls.Add(side, 1, 0);
        page.Controls.Add(layout);
        return page;
    }

    TabPage BuildTuneTab()
    {
        var page = new TabPage("Boot tune") { Padding = new Padding(8) };
        var load = new Button { Text = "Load preset", AutoSize = true };
        load.Click += (_, _) => SetTuneText(Tune.Presets[presetBox.SelectedIndex].Text);
        var ringtone = new Button { Text = "Import ringtone (RTTTL)…", AutoSize = true };
        ringtone.Click += (_, _) => ImportRingtone();
        var openTune = new Button { Text = "Open tune…", AutoSize = true };
        openTune.Click += (_, _) => OpenTune();
        var saveTune = new Button { Text = "Save tune…", AutoSize = true };
        saveTune.Click += (_, _) => SaveTune();
        var play = new Button { Text = "▶ Play on PC", AutoSize = true };
        play.Click += (_, _) => PlayOnPc();
        uploadTune.Click += async (_, _) => await UploadTuneAsync();
        tuneText.TextChanged += (_, _) => ParseTune();
        // Don't arrive with everything selected, where one keypress would replace the tune.
        tuneText.GotFocus += (_, _) => BeginInvoke(() => tuneText.Select(tuneText.TextLength, 0));

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        row1.Controls.AddRange(new Control[] { new Label { Text = "Preset:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, presetBox, load, ringtone });
        var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        row2.Controls.AddRange(new Control[] { openTune, saveTune, RadioAction("Read tune from radio", ReadTuneAsync) });

        var help = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(0, 4, 0, 4),
            Text = "Notes: letter + optional # or b + octave, e.g. E5, F#4, Bb5 (range A2 to F6). " +
                   "R is a rest.\nAdd :length in 30 ms steps (default 4 = 120 ms), e.g. G5:8. Up to 48 steps. " +
                   "Lines starting with // are comments.",
        };

        var row3 = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false };
        row3.Controls.AddRange(new Control[] { play, uploadTune, playTune, tuneInfo });
        tuneInfo.Padding = new Padding(10, 6, 0, 0);

        page.Controls.Add(tuneText);
        page.Controls.Add(help);
        page.Controls.Add(row2);
        page.Controls.Add(row1);
        page.Controls.Add(row3);

        SetTuneText(Tune.Presets[0].Text);
        return page;
    }

    static Control Spacer() => new Panel { Height = 8, Width = 1 };

    void RefreshPorts()
    {
        var current = portBox.SelectedItem as string;
        portBox.Items.Clear();
        foreach (var p in SerialPort.GetPortNames().Distinct().OrderBy(p => p.Length).ThenBy(p => p))
            portBox.Items.Add(p);
        if (current != null && portBox.Items.Contains(current)) portBox.SelectedItem = current;
        else if (portBox.Items.Count > 0) portBox.SelectedIndex = portBox.Items.Count - 1;
    }

    void Log(string line)
    {
        if (InvokeRequired) { BeginInvoke(() => Log(line)); return; }
        log.AppendText($"{DateTime.Now:HH:mm:ss}  {line}{Environment.NewLine}");
    }

    // ---------- picture ----------

    void OpenPicture()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Radio logo (*.rgb565)|*.rgb565|All files|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SetSource(BootImage.Load(dlg.FileName), Path.GetFileName(dlg.FileName));
            Log($"Loaded {Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't open the picture", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void SetSource(Bitmap bitmap, string name)
    {
        source?.Dispose();
        source = bitmap;
        imageInfo.Text = $"{name}\n{source.Width} x {source.Height} pixels";
        RenderImage();
        uploadImage.Enabled = !busy;
        savePicture.Enabled = true;
    }

    void RenderImage()
    {
        if (source == null) return;
        var mode = fitFill.Checked ? FitMode.Fill : fitStretch.Checked ? FitMode.Stretch : FitMode.Fit;
        using var screen = BootImage.Compose(source, mode);
        logoBytes = BootImage.ToRgb565(screen);
        using var radioColours = BootImage.FromRgb565(logoBytes);
        var big = new Bitmap(BootImage.Width * 2, BootImage.Height * 2);
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(radioColours, 0, 0, big.Width, big.Height);
        }
        preview.Image?.Dispose();
        preview.Image = big;
    }

    void SavePicture()
    {
        if (logoBytes == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG picture (*.png)|*.png|Radio logo (*.rgb565)|*.rgb565",
            FileName = "boot_picture",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (dlg.FileName.EndsWith(".rgb565", StringComparison.OrdinalIgnoreCase))
            File.WriteAllBytes(dlg.FileName, logoBytes);
        else
        {
            using var bmp = BootImage.FromRgb565(logoBytes);
            bmp.Save(dlg.FileName, ImageFormat.Png);
        }
        Log($"Saved the picture as {Path.GetFileName(dlg.FileName)}.");
    }

    async Task ReadPictureAsync()
    {
        byte[] got = null;
        if (await RunOnRadio("Reading the picture", (cps, port, bar) => got = cps.ReadPicture(bar)))
        {
            SetSource(BootImage.FromRgb565(got), $"Picture read from {portBox.SelectedItem}");
            Log("Picture read from the radio. Use \"Save picture…\" to keep a copy.");
        }
    }

    // ---------- tune ----------

    void SetTuneText(string text) => tuneText.Text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);

    void ParseTune()
    {
        try
        {
            tune = Tune.Parse(tuneText.Text);
            tuneInfo.ForeColor = Color.DarkGreen;
            tuneInfo.Text = $"{tune.Steps.Count} of {Tune.MaxSteps} steps, {tune.TotalMs / 1000.0:0.00} s";
        }
        catch (FormatException ex)
        {
            tune = null;
            tuneInfo.ForeColor = Color.Firebrick;
            tuneInfo.Text = ex.Message;
        }
        uploadTune.Enabled = tune != null && !busy;
    }

    void PlayOnPc()
    {
        if (tune == null) return;
        player?.Stop();
        player?.Dispose();
        player = new SoundPlayer(new MemoryStream(tune.ToWav()));
        player.Play();
    }

    void ImportRingtone()
    {
        using var dlg = new Form
        {
            Text = "Import ringtone (RTTTL)", ClientSize = new Size(560, 260), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, Font = Font,
        };
        var hint = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8),
            Text = "Paste a ringtone in RTTTL format (the old Nokia style), for example:\n" +
                   "Chime:d=8,o=5,b=140:c,e,g,4c6",
        };
        var box = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Font = tuneText.Font };
        var ok = new Button { Text = "Convert", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        dlg.Controls.Add(box);
        dlg.Controls.Add(hint);
        dlg.Controls.Add(buttons);
        dlg.AcceptButton = null; // Enter makes a new line in the box
        dlg.CancelButton = cancel;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SetTuneText(Rtttl.ToTuneText(box.Text, out var summary));
            Log("Ringtone converted: " + summary + ".");
        }
        catch (FormatException ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't read the ringtone", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void OpenTune()
    {
        using var dlg = new OpenFileDialog { Filter = "Tune text (*.txt)|*.txt|All files|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        SetTuneText(File.ReadAllText(dlg.FileName));
        Log($"Opened {Path.GetFileName(dlg.FileName)}.");
    }

    void SaveTune()
    {
        using var dlg = new SaveFileDialog { Filter = "Tune text (*.txt)|*.txt", FileName = "boot_tune.txt" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dlg.FileName, tuneText.Text);
        Log($"Saved the tune as {Path.GetFileName(dlg.FileName)}.");
    }

    async Task ReadTuneAsync()
    {
        byte[] settings = null;
        if (await RunOnRadio("Reading the tune", (cps, port, bar) => settings = cps.ReadSettings()))
        {
            SetTuneText(Tune.TextFromSettings(settings));
            playTune.Checked = settings[Tune.SoundOnOffset] != 0;
            Log($"Tune read from the radio (boot tune is {(playTune.Checked ? "on" : "off")}).");
        }
    }

    // ---------- radio ----------

    string BackupDir()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "backups");
        Directory.CreateDirectory(dir);
        return dir;
    }

    string BackupPath(string port) => Path.Combine(BackupDir(), $"settings_{port}_{DateTime.Now:yyyyMMdd_HHmmss}.bin");

    /// <summary>Runs one programming session in the background. True if it finished without error.</summary>
    async Task<bool> RunOnRadio(string what, Action<Cps, string, IProgress<int>> work)
    {
        if (portBox.SelectedItem is not string port)
        {
            MessageBox.Show(this, "Pick the radio's COM port first.", Text);
            return false;
        }
        SetBusy(true);
        var bar = new Progress<int>(v => progress.Value = Math.Clamp(v, 0, 100));
        Log($"{what} on {port}…");
        try
        {
            await Task.Run(() =>
            {
                using var cps = new Cps(port);
                Log("Connected to the radio.");
                work(cps, port, bar);
                cps.Finish();
            });
            Log("Done. The radio restarts at the end of each session.");
            return true;
        }
        catch (Exception ex)
        {
            Log("FAILED: " + ex.Message);
            MessageBox.Show(this, ex.Message, what + " failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    async Task UploadImageAsync()
    {
        if (logoBytes == null) return;
        var image = (byte[])logoBytes.Clone();
        bool makeShown = showLogo.Checked;
        await RunOnRadio("Uploading picture", (cps, port, bar) =>
        {
            if (makeShown)
            {
                var before = cps.ReadSettings();
                if (before[Tune.DisplayModeOffset] != Tune.DisplayModeLogo)
                {
                    File.WriteAllBytes(BackupPath(port), before);
                    var after = (byte[])before.Clone();
                    after[Tune.DisplayModeOffset] = Tune.DisplayModeLogo;
                    cps.WriteSettingsVerified(before, after);
                    Log("Turned on the picture at power-on (settings backed up first).");
                }
            }
            Log("Writing the picture (the first step erases the old one, a few seconds)…");
            cps.WriteLogoVerified(image, bar);
            Log("Picture written and read back: it matches.");
        });
    }

    async Task UploadTuneAsync()
    {
        if (tune == null) return;
        var t = tune;
        var bytes = t.ToBytes();
        bool soundOn = playTune.Checked;
        await RunOnRadio("Uploading tune", (cps, port, bar) =>
        {
            var before = cps.ReadSettings();
            var backup = BackupPath(port);
            File.WriteAllBytes(backup, before);
            Log($"Settings backed up to backups\\{Path.GetFileName(backup)}.");
            var after = (byte[])before.Clone();
            Array.Copy(bytes, 0, after, Tune.SettingsOffset, bytes.Length);
            after[Tune.SoundOnOffset] = (byte)(soundOn ? 1 : 0);
            // A tune only plays when the radio shows its boot screen.
            if (soundOn && after[Tune.DisplayModeOffset] == 0) after[Tune.DisplayModeOffset] = Tune.DisplayModeLogo;
            bar.Report(30);
            cps.WriteSettingsVerified(before, after);
            bar.Report(100);
            Log($"Tune written and read back: it matches ({t.Steps.Count} steps, {t.TotalMs / 1000.0:0.00} s).");
        });
    }

    void SetBusy(bool on)
    {
        busy = on;
        uploadImage.Enabled = !on && logoBytes != null;
        uploadTune.Enabled = !on && tune != null;
        foreach (var b in radioButtons) b.Enabled = !on;
        UpdateSettingsButtons();
        portBox.Enabled = !on;
        UseWaitCursor = on;
        if (!on) progress.Value = 0;
    }
}
