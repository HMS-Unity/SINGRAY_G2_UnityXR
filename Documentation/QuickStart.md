# G2 Unity XR installer 0.1.0-preview.33

This guide covers the G2 Native XR provider and MRTK 3.0.0 on Android. Use one G2 rig. No OpenXR runtime installation is required. Review direct OpenXR calls, extensions and feature-specific dependencies individually.

## Get the installer

Use an authorized preview.33 installer. Check [Releases](https://github.com/HMS-Unity/SINGRAY_G2_UnityXR/releases) for available downloads. When provided, select `com.singray.g2.installer-0.1.0-preview.33.tgz` and `SHA256SUMS.txt` under **Assets**. Keep the TGZ intact at a stable path outside your project's Assets folder. The [source selection](../Source/README.md) omits the native libraries and installer payload.

To verify the download in PowerShell, run this command in the download folder. Compare the hash with the TGZ entry in `SHA256SUMS.txt` before importing.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\com.singray.g2.installer-0.1.0-preview.33.tgz
```

A fresh MRTK 3 installation resolves XR Hands 1.4.0 from the Unity Registry. Keep the registry accessible for the first install. See [dependency resolution](Integration.md#dependency-resolution) for cached packages and troubleshooting.

## Install the SDK

1. Use Unity 2022.3.62f3 with Android Build Support, SDK 34, the matching NDK and OpenJDK. For a first test, create a URP 14 project. For an existing application, open a project copy. Select **Android** in **File > Build Settings** and keep it selected for Play Mode.
2. Choose **Window > Package Manager > + > Add package from tarball**. Select the TGZ and wait for **G2 SDK Installer**. You can reopen it from **SiNGRAY > SDK Installer**.
3. Select **MRTK 3.0.0**. Use **New project preset** only when setting up an empty project. Select **Include samples** for the five test scenes and their APK builder. Leave it off for an SDK-only installation.
4. Click **Install dependencies**. Wait for resolution, then restart Unity. The installer remembers the MRTK track and sample choice for this project. The new-project preset is a one-time choice.
5. After the restart, the installer reopens when Unity finishes compiling. Check the status, click **Import SDK files** and wait for compilation. To configure a scene, click **G2 Settings** or open **Edit > Project Settings > XR Plug-in Management > SiNGRAY G2**.

## Upgrade a previous installer

1. For preview.22 through preview.32, save a full project copy. Keep the existing SDK, dependency files and installation receipt in that copy. Add the preview.33 TGZ through Package Manager.
2. Keep the same MRTK track and leave **New project preset** off. An existing local XR Hands package that satisfies the dependency can stay in place. Leave its file available while Unity references it.
3. If the installer reports missing packages, run **Install dependencies** and restart Unity. If all packages are present, proceed directly to the SDK file check.
4. Review the installer status. A preview.32 project with unchanged SDK files may already be ready. Select **Include samples** if you want to add All-in-One. Use **Import SDK files** when the installer requests an update or additional files. Wait for compilation before opening a scene. Preserve edited files and review any reported conflicts in the project copy. Clearing **Include samples** keeps previously imported examples.

For a project that uses the original full-project Native SDK, start with a new project and follow the [application migration guidance](Integration.md#existing-applications-and-samples). Avoid adding two G2 providers to one project.

## Choose a starting point

| Your goal | Next action |
| --- | --- |
| Try the examples | With samples installed, choose **SiNGRAY > Build Samples**. Open **All-in-One** for the full demo or choose a focused scene. |
| Create an application scene | In **G2 Settings**, choose **New Standard Scene**. Choose a new path under Assets and review the project settings confirmation. Unity creates the scene with the official MRTK XR Rig and G2 SDK Manager. |
| Connect an existing MRTK 3 application | Open the scene copy and review **SiNGRAY > Project Setup**. Reuse one supported rig. For a compatible existing key listener, review **Select Input** and confirm **Add SDK Manager**. See [existing applications](Integration.md#existing-applications-and-samples). |

## Check a device

1. Open All-in-One or a standard scene. In **SiNGRAY > G2 Settings > Device**, enable **Calibration** and **Device Diagnostics**. Outside Play Mode, click **Apply to Scene** below the scene name and save. In All-in-One, keep Key Input or Hand Tracking enabled for navigation.
2. In the [All-in-One Device page](Samples.md#device-page), choose **Diagnostics** to check SDK state or **Calibration** to select a factory profile. On G2, select **Read**, inspect the result and choose **Export JSON**. The Editor provides simulated diagnostics only.
3. In an application scene, use the [calibration and event examples](API.md#read-device-calibration). Use 720p or 1080p for calibrated RGB pixels. 4K capture has no calibration profile.

## Try hand tracking

Enable **Hand Tracking** and click **Apply to Scene**. Save, enter Play Mode and focus the Game view. Hold **Space** for the right hand or **Left Shift** for the left. Move the mouse and click to pinch. See [hand simulation](Integration.md#simulate-a-hand-in-the-editor).

## Try RGB in a standard scene

1. Select **RGB** in G2 Settings. Open its **Guide** for binding and API help. Review **Show changes** and click **Apply to Scene**.
2. Under **G2 Features**, select **G2 RGB**. Assign a UI **RawImage** to **Preview** if you want the image in your own UI. For direct frame access, see the [RGB example](API.md#read-an-rgb-frame).
3. Save with **Ctrl+S**. Enter Play Mode to check the simulated feed. On G2, allow camera access and verify the actual image. See the [feature guide](Integration.md#feature-guide) for other sensors.

In the optional All-in-One scene, the checklist controls which buttons are available. Open **Camera** and select **RGB** to start the camera. For RTSP, wait for video, press **Start RTSP** and open the exact displayed address in a TCP player. The default preferred port is 8555. Use a trusted network. See [receiver instructions](Samples.md#receive-rgb-or-mr-video).

## Check and build

Click **Check setup** or run **SiNGRAY > Project Validation**. Resolve blockers and review proposed changes and notes in **G2 Project Setup**. Verify **SiNGRAY G2 Native XR** on the Android XR Plug-in Management tab. Project Setup manages the G2 loader with **Initialize XR on Startup** off. Review application-specific OpenXR extensions and direct calls individually.

For samples, use **SiNGRAY > Build Samples > Build APK** on the desired row. For an application, add the intended scenes and startup order in **File > Build Settings**. Use Android ARM64, IL2CPP and GLES3. A debug signature is sufficient for evaluation. Run **SiNGRAY > Diagnostics > Check Android APK** on the output to review ARM64 libraries. Check signing and final permissions separately.

See [Integration.md](Integration.md) for configuration and removal, [API.md](API.md) for code examples, [Samples.md](Samples.md) for test controls and [Validation.md](Validation.md) for acceptance steps.
