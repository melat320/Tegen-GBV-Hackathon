# Tegen (Girls Safety App — GBV Hackathon)

A .NET MAUI (`.NET 9`) Android safety application disguised as a standard **Calculator**.  
Built with dual-PIN plausible deniability, AES-256-GCM encrypted photo/audio storage, and a configurable covert screen-tap voice recording shortcut.

---

## Project Structure

- `Tegen.sln` — Solution root
- [`src/Tegen`](src/Tegen/Tegen.csproj) — .NET MAUI Android app (`net9.0-android`, disguised launcher title `Calculator`, min Android 7.0 / API 24)
- [`src/Tegen.Core`](src/Tegen.Core/Tegen.Core.csproj) — Core C# business logic (`CalculatorEngine`, `PinSecurityService`, `VaultCryptoService`, `StealthTapDetector`, `EncryptedVaultStorageService`)
- [`tests/Tegen.Tests`](tests/Tegen.Tests/Tegen.Tests.csproj) — xUnit automated test suite (40 test cases)

---

## Current Features

1. **First-Time Setup Wizard** (`SetupPage`)
   - Configure two distinct 4–8 digit PINs:
     - **Secret Vault PIN**: unlocks the encrypted evidence vault (photos + covert voice recordings + settings).
     - **Decoy Vault PIN**: unlocks a harmless `"Photo Locker"` with completely separate decoy photos and zero indication of audio recording or another vault.
   - Configure the covert voice shortcut (default: **3 taps** anywhere on the Calculator screen) and grant Microphone permission upfront so covert recording never surfaces a permission dialog later.
2. **Calculator Disguise** (`CalculatorPage`)
   - Fully functional arithmetic calculator (`+`, `-`, `×`, `÷`, `%`, `+/-`, `.`, `⌫`, `AC`, `=`).
   - Entering a valid PIN (including leading-zero PINs like `0420`) followed by `=` clears the display and opens the matching vault. Any other number or arithmetic expression behaves normally.
3. **Covert Background Voice Recording** (`MainActivity` + `CovertRecordingService`)
   - Rapidly tapping the Calculator screen **3 times** (customizable in Preferences: `2x`–`5x`, `Anywhere` vs `Display Only`, tap speed) silently starts background recording with **zero on-screen visual changes**.
   - Tapping **3 times** again stops recording, encrypts the `.m4a` audio with AES-256-GCM into the Secret Vault, and securely wipes the temporary file.
   - Runs as an Android `ForegroundService` (`foregroundServiceType="microphone"`) with a silent `"Calculator / Standard mode"` notification so recording survives screen-off or app switching.
4. **Encrypted Real Vault & Auto-Lock** (`RealVaultPage`)
   - Stores photos and voice recordings encrypted at rest with a `.nomedia` guard.
   - Enables Android `FLAG_SECURE` inside the Real Vault (blocks screenshots and Recents preview thumbnails) and auto-locks back to Calculator when minimized.

---

## Prerequisites (Teammate Machine Setup)

1. **.NET 9 SDK** with the `maui-android` workload:
   ```powershell
   dotnet workload install maui-android
   ```
2. **Java JDK 17** (with `JAVA_HOME` pointing to JDK 17).
3. **Android SDK** (API 35 platform, `platform-tools`, and `build-tools;35.0.0`). Choose **one** of the options below:

### Option A: Visual Studio 2022 (Easiest on Windows)
1. Install Visual Studio 2022 with the **.NET Multi-platform App UI development** workload (this installs the Android SDK automatically, usually at `C:\Program Files (x86)\Android\android-sdk`).
2. Open `Tegen.sln`, select an Android emulator or USB-connected Android phone, and press **Run** (`F5`).

### Option B: Android Studio (Fast & Reliable)
1. Install Android Studio and open **SDK Manager**.
2. Install **Android 15 (API 35)** SDK Platform, **Android SDK Build-Tools 35.0.0**, and **Android SDK Platform-Tools**.
3. Pass the SDK path when building (default is usually `%LOCALAPPDATA%\Android\Sdk`):
   ```powershell
   dotnet publish src/Tegen/Tegen.csproj -f net9.0-android -c Release -p:AndroidPackageFormat=apk -p:AndroidSdkDirectory="$env:LOCALAPPDATA\Android\Sdk"
   ```

