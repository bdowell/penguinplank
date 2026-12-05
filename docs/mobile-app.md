# Mobile app

`src/PenguinPlank.Mobile` is a .NET MAUI Blazor Hybrid app for Android and iOS. It contains read-only dashboard, workshop, and upcoming-event views, plus a Photos and Listings placeholder. It does not expose the web app's editing controls. Existing server authorization still applies.

Install the .NET 10 MAUI workload and platform prerequisites on a supported development machine. Android requires the Android SDK and Java; iOS requires a Mac with Xcode and the iOS workload. Build the project directly with `dotnet build src/PenguinPlank.Mobile/PenguinPlank.Mobile.csproj -f net10.0-android` or `-f net10.0-ios` on a Mac. The mobile project is separate from the server solution so ordinary server builds do not require mobile workloads.

On sign-in, enter the HTTPS origin of a running Penguin Plank server (for example `https://penguin.example.com`), followed by an existing staff or owner account. The server and its TLS certificate must be trusted and reachable from the device. `localhost` on a device is not the development computer. The app keeps its cookie session only in memory and requires a new sign-in after it is closed. Reads require a network connection; offline operations are not supported.

The Android and iOS app identifiers, signing identities, icons, and store distribution settings must be configured for the intended deployment before publishing.
