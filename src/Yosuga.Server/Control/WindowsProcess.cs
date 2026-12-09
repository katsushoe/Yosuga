using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Yosuga.Server.Control;

[SupportedOSPlatform("windows")]
internal static class WindowsProcess
{
    // The process object is taken while the creation handle is still open, so the ID cannot be reused yet.
    public static Process StartServer(string executable, string root) =>
        Launch(executable, root, ["--install-root", root], Process.GetProcessById);

    /// <summary>
    /// Starts a process that outlives its launcher without inheriting any handle. An inherited standard output
    /// or error handle would keep the launcher's caller (a script or an MCP client reading the CLI's output)
    /// waiting until that long-running process exits. Returns the process ID.
    /// </summary>
    public static int StartDetached(string executable, string workingDirectory, params string[] arguments) =>
        Launch(executable, workingDirectory, arguments, id => id);

    private static T Launch<T>(string executable, string workingDirectory, string[] arguments, Func<int, T> created)
    {
        const uint createNoWindow = 0x08000000;
        var command = new StringBuilder($"\"{executable}\"");
        foreach (var argument in arguments)
            command.Append($" \"{EscapeTrailingSeparators(argument)}\"");
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, false, createNoWindow,
                IntPtr.Zero, workingDirectory, ref startup, out var result))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SERVER_START_FAILED");

        using var process = new SafeProcessHandle(result.Process, ownsHandle: true);
        using var thread = new SafeWaitHandle(result.Thread, ownsHandle: true);
        return created(result.ProcessId);
    }

    private static string EscapeTrailingSeparators(string path) =>
        path + new string('\\', path.Length - path.TrimEnd('\\').Length);

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XCharacters, YCharacters, FillAttribute, Flags;
        public ushort ShowWindow, ReservedBytes;
        public IntPtr ReservedBuffer, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string applicationName, StringBuilder commandLine,
        IntPtr processAttributes, IntPtr threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags, IntPtr environment, string currentDirectory, ref StartupInfo startup,
        out ProcessInformation process);
}
