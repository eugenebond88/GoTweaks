using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Reads who signed a program, after Windows has checked that signature.
    /// </summary>
    internal static class UpdateSignature
    {
        private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private const uint UiNone = 2;
        private const uint ChoiceFile = 1;
        private const uint StateVerify = 1;
        private const uint StateClose = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfo
        {
            public uint Size;
            public string Path;
            public IntPtr File;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UiChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr File;
            public uint StateAction;
            public IntPtr StateData;
            public IntPtr UrlReference;
            public uint ProviderFlags;
            public uint UiContext;
            public IntPtr SignatureSettings;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProviderCertificate
        {
            public uint Size;
            public IntPtr CertContext;
        }

        [DllImport("wintrust.dll")]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        [DllImport("wintrust.dll")]
        private static extern IntPtr WTHelperProvDataFromStateData(IntPtr stateData);

        [DllImport("wintrust.dll")]
        private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr providerData, uint signer,
            [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterSignerIndex);

        [DllImport("wintrust.dll")]
        private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certificate);

        /// <summary>
        /// The thumbprint of the certificate a file is signed with. Null if the file isn't
        /// signed, was changed afterwards, or this PC doesn't trust the certificate.
        /// </summary>
        public static string GetTrustedSigner(string path)
        {
            var file = new FileInfo { Size = (uint)Marshal.SizeOf<FileInfo>(), Path = path };
            IntPtr filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
            Marshal.StructureToPtr(file, filePointer, false);
            var action = GenericVerifyV2;
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = UiNone,
                UnionChoice = ChoiceFile,
                File = filePointer,
                StateAction = StateVerify,
            };
            var noWindow = new IntPtr(-1);
            try
            {
                if (WinVerifyTrust(noWindow, ref action, ref data) != 0) return null;

                IntPtr signer = WTHelperGetProvSignerFromChain(WTHelperProvDataFromStateData(data.StateData), 0, false, 0);
                IntPtr certificate = signer == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(signer, 0);
                if (certificate == IntPtr.Zero) return null;
                using (var x509 = new X509Certificate2(Marshal.PtrToStructure<ProviderCertificate>(certificate).CertContext))
                {
                    return x509.Thumbprint;
                }
            }
            finally
            {
                data.StateAction = StateClose;
                WinVerifyTrust(noWindow, ref action, ref data);
                Marshal.DestroyStructure<FileInfo>(filePointer);
                Marshal.FreeHGlobal(filePointer);
            }
        }

        public static string GetThumbprint(string certificatePath)
        {
            using (var certificate = new X509Certificate2(certificatePath))
            {
                return certificate.Thumbprint;
            }
        }
    }
}
