namespace Saldo.UI.Controls;

/// <summary>
/// Whether Saldo animates. Motion is small, cheap and optional: it animates opacity, translations
/// or clips, never layout, and snaps straight to the end when the system's animations are off
/// (Windows: "Animation effects"; Android: the animator duration scale). The head reads the
/// system's choice at startup and sets <see cref="Enabled"/>.
/// </summary>
public static class Motion
{
    public static bool Enabled { get; set; } = true;
}
