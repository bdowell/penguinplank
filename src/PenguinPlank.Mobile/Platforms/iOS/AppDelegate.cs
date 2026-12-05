using System.Diagnostics.CodeAnalysis;
using Foundation;

namespace PenguinPlank.Mobile;

/// <summary>The iOS application delegate, which creates the MAUI app.</summary>
[Register("AppDelegate")]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "AppDelegate is the iOS and MAUI convention for the UIApplicationDelegate type.")]
public class AppDelegate : MauiUIApplicationDelegate
{
    /// <inheritdoc />
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
