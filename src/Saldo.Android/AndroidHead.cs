using Android.Content;
using Microsoft.Extensions.DependencyInjection;
using Saldo.Core.Cloud;
using Saldo.Core.Cloud.Google;
using Saldo.Core.Data;
using Saldo.Core.Diagnostics;
using Saldo.Presentation.Services;
using Saldo.UI;
using Saldo.UI.Controls;

namespace Saldo.Android;

/// <summary>What Android adds to the shared UI: touch-sized targets, its platform service, and the system's animation setting.</summary>
internal sealed class AndroidHead : SaldoHead
{
    private readonly Context _context;

    public AndroidHead(Context context, AppPathsOptions paths, ILog log)
        : base(paths, log)
    {
        _context = context;

        // Developer options → "Animator duration scale" off means Saldo's motion snaps to its end.
        var scale = global::Android.Provider.Settings.Global.GetFloat(context.ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f);
        Motion.Enabled = scale > 0;
    }

    public override string Name => "Android";

    /// <summary>
    /// The region preference (Android 14, Settings → System → Languages → Region) is the "rg"
    /// extension of the default locale, "nlzzzz" for the Netherlands. It is not what .NET reads
    /// the formats from. Without one, Android has no second place to ask: null.
    /// </summary>
    public override string? HomeRegion
    {
        get
        {
            var preference = Java.Util.Locale.Default?.GetUnicodeLocaleType("rg");
            return preference is { Length: >= 2 } && char.IsAsciiLetter(preference[0]) && char.IsAsciiLetter(preference[1])
                ? preference[..2].ToUpperInvariant()
                : null;
        }
    }

    public override bool IsTouch => true;

    public override bool BackGoesToLedger => true;

    public override void AddServices(IServiceCollection services)
    {
        services.AddSingleton<IPlatformService>(new PlatformService(_context, Paths));

        // The cloud backup (0.5.0): secrets locked with the Keystore, and Google's sign-in from the
        // phone's own accounts.
        services.AddSingleton<ISecretProtector, KeystoreProtector>();
        services.AddSingleton<IGoogleAuthorizer>(sp => new PlayServicesAuthorizer(
            _context,
            GoogleClient.FromAssembly(typeof(AndroidHead).Assembly),
            sp.GetRequiredService<SecretStore>(),
            Log));
    }
}