### Option C: Command Line Only (Windows)
> **Note:** `Tegen.csproj` defaults `AndroidSdkDirectory` to `C:\Android`. If using `InstallAndroidDependencies` via CLI, disable the redundant JDK download and increase the default 10-minute timeout:
```powershell
dotnet restore Tegen.sln
dotnet build src/Tegen/Tegen.csproj -t:InstallAndroidDependencies -p:AndroidSdkDirectory=C:\Android -p:AcceptAndroidSDKLicenses=True -p:AndroidInstallJavaDependencies=false -p:AndroidDependencyInstallationTimeout=60 -v:n
```
Verify the SDK installed properly:
```powershell
Test-Path C:\Android\platforms\android-35\android.jar
```
*(Alternatively, download Google's Android Command Line Tools zip in a browser, extract to `C:\Android\cmdline-tools\latest\`, and run `C:\Android\cmdline-tools\latest\bin\sdkmanager.bat --sdk_root=C:\Android "platform-tools" "platforms;android-35" "build-tools;35.0.0"`.)*

---

## Build, Test & Package Commands

### 1. Restore & Run Automated Unit Tests
Tests cover calculator math/PIN parsing, PBKDF2 dual-PIN auth, AES-256-GCM encryption, real/decoy vault isolation, and the multi-tap gesture detector:
```powershell
dotnet restore Tegen.sln
dotnet test tests/Tegen.Tests/Tegen.Tests.csproj
```

### 2. Build a Standalone Release `.apk`
```powershell
dotnet publish src/Tegen/Tegen.csproj -f net9.0-android -c Release -p:AndroidPackageFormat=apk
```
*(Add `-p:AndroidSdkDirectory="<your-sdk-path>"` if your SDK is not at `C:\Android`.)*

The signed APK is output to:
`src/Tegen/bin/Release/net9.0-android/publish/com.utility.tegen-Signed.apk`

### 3. Install on an Android Phone / Emulator via ADB
Enable **USB Debugging** on the Android device (or start an emulator), then run:
```powershell
adb devices
adb install -r src/Tegen/bin/Release/net9.0-android/publish/com.utility.tegen-Signed.apk
```

*(You can also copy `com.utility.tegen-Signed.apk` directly onto an Android phone and tap it to install.)*

---

## Manual QA Checklist on Android Device

1. **Initial Setup**: Open **Calculator** -> set two different 4–8 digit PINs (Secret & Decoy) -> tap **Allow Mic** -> tap **Save PINs & Open Calculator**.
2. **Calculator Disguise**: Test normal math (`25 + 17 =`, `%`, `+/-`, decimals, `AC`, `⌫`).
3. **Secret Vault (`Real PIN` + `=`)**:
   - Add a photo via Gallery and Camera; verify it decrypts in the grid and is hidden from the phone's Photos/Gallery app.
   - Verify screenshots / Recents preview are blocked while inside the Secret Vault.
4. **Decoy Vault (`Decoy PIN` + `=`)**:
   - Add a harmless photo; verify **no** Voice tab, **no** shortcut settings, and **no** Real Vault photos appear.
5. **Covert 3-Tap Recording**:
   - Lock back to the **Calculator** screen and rapidly tap **3 times** anywhere on the screen. Confirm zero visual changes on screen.
   - Speak for a few seconds (optionally press Home or turn the screen off), return to Calculator, and tap **3 times** again to stop & save.
   - Unlock with the **Secret PIN** -> open the **Voice** tab -> play, add a note, and export the recording.
   - Unlock with the **Decoy PIN** -> confirm the recording does not appear anywhere.
6. **Shortcut Customization**:
   - Inside Secret Vault -> **Preferences**, change Tap Count (e.g., `2x` or `4x`), Tap Area (`Display Only` vs `Anywhere`), and Tap Speed; lock to Calculator and verify the new shortcut works.
7. **Auto-Lock**:
   - While inside the Secret Vault, switch to another app and reopen Calculator -> verify the app automatically resets to the Calculator screen.
