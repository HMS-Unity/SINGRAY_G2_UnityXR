# SiNGRAY G2 source guide

These files show how the preview.33 installer and the preview.32 Unity runtime work together. The runtime files are unchanged in the preview.33 installer. The paths below mirror selected files inside the installer and its Core, MRTK3 and Hand3 archives.

## Where to start

| Task | Open first | Follow the call |
| --- | --- | --- |
| Inspect setup and removal | [Installer window](Installer/Editor/G2InstallerView.cs) | [Dependencies and import](Installer/Editor/G2Installer.cs), [removal checks](Installer/Editor/G2Uninstall.cs) |
| Create and configure a scene | [G2 Settings](Unity/Assets/SiNGRAY/Features/Editor/G2SettingsProvider.cs) | [Standard scene](Unity/Assets/SiNGRAY/Features/Editor/G2StandardSceneSetup.cs), [feature prefabs](Unity/Assets/SiNGRAY/Prefabs) |
| Handle a button or dial | [Key input example](Unity/Assets/XRFoundation/SampleScenes/KeyInput/Scripts/SingrayKeyInputExample.cs) | [Input events](Unity/Assets/XRFoundation/Core/Input/Runtime/SingrayKeyInput.cs) |
| Integrate hands and MRTK 3 | [XR Hands provider](Unity/Assets/SiNGRAY/NativeXR/Hands/G2XRHandsProvider.cs) | [Hand controller](Unity/Assets/SiNGRAY/MRTK3/Runtime/G2HandController.cs), [keyboard adapter](Unity/Assets/Scenes/G2HandKeyboard.cs) |
| Inspect RGB and depth | [Camera viewer](Unity/Assets/SiNGRAY/Samples/G2CameraViewer.cs) | [Camera features](Unity/Assets/SiNGRAY/Features/G2CameraFeatures.cs), [G2 backend](Unity/Assets/XRFoundation/Core/SingrayG2/Runtime/SingrayG2NativeBackend.cs) |
| Follow scan requests | [Space sample](Unity/Assets/SiNGRAY/Samples/G2SpaceSample.cs) | [Mesh](Unity/Assets/SiNGRAY/Features/G2MeshScanner.cs), [planes](Unity/Assets/SiNGRAY/Features/G2PlaneScanner.cs) |
| Review the Device page | [Sample navigation](Unity/Assets/SiNGRAY/Samples/G2TestHub.cs) | [Calibration](Unity/Assets/SiNGRAY/Features/G2Calibration.cs), [diagnostics](Unity/Assets/SiNGRAY/Features/G2DeviceDiagnostics.cs) |
| Review video streaming | [Stream lifecycle](Unity/Assets/SiNGRAY/Features/G2RtspStream.cs) | [RTSP server](Unity/Assets/SiNGRAY/Features/G2RtspServer.cs), [RTP JPEG](Unity/Assets/SiNGRAY/Features/G2RtpJpeg.cs) |

## Using the source

Browse the source here or compare it with a project installed from the corresponding TGZ. The selection includes 77 C# files, two assembly definitions, one shader, 18 prefab definitions and their available Unity metadata. The folders under `Unity/Assets` preserve the original asset paths and GUIDs. Avoid copying them into a project that already contains the SDK. Duplicate asset GUIDs or class definitions can break imports.

Building for G2 requires the installer payload, the native display and input plug-ins, supplier runtime and Android dependencies, Unity packages, settings and sample assets. This repository omits those build inputs. It cannot produce a working APK or a complete installer by itself. The scripts that configure a sample refer to scenes delivered separately with the SDK. Use the [setup instructions](../Documentation/QuickStart.md) with an authorized installer.

See the [distribution notice](../LICENSE), [dependency inventory](../Dependencies.csv) and [third-party notices](../ThirdPartyNotices.md) before using the code.
