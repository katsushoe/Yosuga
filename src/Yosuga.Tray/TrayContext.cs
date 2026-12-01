using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Yosuga.Core;
using Timer = System.Windows.Forms.Timer;

namespace Yosuga.Tray;

internal sealed class TrayContext : ApplicationContext
{
    private readonly string root;
    private readonly ServerControl server;
    private readonly UpdateWorker updater;
    private readonly EventWaitHandle quit;
    private readonly Timer timer = new() { Interval = 2000 };
    private readonly CancellationTokenSource closing = new();
    private readonly RestartPolicy restarts = new();
    private readonly ContextMenuStrip menu = new();
    // Same layout as the Itoguruma, Moyai and Kotodama trays: application commands, a server submenu
    // (product name, status with LED, check/start/stop), then Exit.
    private readonly ToolStripMenuItem serverMenu = new("サーバー");
    private readonly ToolStripLabel statusItem = new();
    private readonly ToolStripMenuItem startItem = new("起動");
    private readonly ToolStripMenuItem stopItem = new("停止");
    private readonly ToolStripMenuItem pauseItem = new("一時停止");
    private readonly ToolStripMenuItem resumeItem = new("再開");
    private readonly ToolStripMenuItem webItem = new("管理画面を開く");
    private readonly ToolStripMenuItem downloadItem = new("更新をダウンロード") { Enabled = false };
    private readonly ToolStripMenuItem applyItem = new("更新を適用") { Enabled = false };
    private readonly NotifyIcon notification;
    private Icon? icon;
    private Bitmap? led;
    private Process? observed;
    private string? displayed;
    private bool busy;
    private readonly SemaphoreSlim gate = new(1, 1);
    private int pollFailures;
    private bool checkingUpdate;
    private ReleaseClient.AvailableRelease? available;

    internal TrayContext(string root, EventWaitHandle quit)
    {
        this.root = root;
        this.quit = quit;
        server = new ServerControl(root);
        updater = new UpdateWorker(root);
        startItem.Click += async (_, _) => await UpdateAsync("start");
        stopItem.Click += async (_, _) => await UpdateAsync("stop");
        pauseItem.Click += async (_, _) => await UpdateAsync("pause");
        resumeItem.Click += async (_, _) => await UpdateAsync("resume");
        webItem.Click += (_, _) => OpenWeb();
        webItem.Font = new Font(webItem.Font, FontStyle.Bold);
        var logsItem = new ToolStripMenuItem("ログフォルダーを開く");
        logsItem.Click += (_, _) => OpenPath(Path.Combine(root, "logs"), "ログフォルダーを開けませんでした。");
        var settingsItem = new ToolStripMenuItem("設定");
        settingsItem.Click += (_, _) => OpenSettings();
        var checkItem = new ToolStripMenuItem("更新を確認");
        checkItem.Click += async (_, _) => await CheckUpdateAsync(manual: true);
        downloadItem.Click += async (_, _) => await DownloadUpdateAsync();
        applyItem.Click += (_, _) => ApplyUpdate();
        var aboutItem = new ToolStripMenuItem("バージョン情報");
        aboutItem.Click += (_, _) => ShowAbout();
        var statusCheckItem = new ToolStripMenuItem("状態を確認");
        statusCheckItem.Click += async (_, _) => await CheckStatusAsync();
        serverMenu.DropDownOpening += async (_, _) => await UpdateAsync();
        serverMenu.DropDownItems.AddRange([new ToolStripLabel("Yosuga"), statusItem, new ToolStripSeparator(),
            statusCheckItem, startItem, stopItem, pauseItem, resumeItem]);
        var exitItem = new ToolStripMenuItem("終了");
        exitItem.Click += (_, _) => ExitThread();
        menu.Items.AddRange([webItem, logsItem, settingsItem, checkItem, downloadItem, applyItem, aboutItem,
            new ToolStripSeparator(), serverMenu, new ToolStripSeparator(), exitItem]);
        notification = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        notification.DoubleClick += (_, _) => { if (webItem.Enabled) OpenWeb(); };
        try { LogRetention.DeleteExpired(Path.Combine(root, "logs"), DateTime.UtcNow); }
        catch (Exception error) { TrayLog.Error(root, error); }
        Display("Unknown");
        applyItem.Enabled = updater.Stage == "Staged";
        var initialCheck = true;
        timer.Tick += async (_, _) =>
        {
            if (quit.WaitOne(0)) { ExitThread(); return; }
            if (initialCheck)
            {
                initialCheck = false;
                _ = CheckUpdateAsync(manual: false);
                // Launched at logon from the Startup folder: bring the server up (no-op when it is running).
                await UpdateAsync("start");
                return;
            }
            await UpdateAsync();
        };
        timer.Start();
    }

