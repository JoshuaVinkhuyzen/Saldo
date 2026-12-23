using System.Security.Cryptography;
using Saldo.Core.Cloud;

namespace Saldo.Core.Tests;

/// <summary>
/// The format every file in the cloud is locked in (CloudCipher): it gives back exactly what went
/// in, tells a wrong passphrase from a damaged file, notices any change, and knows its versions.
/// Keys are made with few iterations here, for speed; the count is in the header either way.
/// </summary>
public sealed class CloudCipherTests
{
    private const int FewIterations = 1_000;
    private const int SmallChunk = 4096;

    private static readonly CloudKey Key = CloudKey.Create("correct horse battery", FewIterations);

    private static async Task<byte[]> EncryptAsync(byte[] plain, CloudKey key, int chunkSize = SmallChunk)
    {
        using var source = new MemoryStream(plain);
        using var target = new MemoryStream();
        await CloudCipher.EncryptAsync(source, target, key, chunkSize: chunkSize);
        return target.ToArray();
    }

    private static async Task<byte[]> DecryptAsync(byte[] encrypted, CloudKey key)
    {
        using var source = new MemoryStream(encrypted);
        using var target = new MemoryStream();
        await CloudCipher.DecryptAsync(source, target, key);
        return target.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(SmallChunk - 1)]
    [InlineData(SmallChunk)]
    [InlineData(SmallChunk + 1)]
    [InlineData(SmallChunk * 3)]
    [InlineData(SmallChunk * 5 + 17)]
    public async Task ARoundTrip_GivesBackEveryByte(int length)
    {
        var plain = RandomNumberGenerator.GetBytes(length);

        var encrypted = await EncryptAsync(plain, Key);

        Assert.Equal(plain, await DecryptAsync(encrypted, Key));
        // One tag per chunk; an empty file is one empty chunk.
        Assert.Equal(CloudCipher.HeaderLength + length + 16 * Math.Max(1, (length + SmallChunk - 1) / SmallChunk), encrypted.Length);
    }

    [Fact]
    public async Task TheDefaultChunkSize_RoundTripsAFileOfSeveralChunks()
    {
        var plain = RandomNumberGenerator.GetBytes(CloudCipher.DefaultChunkSize * 2 + 1000);
        using var source = new MemoryStream(plain);
        using var target = new MemoryStream();
        await CloudCipher.EncryptAsync(source, target, Key);

        Assert.Equal(plain, await DecryptAsync(target.ToArray(), Key));
    }

    [Fact]
    public async Task TheSameFileTwice_IsLockedDifferently()
    {
        var plain = "the same ledger"u8.ToArray();

        Assert.NotEqual(await EncryptAsync(plain, Key), await EncryptAsync(plain, Key));
    }

    [Fact]
    public async Task NothingOfTheContent_IsReadableInTheFile()
    {
        var plain = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SQLite format 3 Groceries Albert Heijn ", 200)));

        var encrypted = await EncryptAsync(plain, Key);

        Assert.DoesNotContain("Groceries", System.Text.Encoding.Latin1.GetString(encrypted), StringComparison.Ordinal);
        Assert.DoesNotContain("SQLite", System.Text.Encoding.Latin1.GetString(encrypted), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWrongPassphrase_IsRecognisedAsSuch_NotAsDamage()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);
        var header = await CloudCipher.ReadHeaderAsync(new MemoryStream(encrypted));
        var wrong = CloudKey.Derive("correct horse battery!", header.Salt, header.Iterations);

        Assert.False(header.OpensWith(wrong));
        await Assert.ThrowsAsync<WrongPassphraseException>(() => DecryptAsync(encrypted, wrong));
    }

