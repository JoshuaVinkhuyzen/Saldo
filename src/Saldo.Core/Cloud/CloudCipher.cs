using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Saldo.Core.Cloud;

/// <summary>What the header of an encrypted file says, read before anything is decrypted.</summary>
public sealed record CloudFileHeader(int Version, int Iterations, byte[] Salt, byte[] KeyCheck)
{
    /// <summary>Whether <paramref name="key"/> is the one this file was locked with.</summary>
    public bool OpensWith(CloudKey key) => key.Opens(Salt, KeyCheck);
}

/// <summary>
/// Saldo's encrypted file format: every file put in the cloud is locked on the device first
/// (decided by Joshua, 2026-11-16; docs/plans.md, "Encryption"). AES-GCM in chunks, so a file
/// of any size streams through a small buffer.
/// </summary>
/// <remarks>
/// <code>
///  offset size
///   0      8   magic "SALDOENC"
///   8      1   format version (1)
///   9      1   key derivation (1 = PBKDF2-HMAC-SHA256)
///  10      4   iterations, big-endian
///  14     16   salt the passphrase was stretched with
///  30     16   the key's check (<see cref="CloudKey.Check"/>): tells a wrong passphrase from damage
///  46     16   this file's own random salt
///  62      4   chunk size, big-endian
///  66          chunks: each the encrypted bytes followed by a 16-byte tag
/// </code>
/// <list type="bullet">
/// <item>Each file has a key of its own, from the passphrase's key and the file's salt (HKDF-SHA256),
/// so no two files share a key and nonces never repeat across files.</item>
/// <item>Chunk <i>n</i>'s nonce is <i>n</i> in eleven bytes and a last-chunk flag, as in age's
/// STREAM: chunks cannot be reordered, dropped or cut off without it showing.</item>
/// <item>Every chunk is bound to the whole header (it is the associated data), so no header field
/// can be changed either.</item>
/// </list>
/// </remarks>
public static class CloudCipher
{
    public const int CurrentVersion = 1;
    public const int HeaderLength = 66;
    public const int DefaultChunkSize = 256 * 1024;

    private const byte Pbkdf2Sha256 = 1;
    private const int TagLength = 16;
    private const int NonceLength = 12;
    private const int FileSaltLength = 16;
    private static readonly byte[] Magic = "SALDOENC"u8.ToArray();

    /// <summary>Whether this device can encrypt at all. AES-GCM is checked on Windows and in the Release APK on the emulator (0.5.0).</summary>
    public static bool IsSupported => AesGcm.IsSupported;

