using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Saldo.Core.Cloud;

/// <summary>
/// The key every file Saldo puts in the cloud is locked with, derived from a passphrase only the
/// user knows. It is kept on each device (<see cref="CloudKeyStore"/>), so the passphrase is typed
/// once per device; the passphrase itself is never stored anywhere.
/// </summary>
/// <remarks>
/// <para><b>PBKDF2-HMAC-SHA256</b>, not Argon2id (2026-11-22). PBKDF2 is in .NET itself:
/// no package, nothing native to ship per Android ABI, nothing for full AOT or trimming to trip
/// over, and on Android it runs on the platform's own crypto. Argon2id resists graphics cards
/// better, but in .NET it needs a third-party package (a managed one is slow, libsodium is native).
/// The key is derived once per device, so a slow derivation costs the user one pause, and the
/// iteration count is in every file's header, so it can be raised later without breaking old files.</para>
/// <para>600 000 iterations: OWASP's figure for PBKDF2-HMAC-SHA256.</para>
/// </remarks>
public sealed class CloudKey
{
    /// <summary>Iterations for a new key.</summary>
    public const int DefaultIterations = 600_000;

    /// <summary>A passphrase shorter than this is refused.</summary>
    public const int MinimumLength = 10;

    public const int SaltLength = 16;
    public const int KeyLength = 32;
    public const int CheckLength = 16;

    private const byte StoredFormat = 1;

    private CloudKey(int iterations, byte[] salt, byte[] key)
    {
        Iterations = iterations;
        Salt = salt;
        Key = key;
        Check = MakeCheck(key);
    }

    public int Iterations { get; }

    /// <summary>The salt the passphrase was stretched with; the same in every file this key locks.</summary>
    public byte[] Salt { get; }

    /// <summary>The key itself.</summary>
    public byte[] Key { get; }

    /// <summary>
    /// A fingerprint of the key, written in every file's header: a wrong passphrase gives a key
    /// whose fingerprint differs, so it is recognised as such and never mistaken for a damaged file.
    /// It tells an attacker nothing the encrypted file's own check would not.
    /// </summary>
    public byte[] Check { get; }

    /// <summary>A new key from a new passphrase, with a fresh salt.</summary>
    public static CloudKey Create(string passphrase, int iterations = DefaultIterations) =>
        Derive(passphrase, RandomNumberGenerator.GetBytes(SaltLength), iterations);

    /// <summary>The key a passphrase gives with a given salt: to open files made on another device or with an earlier passphrase.</summary>
    public static CloudKey Derive(string passphrase, byte[] salt, int iterations)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        if (salt.Length != SaltLength || iterations < 1)
        {
            throw new ArgumentException("A salt of 16 bytes and at least one iteration are needed.");
        }

        var key = Rfc2898DeriveBytes.Pbkdf2(Encode(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeyLength);
        return new CloudKey(iterations, (byte[])salt.Clone(), key);
    }

    /// <summary>
    /// The passphrase as bytes, in Unicode's composed form, so "é" typed on a phone and on a PC
    /// gives the same key. Nothing is trimmed: a space is part of the passphrase.
    /// </summary>
    private static byte[] Encode(string passphrase) => Encoding.UTF8.GetBytes(passphrase.Normalize(NormalizationForm.FormC));

    /// <summary>Why a passphrase can't be used, as an English sentence (a translation key); null when it can.</summary>
    public static string? FindProblem(string? passphrase) =>
        string.IsNullOrEmpty(passphrase) ? "Type a passphrase."
        : passphrase.Length < MinimumLength ? "A passphrase needs at least 10 characters."
        : string.IsNullOrWhiteSpace(passphrase) ? "A passphrase can't be only spaces."
        : null;

    /// <summary>Whether a file locked with <paramref name="salt"/> and <paramref name="check"/> opens with this key.</summary>
    public bool Opens(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> check) =>
        salt.SequenceEqual(Salt) && CryptographicOperations.FixedTimeEquals(check, Check);

    public bool SameAs(CloudKey? other) => other is not null && Opens(other.Salt, other.Check);

    /// <summary>The key as it is kept on a device (protected there by DPAPI or the Android Keystore).</summary>
    public byte[] ToBytes()
    {
        var bytes = new byte[1 + 4 + SaltLength + KeyLength];
        bytes[0] = StoredFormat;
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(1), Iterations);
        Salt.CopyTo(bytes, 5);
        Key.CopyTo(bytes, 5 + SaltLength);
        return bytes;
    }

    /// <summary>A key kept on a device; null when the bytes are not one.</summary>
    public static CloudKey? FromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length != 1 + 4 + SaltLength + KeyLength || bytes[0] != StoredFormat)
        {
            return null;
        }

        return new CloudKey(
            BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(1)),
            bytes.AsSpan(5, SaltLength).ToArray(),
            bytes.AsSpan(5 + SaltLength, KeyLength).ToArray());
    }

    private static byte[] MakeCheck(byte[] key) =>
        HMACSHA256.HashData(key, "Saldo key check"u8)[..CheckLength];
}
