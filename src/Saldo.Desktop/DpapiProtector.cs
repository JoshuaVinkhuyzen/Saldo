using System.Runtime.InteropServices;
using Saldo.Core.Cloud;

namespace Saldo.Desktop;

/// <summary>
/// Windows' own protection for a secret (DPAPI, the current user's key): what it locks can be
/// unlocked only by this Windows user on this PC, not from a copy of the file elsewhere. It keeps
/// the cloud key and the Google sign-in (<see cref="SecretStore"/>).
/// </summary>
/// <remarks>
/// Called directly (CryptProtectData in crypt32), not through the ProtectedData package: two
/// functions, no dependency, and nothing reflection-based for trimming to worry about.
/// </remarks>
internal sealed class DpapiProtector : ISecretProtector
{
    // Saldo's own extra entropy: another program running as the same user can't simply ask DPAPI
    // to unlock Saldo's files without knowing it. Not a secret, but not nothing.
    private static readonly byte[] Entropy = "Saldo cloud secret"u8.ToArray();

    private const int UiForbidden = 0x1;

    public byte[] Protect(byte[] secret) => Run(secret, protect: true);

    public byte[] Unprotect(byte[] protectedSecret) => Run(protectedSecret, protect: false);

    private static unsafe byte[] Run(byte[] input, bool protect)
    {
        fixed (byte* data = input)
        fixed (byte* entropy = Entropy)
        {
            var inBlob = new DataBlob { Size = input.Length, Data = (IntPtr)data };
            var entropyBlob = new DataBlob { Size = Entropy.Length, Data = (IntPtr)entropy };
            var ok = protect
                ? CryptProtectData(ref inBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, out outBlob);
            if (!ok)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                var result = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
                return result;
            }
            finally
            {
                LocalFree(outBlob.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