    private async Task UpdateAsync(string? command = null, bool refresh = false)
    {
        if (closing.IsCancellationRequested) return;
        // Background polls are skipped while another operation runs, but menu commands wait for it:
        // a click during the 2-second poll must not be dropped silently.
        if (command is null && !refresh)
        {
            if (!gate.Wait(0)) return;
        }
        else
        {
            try { await gate.WaitAsync(closing.Token); }
            catch (OperationCanceledException) { return; }
        }
        busy = true;
        try
        {
            if (command == "start")
            {
                restarts.Reset();
                Display("Starting");
            }
            if (command == "stop") ForgetProcess();
            if (command is not null) await server.SendAsync(command, closing.Token);
            var status = await server.SendAsync("status", closing.Token);
            if (status.State == "Stopping") ForgetProcess();
            if (status.ProcessId is { } pid && observed?.Id != pid && status.State != "Stopping")
                ObserveProcess(pid);
            if (status.State == "Stopped" && observed is { HasExited: true } previous)
            {
                var failed = previous.ExitCode != 0;
                ForgetProcess();
                if (failed && await RestartAsync())
                {
                    // Observe the new process right away so that a crash before the next poll is detected.
                    status = await server.SendAsync("status", closing.Token);
                    if (status.ProcessId is { } restarted) ObserveProcess(restarted);
                }
            }
            pollFailures = 0;
            if (!closing.IsCancellationRequested)
                Display(updater.Stage == "Failed" || restarts.Disabled && status.State == "Stopped" ? "Error" : status.State);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception error)
        {
            // The per-user server lock is held by another install root: not a failure of this installation.
            var conflict = error.Message.Contains("INSTALLATION_CONFLICT", StringComparison.Ordinal);
            var state = conflict ? "Conflict" : "Error";
            // A single failed background poll (for example a status call stalled by machine load) is retried
            // on the next tick before the icon turns to Error; explicit commands report at once.
            if (command is null && !refresh && !conflict && ++pollFailures < 2)
            {
                TrayLog.Error(root, error);
                return;
            }
            if (displayed != state || command is not null) TrayLog.Error(root, error);
            if (!closing.IsCancellationRequested)
            {
                Display(state);
                if (command == "start") ShowStartFailure(error);
                else if (command is not null) NotifyError("サーバーを操作できませんでした。インストール先の logs フォルダーを確認してください。");
            }
        }
        finally
        {
            busy = false;
            gate.Release();
        }
    }

    private async Task<bool> RestartAsync()
    {
        if (!restarts.RecordFailure(DateTimeOffset.UtcNow))
        {
            if (!closing.IsCancellationRequested)
                NotifyError("5分以内にサーバーが3回異常終了したため、自動再起動を停止しました。");
            return false;
        }
        await server.SendAsync("start", closing.Token);
        return true;
    }

    private void ObserveProcess(int pid)
    {
        ForgetProcess();
        try
        {
            observed = Process.GetProcessById(pid);
            _ = observed.Handle;
        }
        catch (ArgumentException error) { TrayLog.Error(root, error); ForgetProcess(); }
    }

    private void ForgetProcess()
    {
        observed?.Dispose();
        observed = null;
    }

    private async Task CheckStatusAsync()
    {
        await UpdateAsync(refresh: true);
        if (!closing.IsCancellationRequested)
            notification.ShowBalloonTip(5000, "Yosuga", $"状態: {Describe(displayed ?? "Unknown")}", ToolTipIcon.Info);
    }

    private void OpenSettings()
    {
        var settings = Path.Combine(root, "config", "settings.json");
        if (!File.Exists(settings)) { NotifyError("設定ファイル（settings.json）が見つかりません。"); return; }
        OpenPath(settings, "設定ファイルを開けませんでした。");
    }

    private void OpenPath(string path, string failure)
    {
        try { using var shell = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error)
        {
            TrayLog.Error(root, error);
            NotifyError(failure);
        }
    }

