using System.Runtime.InteropServices;
using System.Text;

namespace AppButler.Core.Utilities;

/// <summary>Protects user-supplied API keys at rest with Windows DPAPI (current-user scope).</summary>
public static class SecretProtector
{
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AppButler.Secrets.v1");

    public static string Protect(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var input = Encoding.UTF8.GetBytes(plainText);
        var output = ProtectBytes(input);
        return Convert.ToBase64String(output);
    }

    public static string Unprotect(string? protectedBase64)
    {
        if (string.IsNullOrWhiteSpace(protectedBase64))
        {
            return string.Empty;
        }

        try
        {
            var data = Convert.FromBase64String(protectedBase64);
            return Encoding.UTF8.GetString(UnprotectBytes(data));
        }
        catch (Exception ex)
        {
            Log.Warn("读取本机受保护的 API 密钥失败：" + ex.Message);
            return string.Empty;
        }
    }

    private static byte[] ProtectBytes(byte[] input)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        DataBlob output = default;
        try
        {
            var dataIn = new DataBlob { Size = input.Length, Data = inputHandle.AddrOfPinnedObject() };
            var entropy = new DataBlob { Size = Entropy.Length, Data = entropyHandle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref dataIn, "AppButler API key", ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new InvalidOperationException("Windows DPAPI 加密失败（错误码 " + Marshal.GetLastWin32Error() + "）。");
            }

            return CopyBlob(output);
        }
        finally
        {
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            inputHandle.Free();
            entropyHandle.Free();
        }
    }

    private static byte[] UnprotectBytes(byte[] input)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        DataBlob output = default;
        try
        {
            var dataIn = new DataBlob { Size = input.Length, Data = inputHandle.AddrOfPinnedObject() };
            var entropy = new DataBlob { Size = Entropy.Length, Data = entropyHandle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new InvalidOperationException("Windows DPAPI 解密失败（错误码 " + Marshal.GetLastWin32Error() + "）。");
            }

            return CopyBlob(output);
        }
        finally
        {
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            inputHandle.Free();
            entropyHandle.Free();
        }
    }

    private static byte[] CopyBlob(DataBlob blob)
    {
        var result = new byte[blob.Size];
        Marshal.Copy(blob.Data, result, 0, blob.Size);
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
