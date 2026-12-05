using System.Diagnostics.CodeAnalysis;
using Foundation;

namespace PenguinPlank.Mobile;

/// <summary>The iOS scene delegate MAUI uses for each window scene.</summary>
[Register("SceneDelegate")]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "SceneDelegate is the iOS and MAUI convention for the UIWindowSceneDelegate type and is named in Info.plist.")]
public class SceneDelegate : MauiUISceneDelegate
{
}
