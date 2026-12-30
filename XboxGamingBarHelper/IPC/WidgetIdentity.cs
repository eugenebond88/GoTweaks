using System;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using XboxGamingBarHelper.Services;

namespace XboxGamingBarHelper.IPC
{
    /// <summary>
    /// Tells the GoTweaks widget apart from other programs that connect to the helper's pipe.
    ///
    /// Windows marks every process of an installed app with the name of its package, and a
    /// program can't give itself that mark. The process id or path would not be enough, because
    /// a program can start and change processes of the same user.
    /// </summary>
    internal static class WidgetIdentity
    {
        /// <summary>
        /// Whether the client of the pipe is the widget or the GoTweaks app. Something has to be
        /// read from the pipe first, before that Windows doesn't tell who the client is.
        /// </summary>
        public static bool IsWidget(NamedPipeServerStream pipe)
        {
            bool isWidget = false;
            pipe.RunAsClient(() =>
            {
                if (!OpenThreadToken(GetCurrentThread(), TOKEN_QUERY, openAsSelf: true, out var token)) return;
                using (token) isWidget = IsWidget(token);
            });
            return isWidget;
        }

        internal static bool IsWidget(SafeAccessTokenHandle token)
        {
            // Programs can be started with the mark of an installed app for testing, but only
            // outside of the sandbox ("app container") that the widget always runs in.
            if (!GetTokenInformation(token, TokenIsAppContainer, out int isAppContainer, sizeof(int), out _) || isAppContainer == 0)
                return false;

            var name = new StringBuilder(256);
            int length = name.Capacity;
            return GetPackageFamilyNameFromToken(token, ref length, name) == 0
                && string.Equals(name.ToString(), AppFolders.PackageFamilyName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The account of the widget's sandbox, for access rules.
        /// </summary>
        public static SecurityIdentifier GetAccount()
        {
            Marshal.ThrowExceptionForHR(DeriveAppContainerSidFromAppContainerName(AppFolders.PackageFamilyName, out IntPtr sid));
            try { return new SecurityIdentifier(sid); }
            finally { FreeSid(sid); }
        }

        private const uint TOKEN_QUERY = 0x0008;
        private const int TokenIsAppContainer = 29;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenThreadToken(IntPtr thread, uint access, bool openAsSelf, out SafeAccessTokenHandle token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int infoClass, out int info, int length, out int returned);

        // Unlike what its documentation says, this one is not in kernel32.dll.
        [DllImport("api-ms-win-appmodel-runtime-l1-1-1.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackageFamilyNameFromToken(SafeAccessTokenHandle token, ref int length, StringBuilder name);

        [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
        private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr FreeSid(IntPtr sid);
    }
}
