using UIKit;

namespace PenguinPlank.Mobile;

/// <summary>The iOS entry point.</summary>
public static class Program
{
    /// <summary>Starts the app with <see cref="AppDelegate"/> as its application delegate.</summary>
    /// <param name="args">The launch arguments.</param>
    private static void Main(string[] args)
    {
        UIApplication.Main(args, null, typeof(AppDelegate));
    }
}
