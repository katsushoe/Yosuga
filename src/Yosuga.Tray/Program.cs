using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace Yosuga.Tray;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
        if (args is ["--install-root", var specified, .. var commands])
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(specified));
            args = commands;
        }
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var sid = identity.User!.Value;
            // One Tray per user and logon session, whatever the install root: the server is also limited to
            // one per user, so a second Tray for another root could only report INSTALLATION_CONFLICT.
            using var instance = new Mutex(false, @"Local\Yosuga.Tray." + sid);
            var quitName = @"Local\Yosuga.Tray." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                sid + "|" + root.ToUpperInvariant()))) + ".Quit";
            if (args is ["--shutdown"])
                return ShutDown(instance, quitName);
            if (args is ["--update-worker", var pid, var started] &&
                int.TryParse(pid, out var parentId) && long.TryParse(started, out var parentStarted))
            {
                new UpdateWorker(root).RecoverAsync(parentId, parentStarted).GetAwaiter().GetResult();
                return 0;
            }
            if (args is ["--resume-update"])
            {
                var update = new UpdateWorker(root);
                if (update.RecoveryNeeded)
                    update.RecoverAsync(0, 0).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Length != 0) return 2;
            if (!TryAcquire(instance, TimeSpan.Zero))
            {
                // Same root: the running Tray is the one the user wants. Another root: say why nothing appears.
                if (EventWaitHandle.TryOpenExisting(quitName, out var running)) { running.Dispose(); return 0; }
                MessageBox.Show("別のフォルダーにインストールされたYosugaのTrayが既に起動しています。" +
                    "同時に使えるYosugaは1つだけです。起動中のTrayを終了してから、もう一度起動してください。",
                    "Yosuga", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 4;
            }
            try
            {
                var update = new UpdateWorker(root);
                if (update.RecoveryNeeded)
                {
                    update.HandOff();
                    return 0;
                }
                using var quit = new EventWaitHandle(false, EventResetMode.ManualReset, quitName);
                ApplicationConfiguration.Initialize();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                TrayLog.Info(root, $"Tray started: version {typeof(Program).Assembly.GetName().Version}, pid {Environment.ProcessId}");
                using var tray = new TrayContext(root, quit);
                Application.Run(tray);
                TrayLog.Info(root, $"Tray exited: pid {Environment.ProcessId}, reason: {tray.ExitReason}");
                return 0;
            }
            finally
            {
                instance.ReleaseMutex();
            }
        }
        catch (Exception error)
        {
            TrayLog.Error(root, error);
            if (args.Length == 0)
                MessageBox.Show("Yosugaを起動できませんでした。インストール先の logs フォルダーを確認してください。",
                    "Yosuga", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static int ShutDown(Mutex instance, string quitName)
    {
        if (!TryAcquire(instance, TimeSpan.Zero))
        {
            // The running Tray belongs to another install root: this root has no Tray to stop.
            if (!EventWaitHandle.TryOpenExisting(quitName, out var quit)) return 0;
            using (quit) quit.Set();
            if (!TryAcquire(instance, TimeSpan.FromSeconds(60))) return 1;
        }
        instance.ReleaseMutex();
        return 0;
    }

    private static bool TryAcquire(Mutex mutex, TimeSpan timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; }
    }
}