    [Fact]
    public async Task TheRightPassphrase_WithTheHeadersSalt_OpensIt()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);
        var header = await CloudCipher.ReadHeaderAsync(new MemoryStream(encrypted));

        var again = CloudKey.Derive("correct horse battery", header.Salt, header.Iterations);

        Assert.True(header.OpensWith(again));
        Assert.Equal("data"u8.ToArray(), await DecryptAsync(encrypted, again));
    }

    [Fact]
    public async Task AKeyWithAnotherSalt_IsAWrongPassphrase_EvenFromTheSamePassphrase()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);

        await Assert.ThrowsAsync<WrongPassphraseException>(() => DecryptAsync(encrypted, CloudKey.Create("correct horse battery", FewIterations)));
    }

    [Theory]
    [InlineData(CloudCipher.HeaderLength)]
    [InlineData(CloudCipher.HeaderLength + 100)]
    [InlineData(CloudCipher.HeaderLength + SmallChunk + 16 + 5)]
    [InlineData(-1)]
    public async Task AnyChangedByte_IsDamage(int offset)
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes(SmallChunk * 2 + 50), Key);
        encrypted[offset < 0 ? encrypted.Length + offset : offset] ^= 0x01;

        var ex = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(encrypted, Key));
        Assert.Equal(CloudFileFault.Damaged, ex.Fault);
    }

    [Theory]
    [InlineData(10)] // the iterations
    [InlineData(46)] // the file's own salt
    [InlineData(62)] // the chunk size
    public async Task AChangedHeaderField_IsDamage(int offset)
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);
        encrypted[offset + 3] ^= 0x01;

        var ex = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(encrypted, Key));
        Assert.Equal(CloudFileFault.Damaged, ex.Fault);
    }

    [Fact]
    public async Task AFileCutShort_IsDamage_EvenAtAChunksEnd()
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes(SmallChunk * 3), Key);

        // Cut exactly after the second chunk: each remaining chunk is whole, but the last is missing.
        var cut = encrypted[..(CloudCipher.HeaderLength + 2 * (SmallChunk + 16))];
        var ex = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(cut, Key));
        Assert.Equal(CloudFileFault.Damaged, ex.Fault);

        var inHeader = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(encrypted[..30], Key));
        Assert.Equal(CloudFileFault.Damaged, inHeader.Fault);
    }

    [Fact]
    public async Task ChunksInAnotherOrder_AreDamage()
    {
        var encrypted = await EncryptAsync(RandomNumberGenerator.GetBytes(SmallChunk * 3), Key);
        var chunk = SmallChunk + 16;
        var swapped = encrypted.ToArray();
        Array.Copy(encrypted, CloudCipher.HeaderLength, swapped, CloudCipher.HeaderLength + chunk, chunk);
        Array.Copy(encrypted, CloudCipher.HeaderLength + chunk, swapped, CloudCipher.HeaderLength, chunk);

        var ex = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(swapped, Key));
        Assert.Equal(CloudFileFault.Damaged, ex.Fault);
    }

    [Fact]
    public async Task AFileThatIsNotSaldos_SaysSo()
    {
        var ex = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync("SQLite format 3\0 and then some more bytes to fill a header ......"u8.ToArray(), Key));
        Assert.Equal(CloudFileFault.NotSaldo, ex.Fault);

        var empty = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync([], Key));
        Assert.Equal(CloudFileFault.NotSaldo, empty.Fault);
    }

    [Fact]
    public async Task ANewerFormatVersion_SaysItIsFromANewerSaldo()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);
        encrypted[8] = CloudCipher.CurrentVersion + 1;

        var ex = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(encrypted, Key));
        Assert.Equal(CloudFileFault.FromNewerVersion, ex.Fault);

        // Even when a newer version's header would be longer than this one reads.
        var ex2 = await Assert.ThrowsAsync<CloudFileException>(() => DecryptAsync(encrypted[..12], Key));
        Assert.Equal(CloudFileFault.FromNewerVersion, ex2.Fault);
    }

    [Fact]
    public async Task AnUnknownKeyDerivation_SaysItIsFromANewerSaldo()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);
        encrypted[9] = 2;

        var ex = await Assert.ThrowsAsync<CloudFileException>(() => CloudCipher.ReadHeaderAsync(new MemoryStream(encrypted)));
        Assert.Equal(CloudFileFault.FromNewerVersion, ex.Fault);
    }

    [Fact]
    public async Task VersionZero_IsDamage()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);
        encrypted[8] = 0;

        var ex = await Assert.ThrowsAsync<CloudFileException>(() => CloudCipher.ReadHeaderAsync(new MemoryStream(encrypted)));
        Assert.Equal(CloudFileFault.Damaged, ex.Fault);
    }

    [Fact]
    public async Task TheHeader_CarriesTheKeysParameters()
    {
        var encrypted = await EncryptAsync("data"u8.ToArray(), Key);

        var header = await CloudCipher.ReadHeaderAsync(new MemoryStream(encrypted));

        Assert.Equal(1, header.Version);
        Assert.Equal(FewIterations, header.Iterations);
        Assert.Equal(Key.Salt, header.Salt);
        Assert.Equal(Key.Check, header.KeyCheck);
        Assert.Equal("SALDOENC"u8.ToArray(), encrypted[..8]);
    }

    [Fact]
    public void AKey_IsTheSameFromTheSamePassphraseAndSalt_AndComposedFormCounts()
    {
        var salt = RandomNumberGenerator.GetBytes(CloudKey.SaltLength);

        var composed = CloudKey.Derive("café au lait!", salt, FewIterations);
        var decomposed = CloudKey.Derive("café au lait!", salt, FewIterations);
        var other = CloudKey.Derive("cafe au lait!", salt, FewIterations);

        Assert.Equal(composed.Key, decomposed.Key);
        Assert.NotEqual(composed.Key, other.Key);
        Assert.True(composed.SameAs(decomposed));
    }

    [Fact]
    public void AKeptKey_ComesBackAsItWas_AndAnythingElseIsNone()
    {
        var back = CloudKey.FromBytes(Key.ToBytes());

        Assert.NotNull(back);
        Assert.Equal(Key.Key, back.Key);
        Assert.Equal(Key.Salt, back.Salt);
        Assert.Equal(Key.Iterations, back.Iterations);
        Assert.Null(CloudKey.FromBytes(null));
        Assert.Null(CloudKey.FromBytes([1, 2, 3]));
        var wrongFormat = Key.ToBytes();
        wrongFormat[0] = 9;
        Assert.Null(CloudKey.FromBytes(wrongFormat));
    }

    [Theory]
    [InlineData(null, "Type a passphrase.")]
    [InlineData("", "Type a passphrase.")]
    [InlineData("short", "A passphrase needs at least 10 characters.")]
    [InlineData("          ", "A passphrase can't be only spaces.")]
    [InlineData("four words are fine", null)]
    public void APassphrase_NeedsTenCharacters(string? passphrase, string? problem) =>
        Assert.Equal(problem, CloudKey.FindProblem(passphrase));

    [Fact]
    public void ANewKey_UsesOwaspsIterationCount() =>
        Assert.Equal(600_000, CloudKey.DefaultIterations);

    [Fact]
    public void AesGcm_IsSupportedHere() =>
        Assert.True(CloudCipher.IsSupported);
}
