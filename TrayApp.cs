using System.Diagnostics;

namespace Accentra;

class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly KeyboardHook _hook;
    private readonly AccentEngine _engine;

    private static string DisplayVersion =>
        string.Join(".", Application.ProductVersion.Split('.').Take(3));

    public TrayApp(bool firstRun = false, bool elevatedTakeover = false, bool elevated = false)
    {
        _engine = new AccentEngine();
        _hook = new KeyboardHook(_engine);

        var startWithWindowsItem = new ToolStripMenuItem("Start with Windows")
        {
            Checked = Installer.IsAutoStartEnabled()
        };
        startWithWindowsItem.Click += (_, _) =>
        {
            Installer.ToggleAutoStart();
            startWithWindowsItem.Checked = Installer.IsAutoStartEnabled();
        };

        var pauseItem = new ToolStripMenuItem("Pause accent input")
        {
            Checked = false
        };
        pauseItem.Click += (_, _) =>
        {
            _engine.Enabled = !_engine.Enabled;
            pauseItem.Checked = !_engine.Enabled;
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add(startWithWindowsItem);
        menu.Items.Add(pauseItem);
        menu.Items.Add(new ToolStripSeparator());
        var sectionsItem = new ToolStripMenuItem("Sections");
        foreach (var (name, enabled) in AccentMaps.GetSections())
        {
            var item = new ToolStripMenuItem(name) { Checked = enabled, CheckOnClick = true };
            item.Click += (_, _) => AccentMaps.ToggleSection(item.Text);
            sectionsItem.DropDownItems.Add(item);
        }
        menu.Items.Add(sectionsItem);
        menu.Items.Add(new ToolStripSeparator());
        if (!elevated)
            menu.Items.Add("Run elevated...", null, (_, _) => RunElevated());
        menu.Items.Add("Edit accent maps...", null, (_, _) =>
            Process.Start(new ProcessStartInfo(
                Installer.AccentMapsDir) { UseShellExecute = true }));
        menu.Items.Add("Open log file...", null, (_, _) =>
            Process.Start(new ProcessStartInfo("notepad.exe", Logger.LogPath) { UseShellExecute = true }));
        menu.Items.Add($"About Accentra {DisplayVersion}...", null, (_, _) =>
            Process.Start(new ProcessStartInfo("https://ipavicevic.github.io/Accentra/") { UseShellExecute = true }));
        menu.Items.Add("Report a problem...", null, (_, _) =>
            Process.Start(new ProcessStartInfo("https://ipavicevic.github.io/Accentra/#known-issues") { UseShellExecute = true }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());

        _trayIcon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = $"Accentra {DisplayVersion}",
            ContextMenuStrip = menu,
            Visible = true,
        };

        if (firstRun)
            ShowWelcomeOnceLoopIsRunning();
        else if (elevatedTakeover)
            ShowElevatedTakeoverOnceLoopIsRunning();
        else
            ShowRunningOnceLoopIsRunning();

        WireAccentMapsOnceLoopIsRunning();
    }

    private static void ShowWelcomeOnceLoopIsRunning()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 200 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            MessageBox.Show(
                $"Accentra {DisplayVersion} is now running in your system tray.\n\n" +
                "Right-click the 'ā' icon in the tray for options. Accentra will start automatically with Windows.",
                "Welcome to Accentra",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        };
        timer.Start();
    }

    private void WireAccentMapsOnceLoopIsRunning()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 200 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();

            if (AccentMaps.VersionMismatchMessage is { } versionMsg)
                _trayIcon.ShowBalloonTip(8000, "Accentra — accent maps updated", versionMsg, ToolTipIcon.Info);
            else if (AccentMaps.LoadError is { } startupErr)
                _trayIcon.ShowBalloonTip(8000, "Accentra — accent-maps.json error",
                    $"Could not load your accent maps: {startupErr}\n\nUsing built-in defaults.", ToolTipIcon.Warning);

            var syncCtx = SynchronizationContext.Current!;
            AccentMaps.Reloaded += error => syncCtx.Post(_ =>
            {
                if (error is null)
                    _trayIcon.ShowBalloonTip(3000, "Accentra", "Accent maps reloaded.", ToolTipIcon.Info);
                else
                    _trayIcon.ShowBalloonTip(8000, "Accentra — accent-maps.json error",
                        $"Could not reload: {error}\n\nKeeping previous maps.", ToolTipIcon.Warning);
            }, null);
        };
        timer.Start();
    }

    private void ShowRunningOnceLoopIsRunning()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 200 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            _trayIcon.ShowBalloonTip(3000, "Accentra", $"Accentra {DisplayVersion} is running.", ToolTipIcon.Info);
        };
        timer.Start();
    }

    private void ShowElevatedTakeoverOnceLoopIsRunning()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 200 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            _trayIcon.ShowBalloonTip(4000, "Accentra", "Now running elevated — accent mode works in admin apps.", ToolTipIcon.Info);
        };
        timer.Start();
    }

    private static void RunElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo("Accentra.exe") { Verb = "runas", UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled the UAC prompt — nothing to do
        }
        catch (Exception ex)
        {
            Logger.Log($"RunElevated failed: {ex.Message}");
        }
    }

    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("Accentra.icon.ico")!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hook.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