    /// <summary>Locks everything in <paramref name="plain"/> into <paramref name="encrypted"/>.</summary>
    public static async Task EncryptAsync(Stream plain, Stream encrypted, CloudKey key, CancellationToken ct = default, int chunkSize = DefaultChunkSize)
    {
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        header[8] = CurrentVersion;
        header[9] = Pbkdf2Sha256;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(10), key.Iterations);
        key.Salt.CopyTo(header, 14);
        key.Check.CopyTo(header, 30);
        RandomNumberGenerator.Fill(header.AsSpan(46, FileSaltLength));
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(62), chunkSize);
        await encrypted.WriteAsync(header, ct);

        using var aes = new AesGcm(FileKey(key, header), TagLength);
        var current = new byte[chunkSize];
        var next = new byte[chunkSize];
        var output = new byte[chunkSize + TagLength];
        var currentLength = await ReadFullAsync(plain, current, ct);
        for (long n = 0; ; n++)
        {
            // A chunk is the last when nothing follows it; an empty file is one empty last chunk.
            var nextLength = currentLength == chunkSize ? await ReadFullAsync(plain, next, ct) : 0;
            var last = nextLength == 0;
            aes.Encrypt(
                Nonce(n, last),
                current.AsSpan(0, currentLength),
                output.AsSpan(0, currentLength),
                output.AsSpan(currentLength, TagLength),
                header);
            await encrypted.WriteAsync(output.AsMemory(0, currentLength + TagLength), ct);
            if (last)
            {
                return;
            }

            (current, next) = (next, current);
            currentLength = nextLength;
        }
    }

    /// <summary>Reads and checks a file's header, leaving the stream just after it.</summary>
    /// <exception cref="CloudFileException">Not one of Saldo's encrypted files, or one from a newer version.</exception>
    public static async Task<CloudFileHeader> ReadHeaderAsync(Stream encrypted, CancellationToken ct = default) =>
        Parse(await ReadHeaderBytesAsync(encrypted, ct));

    /// <summary>
    /// Unlocks <paramref name="encrypted"/> into <paramref name="plain"/>. What was written before
    /// a fault is found is not to be trusted: write to a file of its own and throw it away on failure.
    /// </summary>
    /// <exception cref="WrongPassphraseException">The file was locked with another key.</exception>
    /// <exception cref="CloudFileException">The file is damaged, was changed, or is not one of Saldo's.</exception>
    public static async Task DecryptAsync(Stream encrypted, Stream plain, CloudKey key, CancellationToken ct = default)
    {
        var header = await ReadHeaderBytesAsync(encrypted, ct);
        var parsed = Parse(header);
        if (!parsed.OpensWith(key))
        {
            throw new WrongPassphraseException();
        }

        var chunkSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(62));
        if (chunkSize is < 1024 or > 16 * 1024 * 1024)
        {
            throw new CloudFileException(CloudFileFault.Damaged, "The chunk size in the header is not one Saldo writes.");
        }

        using var aes = new AesGcm(FileKey(key, header), TagLength);
        var current = new byte[chunkSize + TagLength];
        var next = new byte[chunkSize + TagLength];
        var output = new byte[chunkSize];
        var currentLength = await ReadFullAsync(encrypted, current, ct);
        for (long n = 0; ; n++)
        {
            if (currentLength < TagLength)
            {
                throw new CloudFileException(CloudFileFault.Damaged, "The file ends before its last chunk.");
            }

            var nextLength = currentLength == current.Length ? await ReadFullAsync(encrypted, next, ct) : 0;
            var last = nextLength == 0;
            var dataLength = currentLength - TagLength;
            try
            {
                aes.Decrypt(
                    Nonce(n, last),
                    current.AsSpan(0, dataLength),
                    current.AsSpan(dataLength, TagLength),
                    output.AsSpan(0, dataLength),
                    header);
            }
            catch (AuthenticationTagMismatchException ex)
            {
                // The key is the right one (its check matched), so the file itself is not as it was written.
                throw new CloudFileException(CloudFileFault.Damaged, "A chunk failed its check: the file is damaged or was changed.", ex);
            }

            await plain.WriteAsync(output.AsMemory(0, dataLength), ct);
            if (last)
            {
                return;
            }

            (current, next) = (next, current);
            currentLength = nextLength;
        }
    }

    private static async Task<byte[]> ReadHeaderBytesAsync(Stream encrypted, CancellationToken ct)
    {
        var header = new byte[HeaderLength];
        var read = await ReadFullAsync(encrypted, header, ct);
        if (read < Magic.Length + 1 || !header.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new CloudFileException(CloudFileFault.NotSaldo, "The file does not start as Saldo's encrypted files do.");
        }

        // A newer version may write a longer header: say so before complaining about its length.
        if (header[8] > CurrentVersion)
        {
            throw new CloudFileException(CloudFileFault.FromNewerVersion, $"The file is in format {header[8]}; this version reads up to {CurrentVersion}.");
        }

        if (read < HeaderLength)
        {
            throw new CloudFileException(CloudFileFault.Damaged, "The file ends inside its header.");
        }

        return header;
    }

    private static CloudFileHeader Parse(byte[] header)
    {
        if (header[8] == 0)
        {
            throw new CloudFileException(CloudFileFault.Damaged, "The file's format version is 0.");
        }

        if (header[9] != Pbkdf2Sha256)
        {
            throw new CloudFileException(CloudFileFault.FromNewerVersion, $"The file's key derivation ({header[9]}) is not one this version knows.");
        }

        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(10));
        if (iterations < 1)
        {
            throw new CloudFileException(CloudFileFault.Damaged, "The file's iteration count is not positive.");
        }

        return new CloudFileHeader(header[8], iterations, header.AsSpan(14, CloudKey.SaltLength).ToArray(), header.AsSpan(30, CloudKey.CheckLength).ToArray());
    }

    private static byte[] FileKey(CloudKey key, byte[] header) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key.Key, 32, header.AsSpan(46, FileSaltLength).ToArray(), "Saldo file v1"u8.ToArray());

    private static byte[] Nonce(long chunk, bool last)
    {
        var nonce = new byte[NonceLength];
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(3), chunk);
        nonce[11] = last ? (byte)1 : (byte)0;
        return nonce;
    }

    /// <summary>Fills <paramref name="buffer"/> as far as the stream allows; less only at its end.</summary>
    private static async Task<int> ReadFullAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
