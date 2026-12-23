using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Saldo.Core.Cloud;

namespace Saldo.Android;

/// <summary>
/// The Android Keystore's protection for a secret: an AES key made inside the Keystore, which never
/// leaves it (on most phones it lives in secure hardware), locks the cloud key and the sign-in
/// (<see cref="SecretStore"/>). A copy of the app's files on another phone, or restored after a
/// reset, can't be unlocked: Saldo then asks for the passphrase again.
/// </summary>
internal sealed class KeystoreProtector : ISecretProtector
{
    private const string Store = "AndroidKeyStore";
    private const string Alias = "saldo-secrets";
    private const string Transformation = "AES/GCM/NoPadding";

    public byte[] Protect(byte[] secret)
    {
        var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, Key(create: true));
        var iv = cipher.GetIV()!;
        var locked = cipher.DoFinal(secret)!;
        return [(byte)iv.Length, .. iv, .. locked];
    }

    public byte[] Unprotect(byte[] protectedSecret)
    {
        var ivLength = protectedSecret[0];
        var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.DecryptMode, Key(create: false), new GCMParameterSpec(128, protectedSecret[1..(1 + ivLength)]));
        return cipher.DoFinal(protectedSecret[(1 + ivLength)..])!;
    }

    private static IKey Key(bool create)
    {
        var store = KeyStore.GetInstance(Store)!;
        store.Load((KeyStore.ILoadStoreParameter?)null);
        if (store.GetKey(Alias, null) is { } key)
        {
            return key;
        }

        if (!create)
        {
            throw new InvalidOperationException("Saldo's key is not in the Keystore.");
        }

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Store)!;
        generator.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .Build());
        return generator.GenerateKey()!;
    }
}
