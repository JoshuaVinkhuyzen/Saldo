namespace Saldo.Core.Cloud;

/// <summary>
/// Locks a secret to this device and this user: DPAPI on Windows, a key in the Android Keystore on
/// a phone. What it locks can't be read on another device, nor from a copy of the data folder.
/// </summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] secret);

    /// <summary>Throws when the bytes were not protected here (another device, another user, a reset Keystore).</summary>
    byte[] Unprotect(byte[] protectedSecret);
}

/// <summary>
/// The secrets a device keeps for the cloud: the key from the passphrase, and the sign-in (Google's
/// refresh token). Each is a file in the data folder's <c>Keys</c> folder, locked by the
/// platform's <see cref="ISecretProtector"/>. <b>Never in the database</b>, which backups copy and
/// the cloud holds, and never in the log.
/// </summary>
public sealed class SecretStore(string folder, ISecretProtector protector, Diagnostics.ILog? log = null)
{
    public const string CloudKeyName = "cloud-key";
    public const string SignInName = "cloud-sign-in";

    /// <summary>The user's own server: its address, user name and password.</summary>
    public const string ServerName = "cloud-server";

    public string Folder { get; } = folder;

    /// <summary>The secret, or null when there is none or it can no longer be unlocked here.</summary>
    public byte[]? Read(string name)
    {
        var path = PathOf(name);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return protector.Unprotect(File.ReadAllBytes(path));
        }
        catch (Exception ex)
        {
            // Copied from another device, or the platform's key is gone: as good as not there.
            log?.Error($"The secret \"{name}\" could not be unlocked on this device; it is ignored.", ex);
            return null;
        }
    }

    public void Write(string name, byte[] secret)
    {
        Directory.CreateDirectory(Folder);
        var path = PathOf(name);
        var partial = path + ".partial";
        File.WriteAllBytes(partial, protector.Protect(secret));
        File.Move(partial, path, overwrite: true);
    }

    public void Delete(string name)
    {
        if (Directory.Exists(Folder))
        {
            File.Delete(PathOf(name));
        }
    }

    private string PathOf(string name) => Path.Combine(Folder, name + ".bin");
}
