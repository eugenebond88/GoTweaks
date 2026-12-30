using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using NLog;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Starts other programs. The helper has admin rights and passes them on to what it starts,
    /// so this keeps programs without admin rights from choosing what that is.
    /// </summary>
    internal static class ProgramLauncher
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private static readonly Guid ShellWindowsClass = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
        private const int CSIDL_DESKTOP = 0;
        private const int SWC_DESKTOP = 8;
        private const int SWFO_NEEDDISPATCH = 1;

        /// <summary>
        /// Starts a program with admin rights. Only for files in a protected folder.
        /// </summary>
        public static Process StartElevated(string file, string arguments = "")
        {
            // Normally directly and not through the shell: that one looks up how to start a program
            // in the user's settings, which other programs can change.
            bool isAdmin = ElevationBootstrapper.IsRunningAsAdmin();
            return Process.Start(new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = !isAdmin,
                Verb = isAdmin ? "" : "runas",
                CreateNoWindow = true, // only for console programs
            });
        }

        /// <summary>
        /// Starts a program, or opens a file or link with the program it belongs to, like a
        /// double-click would. A program that needs admin rights asks for them itself. For
        /// everything that comes from the settings, from Steam or from the widget.
        /// </summary>
        /// <returns>False if it could not be started. It is never started with admin rights then.</returns>
        public static bool StartUnelevated(string file, string arguments = "", string workingDirectory = "",
            ProcessWindowStyle window = ProcessWindowStyle.Normal)
        {
            try
            {
                if (!ElevationBootstrapper.IsRunningAsAdmin())
                {
                    Process.Start(new ProcessStartInfo(file, arguments)
                    {
                        WorkingDirectory = workingDirectory,
                        WindowStyle = window,
                        UseShellExecute = true,
                    })?.Dispose();
                    return true;
                }

                try
                {
                    StartWithExplorer(file, arguments, workingDirectory, window);
                }
                catch (Exception ex)
                {
                    // There is no desktop to ask, for example in the Xbox full screen experience.
                    Logger.Info($"Explorer can't start it ({ex.GetType().Name}: {ex.Message}), using its rights instead");
                    StartWithUserToken(file, arguments, workingDirectory, window);
                }
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"Could not start '{file}' without admin rights: {ex.Message}");
                return false;
            }
        }

        // The desktop belongs to Explorer, which runs without admin rights and passes that on.
        // It shows its own message when the file doesn't exist, so there is no result to check.
        private static void StartWithExplorer(string file, string arguments, string workingDirectory, ProcessWindowStyle window)
        {
            dynamic shellWindows = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellWindowsClass, throwOnError: true));
            int hwnd = 0;
            dynamic desktop = shellWindows.FindWindowSW(CSIDL_DESKTOP, null, SWC_DESKTOP, ref hwnd, SWFO_NEEDDISPATCH);
            if (desktop == null) throw new InvalidOperationException("no desktop");
            desktop.Document.Application.ShellExecute(file, arguments, workingDirectory, "open", ShowCommand(window));
        }

        private static void StartWithUserToken(string file, string arguments, string workingDirectory, ProcessWindowStyle window)
        {
            // CreateProcessWithTokenW only starts programs. Start-Process also opens files and
            // links, and lets a program ask for admin rights.
            string script = $"Start-Process -FilePath {Quote(file)} -WindowStyle {window}";
            if (!string.IsNullOrEmpty(arguments)) script += $" -ArgumentList {Quote(arguments)}";
            if (!string.IsNullOrEmpty(workingDirectory)) script += $" -WorkingDirectory {Quote(workingDirectory)}";
            string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            string commandLine = $"\"{powershell}\" -NoProfile -EncodedCommand {Convert.ToBase64String(Encoding.Unicode.GetBytes(script))}";

            using (var token = GetUserToken())
            {
                var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
                if (!CreateProcessWithTokenW(token, 0, powershell, commandLine, CREATE_NO_WINDOW, IntPtr.Zero,
                    Environment.SystemDirectory, ref startup, out var process))
                {
                    throw new Win32Exception();
                }
                CloseHandle(process.hThread);
                CloseHandle(process.hProcess);
            }
        }

        private static string Quote(string text) => "'" + text.Replace("'", "''") + "'";

        /// <summary>
        /// The rights of a Windows process that always runs as the user and without admin rights.
        /// </summary>
        private static SafeAccessTokenHandle GetUserToken()
        {
            int session = Process.GetCurrentProcess().SessionId;
            foreach (string name in new[] { "explorer", "sihost" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        if (process.SessionId != session) continue;
                        if (!OpenProcessToken(process.Handle, TOKEN_QUERY | TOKEN_DUPLICATE, out var token)) continue;
                        using (token)
                        {
                            if (IsElevated(token)) continue;
                            if (DuplicateTokenEx(token, TOKEN_ALL_NEEDED, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out var copy))
                                return copy;
                        }
                    }
                }
            }
            throw new InvalidOperationException("no process without admin rights found");
        }

        private static bool IsElevated(SafeAccessTokenHandle token)
        {
            // Unknown counts as elevated, so it is not used.
            return !GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) || elevated != 0;
        }

        private static int ShowCommand(ProcessWindowStyle window)
        {
            switch (window)
            {
                case ProcessWindowStyle.Hidden: return 0;    // SW_HIDE
                case ProcessWindowStyle.Minimized: return 2; // SW_SHOWMINIMIZED
                case ProcessWindowStyle.Maximized: return 3; // SW_SHOWMAXIMIZED
                default: return 1;                           // SW_SHOWNORMAL
            }
        }

        private const uint TOKEN_DUPLICATE = 0x0002;
        private const uint TOKEN_QUERY = 0x0008;
        // ASSIGN_PRIMARY, DUPLICATE, QUERY, ADJUST_DEFAULT and ADJUST_SESSIONID
        private const uint TOKEN_ALL_NEEDED = 0x0001 | TOKEN_DUPLICATE | TOKEN_QUERY | 0x0080 | 0x0100;
        private const int SecurityImpersonation = 2;
        private const int TokenPrimary = 1;
        private const int TokenElevation = 20;
        private const uint CREATE_NO_WINDOW = 0x08000000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, IntPtr attributes,
            int impersonationLevel, int tokenType, out SafeAccessTokenHandle copy);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int infoClass, out int info, int length, out int returned);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string application,
            string commandLine, uint creationFlags, IntPtr environment, string workingDirectory,
            ref STARTUPINFO startup, out PROCESS_INFORMATION process);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
