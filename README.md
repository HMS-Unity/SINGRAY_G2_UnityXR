# SiNGRAY G2 Unity XR SDK

Build Android applications for SiNGRAY G2 with Unity XR and MRTK 3. Use the G2 native provider for stereo rendering, head tracking and hand input. The Android app runs without a separate OpenXR runtime.

**0.1.0-preview.33** · [Browse the Unity source](Source/README.md) · [Setup guide](Documentation/QuickStart.md) · [Releases](https://github.com/HMS-Unity/SINGRAY_G2_UnityXR/releases)

This repository contains selected C# scripts, a shader, feature prefabs and developer guides. Building a G2 application requires the separate SDK installer and native libraries. GitHub's automatic source downloads omit those dependencies.

The steps below apply when you have the authorized preview.33 installer. For published downloads, check **Releases > Assets** for `com.singray.g2.installer-0.1.0-preview.33.tgz` and `SHA256SUMS.txt`.

Looking for the original full Unity project or Windows configuration utility? Visit [SiNGRAY G2 Native SDK](https://github.com/HMS-Unity/SiNGRAY_G2_NativeSDK).

## Install in a new Unity project

Use **Unity 2022.3.62f3**, the **URP 14** template and Android Build Support with SDK 34, NDK and OpenJDK. A fresh MRTK 3 setup resolves XR Hands 1.4.0 from the Unity Registry. Allow registry access during setup and Maven access for the Android build.

1. Verify the TGZ against `SHA256SUMS.txt` using the [download instructions](Documentation/QuickStart.md#get-the-installer). Keep the file outside **Assets** at a stable path.
2. In **File > Build Settings**, select **Android**. Keep Android selected for Editor simulation and APK builds.
3. Open **Window > Package Manager > + > Add package from tarball** and select the TGZ. The **G2 SDK Installer** opens after compilation. To reopen it, choose **SiNGRAY > SDK Installer**.
4. Select **MRTK 3.0.0**. Use **New project preset** only for an empty project. Select **Include samples** to install the five example scenes and their APK builder.
5. Click **Install dependencies**. Wait for package resolution, restart Unity, then click **Import SDK files**. Wait for compilation to finish.

For an existing project, work in a copy and read [Existing applications and samples](Documentation/Integration.md#existing-applications-and-samples). Keep one compatible rig and review each OpenXR Feature, extension and direct `xr*` call. The legacy MRTK 2.8.3 track uses a separate Built-in 3D project.

Check the installer version in **Package Manager**. This installer is **0.1.0-preview.33**. It keeps the **0.1.0-preview.32** runtime, so the Device page and the `sdk` field in diagnostic reports show preview.32.

<details>
<summary>See the installer after importing the SDK and samples</summary>

![The installer shows SDK imported and highlights the G2 Settings button](Images/Installer.png)

</details>

## Run a sample or create a scene

| Goal | In Unity |
| --- | --- |
| Try all five pages | Open **SiNGRAY > Build Samples** and click **Open** on the All-in-One row. In Play Mode, start on **Keys**, then try **Hand**, **Camera**, **Space** and **Device**. |
| Build one APK | Choose **Build APK** on the row for Hand, Camera Viewer, Space, Key Input or All-in-One. Each build uses one scene and the project's application ID and signing settings. |
| Create an application | Open **SiNGRAY > G2 Settings > New Standard Scene**. Choose a path for the new scene, select features and click **Apply to Scene** below the scene name. Bind the instances under **G2 Features** and save the scene. |
| Preview RGB | Enable **RGB**, apply the change and assign a UI RawImage to **Preview** on the G2 RGB instance. Alternatively, [read a frame in C#](Documentation/API.md#read-an-rgb-frame). |
| Test a hand ray | Enable **Hand Tracking**, apply and press Play. Focus the Game view. Hold **Space** for the right hand or **Left Shift** for the left. Move the mouse to aim and click to pinch. |

Find the same settings under **Edit > Project Settings > XR Plug-in Management > SiNGRAY G2**. If **Apply to Scene** is disabled, exit Play Mode and review the reported dependencies or conflicts. Run **SiNGRAY > Project Validation** before building your application.

<details>
<summary>Find Apply to Scene and the feature guides in G2 Settings</summary>

**Apply to Scene** is just below the current scene name. This example shows the controls available in All-in-One. The checked items determine which controls appear in the app. Open the relevant page in the app to start a sensor.

![G2 Settings with Apply to Scene above the input, camera, spatial, device and streaming controls](Images/G2Settings.png)

</details>

<details>
<summary>Find the five sample scenes and their Build APK buttons</summary>

![Build Samples with Open and Build APK buttons for each of the five scenes](Images/BuildSamples.png)

</details>

## Features

The MRTK 3 checklist offers [17 feature prefabs](Documentation/Integration.md#feature-guide). Each feature has a guide in G2 Settings. Streaming has its own controls.

| Area | Features | Example |
| --- | --- | --- |
| Interaction | Key Input, Hand Tracking, Static Gesture | [Follow a key event](Documentation/API.md#trace-a-key-input) |
| Sensors | RGB, ToF Depth, ToF IR, Fisheye | [Find the frame handler](Documentation/Samples.md#find-the-camera-sample-code) |
| Imaging | RGBD, Point Cloud, MR Capture | [Check camera frames and recording](Documentation/Samples.md#check-camera-frames-and-recording) |
| Tracking | QR Code, AprilTag, Spatial Map | [Try printed targets and local maps](Documentation/Samples.md#space) |
| Geometry | Mesh Scan, Plane Detection | [Read mesh and plane data](Documentation/API.md#scan-data-in-the-mrtk-3-track) |
| Device | Calibration, Device Diagnostics | [Read a profile or export a report](Documentation/Samples.md#device-page) |
| Streaming | RGB or MR video over RTSP/TCP | [Connect VLC or FFplay](Documentation/Samples.md#receive-rgb-or-mr-video) |

## Before using the preview on G2

- Editor hand, camera and scan data are simulated. Verify startup, permissions, tracking, physical controls, sensor accuracy and resume behavior on the target G2 firmware. Follow the [device checklist](Documentation/Validation.md#hardware-scope).
- Use 720p or 1080p for calibrated RGB coordinates. The 4K stream supplies images without a 4K calibration profile.
- Some services share sensors. Review [resource sharing](Documentation/Integration.md#resource-sharing) when using detection, scans or depth together.
- RTSP has no authentication or encryption. Use a trusted network and stop the stream after testing.
- Review the merged Android manifest before distributing an app. The SDK and native libraries declare broad permissions, including storage and system permissions. A declaration does not guarantee access. The sample APK uses a debug signing certificate.
- Build for ARM64 with IL2CPP and OpenGLES3. Some native libraries have ELF load alignment below 16 KB. Check the final application against its platform requirements using the [Android output checks](Documentation/Validation.md#android-output-checks).

## Reference

[Quick start](Documentation/QuickStart.md) · [Integration and removal](Documentation/Integration.md) · [Samples](Documentation/Samples.md) · [API guide](Documentation/API.md) · [Core API index](Documentation/API-Index.csv) · [Printable markers](Documentation/G2-Targets.pdf) · [Validation](Documentation/Validation.md)

[Change log](CHANGELOG.md) · [Dependencies](Dependencies.csv) · [Third-party notices](ThirdPartyNotices.md)
