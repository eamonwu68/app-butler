using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace AppButler.Core.Services;

/// <summary>Checks Authenticode trust through WinVerifyTrust, used only when a web source has no checksum.</summary>
public static class AuthenticodeVerifier
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static bool IsTrusted(string filePath, out string signer, out string diagnostic)
    {
        signer = string.Empty;
        diagnostic = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            diagnostic = "文件不存在";
            return false;
        }

        try
        {
            using var certificate = X509Certificate2.CreateFromSignedFile(filePath);
            signer = certificate.Subject ?? string.Empty;
        }
        catch
        {
            signer = string.Empty;
        }

        var pathPointer = Marshal.StringToHGlobalUni(filePath);
        var fileInfoPointer = IntPtr.Zero;
        var dataPointer = IntPtr.Zero;
        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                Size = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                FilePath = pathPointer,
                FileHandle = IntPtr.Zero,
                KnownSubject = IntPtr.Zero,
            };
            fileInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPointer, false);

            var data = new WinTrustData
            {
                Size = (uint)Marshal.SizeOf<WinTrustData>(),
                PolicyCallbackData = IntPtr.Zero,
                SipClientData = IntPtr.Zero,
                UiChoice = 2, // WTD_UI_NONE
                RevocationChecks = 0, // WTD_REVOKE_NONE
                UnionChoice = 1, // WTD_CHOICE_FILE
                File = fileInfoPointer,
                StateAction = 1, // WTD_STATEACTION_VERIFY
                StateData = IntPtr.Zero,
                UrlReference = IntPtr.Zero,
                ProviderFlags = 0x1000 | 0x10, // cache-only URL retrieval + no revocation network check
                UiContext = 0,
                SignatureSettings = IntPtr.Zero,
            };
            dataPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(data, dataPointer, false);

            uint result;
            try
            {
                var actionId = GenericVerifyV2;
                result = WinVerifyTrust(IntPtr.Zero, ref actionId, dataPointer);
            }
            finally
            {
                data.StateAction = 2; // WTD_STATEACTION_CLOSE
                Marshal.StructureToPtr(data, dataPointer, false);
                var closeActionId = GenericVerifyV2;
                WinVerifyTrust(IntPtr.Zero, ref closeActionId, dataPointer);
            }

            if (result == 0)
            {
                diagnostic = "签名有效且受信任";
                return true;
            }

            diagnostic = $"WinVerifyTrust 返回 0x{result:X8}";
            return false;
        }
        catch (Exception ex)
        {
            diagnostic = ex.Message;
            return false;
        }
        finally
        {
            if (dataPointer != IntPtr.Zero) Marshal.FreeHGlobal(dataPointer);
            if (fileInfoPointer != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPointer);
            Marshal.FreeHGlobal(pathPointer);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid actionId, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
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
}
