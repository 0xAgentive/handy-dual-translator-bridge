using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class SecretStore
{
    private readonly string _secretPath;

    public SecretStore(string secretPath)
    {
        _secretPath = secretPath;
    }

    public string LoadOrCreateBearerToken()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_secretPath) ?? ".");
        if (File.Exists(_secretPath))
        {
            var protectedBytes = File.ReadAllBytes(_secretPath);
            var plain = Dpapi.Unprotect(protectedBytes);
            return Encoding.UTF8.GetString(plain);
        }

        var token = GenerateBearerToken();
        var encrypted = Dpapi.Protect(Encoding.UTF8.GetBytes(token));
        File.WriteAllBytes(_secretPath, encrypted);
        return token;
    }

    public static string GenerateBearerToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Base64UrlEncode(bytes);
    }

    public static string Redact(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return "<empty>";
        }

        return token.Length <= 8
            ? "<redacted>"
            : $"{token[..4]}...{token[^4..]}";
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

internal static class Dpapi
{
    private const int CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public IntPtr PbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static byte[] Protect(byte[] data) => Transform(data, protect: true);

    public static byte[] Unprotect(byte[] data) => Transform(data, protect: false);

    private static byte[] Transform(byte[] data, bool protect)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI is available only on Windows.");
        }

        var input = ToBlob(data);
        try
        {
            var ok = protect
                ? CryptProtectData(ref input, BridgeConstants.ProductName, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);

            if (!ok)
            {
                throw new BridgeException("CONFIGURATION_INVALID", $"DPAPI operation failed: {Marshal.GetLastWin32Error()}.");
            }

            try
            {
                var result = new byte[output.CbData];
                Marshal.Copy(output.PbData, result, 0, output.CbData);
                return result;
            }
            finally
            {
                if (output.PbData != IntPtr.Zero)
                {
                    LocalFree(output.PbData);
                }
            }
        }
        finally
        {
            if (input.PbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(input.PbData);
            }
        }
    }

    private static DataBlob ToBlob(byte[] data)
    {
        var blob = new DataBlob
        {
            CbData = data.Length,
            PbData = Marshal.AllocHGlobal(data.Length)
        };
        Marshal.Copy(data, 0, blob.PbData, data.Length);
        return blob;
    }
}