    private void ShowAbout()
    {
        var tray = typeof(TrayContext).Assembly.GetName().Version?.ToString(3) ?? "-";
        var active = Installation.ReadActiveVersion(root) ?? "未起動";
        MessageBox.Show($"Yosuga{Environment.NewLine}{Environment.NewLine}アプリケーション：{active}{Environment.NewLine}" +
            $"Tray：{tray}{Environment.NewLine}インストール先：{root}", "バージョン情報",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenWeb()
    {
        try { using var browser = Process.Start(new ProcessStartInfo(server.ReadWebAddress().AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception error)
        {
            TrayLog.Error(root, error);
            NotifyError("管理画面を開けませんでした。");
        }
    }

    private async Task CheckUpdateAsync(bool manual)
    {
        if (checkingUpdate) return;
        checkingUpdate = true;
        try
        {
            var version = Installation.ReadActiveVersion(root);
            if (version is null)
            {
                if (manual) NotifyError("更新を確認するには、最初にサーバーを起動してください。");
                return;
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            available = await ReleaseClient.CheckAsync(version, timeout.Token);
            if (closing.IsCancellationRequested) return;
            downloadItem.Enabled = available is not null && updater.Stage == "Idle";
            if (available is { } update)
                notification.ShowBalloonTip(5000, "Yosuga", $"バージョン {update.Version} をダウンロードできます。", ToolTipIcon.Info);
            else if (manual)
                notification.ShowBalloonTip(5000, "Yosuga", "利用できる更新はありません。", ToolTipIcon.Info);
        }
        catch (Exception error)
        {
            if (closing.IsCancellationRequested) return;
            TrayLog.Error(root, error);
            if (manual) NotifyError("更新を確認できませんでした。");
        }
        finally { checkingUpdate = false; }
    }

    private async Task DownloadUpdateAsync()
    {
        if (checkingUpdate || available is not { } update) return;
        checkingUpdate = true;
        downloadItem.Enabled = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            await updater.DownloadAsync(update.Zip, update.Digest, timeout.Token);
            if (!closing.IsCancellationRequested) applyItem.Enabled = true;
        }
        catch (Exception error)
        {
            if (closing.IsCancellationRequested) return;
            TrayLog.Error(root, error);
            downloadItem.Enabled = true;
            NotifyError("更新をダウンロードまたは検証できませんでした。インストール先の logs フォルダーを確認してください。");
        }
        finally { checkingUpdate = false; }
    }

    private void ApplyUpdate()
    {
        if (busy || checkingUpdate) return;
        try { updater.HandOff(); ExitThread(); }
        catch (Exception error) { TrayLog.Error(root, error); NotifyError("更新処理を開始できませんでした。"); }
    }

    private void Display(string state)
    {
        if (displayed == state) return;
        displayed = state;
        var label = Describe(state);
        var color = state switch
        {
            "Running" => Color.ForestGreen,
            "Paused" or "Starting" or "Stopping" or "Conflict" => Color.Goldenrod,
            "Error" => Color.Firebrick,
            _ => Color.Gray
        };
        startItem.Enabled = state is "Stopped" or "Error" or "Conflict";
        stopItem.Enabled = state is "Running" or "Paused";
        pauseItem.Enabled = state == "Running";
        resumeItem.Enabled = state == "Paused";
        webItem.Enabled = state is "Running" or "Paused";
        statusItem.Text = $"状態: {label}";
        notification.Text = $"Yosuga：サーバー{label}";
        var oldLed = led;
        led = DrawLed(color);
        statusItem.Image = serverMenu.Image = led;
        oldLed?.Dispose();
        // The application icon at the notification area's size, with the server state as a corner badge.
        var size = SystemInformation.SmallIconSize;
        using var bitmap = new Bitmap(size.Width, size.Height);
        using var canvas = Graphics.FromImage(bitmap);
        using (var resource = typeof(TrayContext).Assembly.GetManifestResourceStream("Yosuga.Tray.Icon")
            ?? throw new InvalidOperationException("TRAY_ICON_MISSING"))
        using (var application = new Icon(resource, size))
            canvas.DrawIcon(application, new Rectangle(Point.Empty, size));
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        var badge = Math.Max(7f, size.Width * 0.5f);
        var area = new RectangleF(size.Width - badge, size.Height - badge, badge, badge);
        using (var ring = new SolidBrush(Color.White)) canvas.FillEllipse(ring, area);
        area.Inflate(-Math.Max(1f, badge / 7f), -Math.Max(1f, badge / 7f));
        using (var brush = new SolidBrush(color)) canvas.FillEllipse(brush, area);
        var handle = bitmap.GetHicon();
        try
        {
            var old = icon;
            icon = (Icon)Icon.FromHandle(handle).Clone();
            notification.Icon = icon;
            old?.Dispose();
        }
        finally { DestroyIcon(handle); }
    }

    private static string Describe(string state) => state switch
    {
        "Running" => "稼働中",
        "Paused" => "一時停止中",
        "Starting" => "起動中...",
        "Stopping" => "停止中...",
        "Error" => "エラー",
        "Conflict" => "別のフォルダーのYosugaが起動中",
        "Stopped" => "停止中",
        _ => "未確認"
    };

    private static Bitmap DrawLed(Color color)
    {
        var bitmap = new Bitmap(16, 16);
        using var canvas = Graphics.FromImage(bitmap);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color);
        canvas.FillEllipse(brush, 3, 3, 10, 10);
        return bitmap;
    }

    /// <summary>Start failures use a centered, top-most standard message box with the cause.</summary>
    private void ShowStartFailure(Exception error)
    {
        var code = error.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "";
        var settings = Path.Combine(root, "config", "settings.json");
        var configCause = code.Contains("CONFIG", StringComparison.Ordinal) ||
            error.Message.Contains("settings.json", StringComparison.OrdinalIgnoreCase);
        var cause = code switch
        {
            _ when configCause => "設定ファイル（settings.json）の内容が正しくありません。server.port に1～65535の整数を指定してください。",
            "UPDATE_IN_PROGRESS" => "更新処理の途中のため起動できません。更新の完了を待ってから再度起動してください。",
            "UPDATE_RECOVERY_REQUIRED" => "更新が失敗した状態のため起動できません。ログを確認し、更新の再適用またはバックアップからの復元が必要です。",
            "DATABASE_MISSING" or "DATABASE_STATE_MISMATCH" or "DATABASE_INTEGRITY_FAILED" =>
                "データベースが見つからないか、インストール状態と一致しません。データを保全したまま停止しています。",
            "INSTALL_STATE_INVALID" => "インストール状態ファイル（install-state.json）を読み取れません。",
            "INSTALLATION_CONFLICT" => "別のフォルダーにインストールされたYosugaのサーバーが起動中です。同時に起動できるサーバーは1つだけです。" +
                "そちらのサーバーを停止してから、もう一度起動してください。",
            _ => "サーバーの起動に失敗しました。"
        };
        var text = $"{cause}{Environment.NewLine}{Environment.NewLine}エラー：{code}{Environment.NewLine}" +
            $"ログ：{Path.Combine(root, "logs")}";
        using var owner = new Form
        {
            TopMost = true, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.None, Size = new Size(1, 1), Opacity = 0
        };
        owner.Show();
        owner.Activate();
        if (configCause && File.Exists(settings))
        {
            var answer = MessageBox.Show(owner, text + $"{Environment.NewLine}{Environment.NewLine}設定ファイルを開きますか？（「はい」で既定のエディターで開きます）",
                "Yosuga — サーバーを起動できません", MessageBoxButtons.YesNo, MessageBoxIcon.Error);
            if (answer == DialogResult.Yes)
            {
                // The default editor associated with .json; Notepad when no association exists.
                try { using var editor = Process.Start(new ProcessStartInfo(settings) { UseShellExecute = true, Verb = "open" }); }
                catch (Exception)
                {
                    try { using var editor = Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { settings } }); }
                    catch (Exception openError) { TrayLog.Error(root, openError); }
                }
            }
        }
        else
        {
            MessageBox.Show(owner, text, "Yosuga — サーバーを起動できません", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void NotifyError(string text) => notification.ShowBalloonTip(5000, "Yosuga", text, ToolTipIcon.Error);

    protected override void ExitThreadCore()
    {
        timer.Stop();
        closing.Cancel();
        notification.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ForgetProcess();
            notification.Dispose();
            icon?.Dispose();
            menu.Dispose();
            led?.Dispose();
            timer.Dispose();
            closing.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr iconHandle);
}
