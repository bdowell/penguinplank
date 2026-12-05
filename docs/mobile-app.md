# Mobile app

`src/PenguinPlank.Mobile` is a .NET MAUI Blazor Hybrid app for Android and iOS. It contains read-only dashboard, workshop, and upcoming-event views, plus a Photos and Listings placeholder. It does not expose the web app's editing controls. Existing server authorization still applies.

Install the .NET 10 MAUI workload and platform prerequisites on a supported development machine. Android requires the Android SDK and Java; iOS requires a Mac with Xcode and the iOS workload. Build the project directly with `dotnet build src/PenguinPlank.Mobile/PenguinPlank.Mobile.csproj -f net10.0-android` or `-f net10.0-ios` on Windows or a Mac. Running an iOS build still needs a Mac (simulator) or a connected iPhone (see below). The mobile project is separate from the server solution so ordinary server builds do not require mobile workloads.

On sign-in, enter the HTTPS origin of a running Penguin Plank server (for example `https://penguin.example.com`), followed by an existing staff or owner account. The server and its TLS certificate must be trusted and reachable from the device. `localhost` on a device is not the development computer. The app keeps its cookie session only in memory and requires a new sign-in after it is closed. Reads require a network connection; offline operations are not supported.

The Android and iOS app identifiers, signing identities, icons, and store distribution settings must be configured for the intended deployment before publishing.

## Running against a local dev server

### Android emulator

The emulator reaches the dev server on this computer through `adb reverse`, so the app connects to `https://localhost:7086` and the ASP.NET Core development certificate's name matches. Nothing is exposed beyond this computer.

One-time setup:

1. Enable hardware acceleration: turn on **Windows Hypervisor Platform** in Windows Features and restart. `emulator -accel-check` should then report that acceleration is available.
2. Export the public part of the development certificate (no private key) where Debug builds look for it:

   ```powershell
   New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\PenguinPlank" | Out-Null
   $cert = Get-ChildItem Cert:\CurrentUser\My |
       Where-Object { $_.Subject -eq 'CN=localhost' -and ($_.Extensions | Where-Object { $_.Oid.Value -eq '1.3.6.1.4.1.311.84.1.1' }) } |
       Sort-Object NotAfter -Descending | Select-Object -First 1
   Export-Certificate -Cert $cert -FilePath "$env:LOCALAPPDATA\PenguinPlank\dev_https.crt" -Type CERT
   ```

   A Debug Android build bundles this file and trusts it through `debug-overrides` in the network security config. Android applies `debug-overrides` only to debuggable builds, and Release builds never bundle the file, so they trust the system certificate authorities only. Re-export the file if the development certificate is regenerated. A different path can be passed with `-p:PenguinPlankDevCertificate=<path>`. The file name must use only lowercase letters, digits and underscores.

Each session:

1. Start the API with HTTPS: `dotnet run --project src/PenguinPlank.Api --launch-profile https`.
2. Start the emulator, for example `emulator -avd PenguinPlank_API36`.
3. Forward the port: `adb reverse tcp:7086 tcp:7086`. Repeat this after the emulator restarts.
4. Build and launch the app: `dotnet build src/PenguinPlank.Mobile/PenguinPlank.Mobile.csproj -t:Run -f net10.0-android`.
5. Sign in with the server address `https://localhost:7086`.

### iOS

Visual Studio on Windows builds the iOS target. It can pair to a Mac for the iOS simulator, or deploy to a USB-connected iPhone with Hot Restart, which requires an Apple Developer Program account and iTunes on Windows. Neither a phone nor the simulator can use `localhost` on this computer or trust its development certificate, so iOS needs a server address and certificate the device trusts.
