# G2 Unity XR integration | 0.1.0-preview.33

For installation and upgrades, start with the [quick start](QuickStart.md). The settings, feature guides and samples here describe the MRTK 3 track on G2.

## Choose how a scene uses features

Choose **SiNGRAY > G2 Settings** or **Edit > Project Settings > XR Plug-in Management > SiNGRAY G2**. This page is available with **Include samples** off. Keep Android selected for Play Mode and builds.

| Scene | What the checklist does |
| --- | --- |
| New Standard Scene | Choose a new path under Assets and review the project settings prompt before creating the standard scene. **Apply to Scene** places linked feature prefabs under **G2 Features**. Enabled modules request their services at runtime. |
| Existing application | Review **Project Setup** in a project copy first. On first apply, the checklist converts editable manager startup requests into linked instances. Manually owned requests stay locked. Edit them on their original objects. |
| All-in-One, Camera Viewer, Space or Key Input | Select which controls the sample offers. Camera and spatial panels request sensors when used. In All-in-One you can also choose the starting page. |

### Apply and bind

1. Select the required features. Review **Show changes**, including any dependencies or conflicts. **Revert** discards unapplied options. Find **Apply to Scene** directly below the active scene name, above the feature groups. Exit Play Mode first. If the button is disabled, resolve the reported conflict or missing manager. Click it to update the active scene. Clearing a managed feature disables its instance and retains its assignments for reuse.
2. Open **Guide** for a feature. **Open API** goes to its implementation. In an application scene, **Prefab** locates the source asset before placement. After placement, use **Select** to find the scene instance. Bind the scene instance for per-scene behavior.
3. For a placed module, use the binding fields in its guide or Inspector. **Preview** accepts a UI RawImage. For QR Code and AprilTag, assign **Tracking Origin** and a separate **Marker** transform. Connect **On Value** to a string callback to receive the decoded text or tag ID. **Key Bindings** exposes eleven events for buttons and the dial. Bindings edit the scene immediately. Use Unity Undo for those edits. Undoing a binding keeps pending options if the underlying feature settings have stayed the same. Reverting pending checklist changes leaves bindings in place.
4. Save the scene with **Ctrl+S**. Use **Check setup** to review the active scene, Android, XR provider and MRTK configuration. The **G2 Project Setup** window lists blockers, proposed changes and notes. Review the first enabled scene for a normal Android build. Use **Build Settings** to adjust the build list or **Copy report** to share the review with your team.

In Play Mode, check service state in G2 Settings. With key simulation active, test a click and both dial directions. The default profile supports Confirm, Back, Volume Up, Volume Down and dial rotation. For Knob Button or Adjustment, assign a Singray Key Mapping Profile with verified key codes under **Key Bindings > Mapping Profile** before entering Play Mode. Unmapped test buttons are disabled. Automatic device-name profile selection runs on hardware. Choose a live camera preview, check geometry counts or use **Copy URL** for a running RTSP stream. Use a G2 to verify the physical sensors, actual controls and display alignment.

**Save Defaults** stores separate presets for application scenes and panel-based samples in `ProjectSettings/SiNGRAYG2.asset`. In another scene of that type, use **Use Defaults**, review the changes, apply and save. Preserve the supplied XR registration asset and its metadata.

## Simulate a hand in the Editor

Keep Android selected. Enable **Hand Tracking**, apply and save the scene, press Play and focus the Game view. With the default MRTK 3 controls, hold **Space** for the right hand or **Left Shift** for the left hand. Move the mouse inside the Game view and hold the left mouse button to pinch. Release the tracking key and press it again to restart a momentary hand at its default depth. Toggle persistent hands with **Y** (right) or **T** (left). Turn a persistent hand off before resetting it.

In Editor Play Mode the G2 SDK straightens the standard MRTK simulated hand line between its endpoints when nothing is selected. MRTK still controls the aim, reticle, hit tests and selection. Dragging can bend the line toward the selected object. Android uses the original hand visuals.

The mouse moves the simulated hand. MRTK computes the pointing direction from the hand and head poses. The Windows cursor is not the hit point. Aim at the target using the ray and reticle. Scrolling changes depth. Holding the right mouse button while moving turns the view. Use the optional Hand scene for press and drag targets. The empty standard scene has no sample controls.

## Feature guide

The following examples use a standard scene. `manager` means the active `G2SdkManager` for that scene. Choose one owner for each UI preview. If your script updates a RawImage, leave the module's Preview field empty. Textures and point buffers are borrowed. Copy data your application needs to retain beyond the current frame.

| Feature | Connect it | What to check |
| --- | --- | --- |
| Key Input | Expand **Key Bindings** and connect button or dial events. | Simulate a click in Play Mode. Check the physical controls and device mapping on G2. |
| Hand Tracking | Use one MRTK XR Rig with XR Hands. | Test a hand ray and a near press. Verify both hands on G2. |
| Static Gesture | Keep Hand Tracking enabled. Bind **On Value** or read `manager.Spatial.LeftGesture` and `RightGesture`. | Gesture classification requires G2. Handle unknown states between detections. |
| RGB | Choose 720p or 1080p for calibrated pixels. 4K is available for imaging only. Assign **Preview** or [read a frame](API.md#read-an-rgb-frame). | Check the delivered dimensions. Stop shared RGB, RGBD and MR use before changing size. A successful focus request only confirms acceptance. |
| ToF Depth | Set ToF options on the manager before starting. Bind **Preview** or use `TryGetFrame(G2Feature.TofDepth, out var frame)` on `manager.Cameras`. | Move toward a surface and confirm the depth image changes on G2. |
| ToF IR | Assign a separate RawImage or request the `G2Feature.TofInfrared` frame. | The image represents infrared intensity. Use ToF Depth for range measurements. |
| Fisheye | Select a channel and assign **Preview** or read `manager.Cameras.GetTexture(G2Feature.Fisheye)`. | Simulation supports channels 0 and 1. Check hardware support for channels 2 and 3. |
| RGBD | Pass original RGB pixel coordinates to `manager.Cameras.TryGetRgbPixelWorldPosition(pixel, out var point)`. | Undo display UV transforms first. Show a world-space marker only when the call succeeds. |
| Point Cloud | Consume the first `PointCount` entries in `manager.Cameras.Points` for 3D rendering. | **Preview** shows a 2D projection. Sharing ToF Depth, ToF IR or RGBD can switch to sampled RGBD. Check status and point count. |
| MR Capture | Assign **Preview** or read `manager.Cameras.GetTexture(G2Feature.MrCapture)`. | On G2, compare the RGB background with a known virtual object in the composite. |
| QR Code | Set the printed edge in meters. Assign a marker, its tracking origin and a text callback as needed. | The prefab uses a known width. **QR Auto** belongs to the Space sample and estimates size using RGBD. Validate pose against a measured target. |
| AprilTag | Set the printed edge in meters. Choose RGB or fisheye on the manager. Use **On Value** for the ID or `manager.Spatial.Detected` for pose data. | Keep all four corners visible. Verify translation and orientation on the device. |
| Spatial Map | Stop mesh and plane requests. Call `manager.Spatial.SaveMap()` and retain the path from `MapSaved`. Confirm with the user before `LoadMap(path)`. | Loading resets tracking. Look around the same place and wait for `MapLoaded` before checking alignment. The prefab does not automatically save, reset or display SLAM feature points. |
| Mesh Scan | Subscribe to `manager.Geometry.MeshesChanged` and read `manager.Geometry.Meshes`. | Move slowly and check the block count. Disable the outline visualization for data-only use. |
| Plane Detection | Subscribe to `manager.Geometry.PlanesChanged` and read `manager.Geometry.Planes`. See the [plane example](API.md#scan-data-in-the-mrtk-3-track). | Aim at a flat surface and wait for a valid plane. Registration can briefly interrupt hand tracking. |
| Calibration | Under **Device**, enable the module and call [`manager.Calibration.TryRead`](API.md#read-device-calibration) for one profile. Bind **On Value** for status changes. | Read on G2. Check dimensions, model and coordinate system. Export only a successful read. |
| Device Diagnostics | Enable this module under **Device**. Read `manager.Diagnostics.Lines` or [subscribe to events](API.md#observe-device-and-frame-events). Bind **On Value** for status changes. | In Play Mode, expand **Device Diagnostics** and choose **Export JSON**. Compare real device and simulated reports separately. |

For video sharing, enable **Streaming > RTSP video** and choose the desired source in a standard scene. Call `G2RtspStream.StartStreaming()` from your application or explicitly opt into **Start on enable**. The optional Camera Viewer starts RTSP only when requested. See [RTSP setup](API.md#serve-an-rgb-or-mr-texture-over-rtsp).

The application checklist covers 17 feature prefabs. Streaming is configured separately. The two Device options do not start a camera or read calibration automatically. All-in-One builds its [Device page](Samples.md#device-page) from these options. Disable both to hide that page and select a different startup page. Older application scenes retain their original module assignments until you explicitly apply changes.

### Resource sharing

In application startup settings, choosing QR Code or AprilTag deselects the other detector, cameras and scans. Choosing a scan deselects the other scan, either detector, ToF Depth, ToF IR, RGBD and Point Cloud. Compatible requests, such as RGB and Hand Tracking, can stay selected together. Review the selections before applying. Stop other native clients that use the same sensor. Hardware availability and throughput depend on firmware.

The sample RTSP server borrows the active MR or RGB view. Stop streaming before switching its source or reconfiguring the camera. Receivers must request RTP interleaved on the RTSP TCP connection. New configurations prefer port 8555. Existing scene ports and saved project defaults survive an upgrade. With port fallback enabled, the listener can bind a higher port when the preferred one is busy. Connect to the URL displayed by the running service. Expose it only on a network where camera sharing is intended. See [Samples.md](Samples.md#receive-rgb-or-mr-video).

In **G2 Settings > Streaming**, set **Preferred TCP port**. For a fixed-port deployment, clear **Try next ports if busy**, click **Apply to Scene** and save. A busy preferred port will then report a startup failure.

Set RGB size, ToF settings and fisheye index on **G2 SDK Manager** before starting the affected sources. Set **Show scan outlines** for geometry outlines or clear it to consume data only. Plane registration can restart SLAM and briefly suspend gestures. Allow tracking to settle after switching. Preview textures and geometry in Play Mode are simulated. Device timing, accuracy, stereo alignment, permission handling and pause/resume require a G2.

## Project settings

Use Unity 2022.3.62f3, Android SDK 34, the matching JDK and NDK, URP 14.0.12, Input System 1.6.1, XR Hands 1.4.0, XRI 2.3.0 and MRTK 3.0.0. Keep the installer dependency versions. Keep the supplied MRTK 3 native AAR pair and its matching activity themes together. For legacy MRTK 2.8.3, use the separate installer track in a separate Built-in 3D project.

The installer preset configures input, Android Player settings, color space and orientation for a new project. Leave **New project preset** off in an application copy. **Import SDK files** supplies Android startup files and enables the Gradle and manifest templates. Review the resulting changes before saving the project.

Standard Scene applies G2 Project Setup. It configures a manually started G2 Android loader, the MRTK Android profile, IL2CPP, ARM64, OpenGLES3, multithreaded rendering and a minimum Android API of at least 28. An empty Standalone profile receives the MRTK profile for Editor hands. Inspect Synthetic Hands and Hands Aggregator if you supplied a custom Editor profile. Keep Android selected and leave desktop loaders as configured. If the project has a competing Android loader or an incompatible Android MRTK profile, resolve the item reported by Project Setup first.

An active URP asset is used as configured. When no render pipeline is active, the creator assigns the supplied G2 URP asset as the Graphics default. Review Android quality-tier overrides before building. The tested pipeline baseline uses HDR off, MSAA off and render scale 1. The new scene uses a solid black XR camera and enables hand mesh rendering when hands are requested. Add your own scene to Build Settings and select the intended startup scene. Choose the app identifier, signing key and permissions for the application.

**Check setup** reviews the application identifier, custom signing selection and main Android manifest when present. Confirm permissions in the merged application. After building, choose **SiNGRAY > Diagnostics > Check Android APK**. The read-only report lists missing required ARM64 libraries, ELF load segments below 16 KB and entries it cannot interpret. Check ZIP alignment, signing, platform requirements and target hardware separately. See [acceptance steps](Validation.md#android-output-checks).

## Dependency resolution

A new MRTK 3 installation requests `com.unity.xr.hands` version `1.4.0` from the Unity Registry. The installer no longer carries an XR Hands tarball. Other dependencies may also require access to the Unity Registry. The Android build may need Google Maven and Maven Central. A machine with all required versions cached may resolve them locally.

- **Unity cannot resolve XR Hands.** Check Package Manager for the first resolution error. Verify that the editor can reach `https://packages.unity.com` through your network and that a scoped registry is not redirecting Unity packages. Restore access, let Unity resolve the dependencies, restart the editor and reopen **SiNGRAY > SDK Installer**.
- **Upgrading a project that already uses XR Hands.** Keep a compatible direct dependency and any referenced local archive. Check the package version in Package Manager. If Unity reports a missing local package, restore it from your project backup before upgrading.
- **SDK removal.** Use the [uninstall preview](#removal) to review changes. Keep shared dependencies when another package or scene uses them. Keep a copy of `Packages/manifest.json` and `Packages/packages-lock.json` with your project backup.

## Existing applications and samples

For an existing supported MRTK 3 rig, use **SiNGRAY > Project Setup** in a project copy and review the changes it lists. Keep one XR Origin, active head camera, XR UI EventSystem and key listener. If one active, editable SingrayKeyInput already exists and the manager is missing, choose **Select Input** to inspect it. Click **Add SDK Manager** and review the confirmation to place the manager on that same GameObject. Existing event references remain on their original listener. Key Input and Hand Tracking start enabled. Review these options before saving. Unity Undo can reverse the attachment.

If the action is unavailable, open only the target scene in Edit Mode, leave Prefab Mode and check inactive objects for duplicate listeners. Choose an editable scene object outside switchable modules and EditorOnly hierarchies. Resolve missing scripts before connecting. Keep one active manager and its listener on the same GameObject.

When migrating a Unity OpenXR application, inventory XR Origin, Input System action maps, XR Hands consumers, XR Interaction Toolkit interactors and MRTK components. Keep one compatible rig. Verify actions, handedness, interaction layers and camera tracking in the project copy. For each OpenXR Feature, extension or direct `xr*` call, identify an equivalent G2 API or adapt that application code separately. G2 tracking and stereo use the native SDK and G2 Unity XR providers. The Android application does not require an OpenXR runtime installation.

The Android XR Plug-in Management tab identifies the provider as **SiNGRAY G2 Native XR**. G2 Project Setup keeps **Initialize XR on Startup** off and manages the native loader lifecycle.

**Include samples** adds Hand, Camera Viewer, Space, Key Input and All-in-One. Use **SiNGRAY > Build Samples** to open or build one of the five scenes. The tool prepares the scene for G2 and sends its path directly to the Android build. Your project retains its build scene list, application identifier and signing configuration. Builds with the same identifier and signing key update the same application on the device.

Viewer and Space own their panel requests. Space includes QR Auto, which estimates size with RGBD. The SDK QR Code prefab accepts a known width. For usage and hardware checks, see [Samples.md](Samples.md) and [Validation.md](Validation.md).

## Removal

Save a project snapshot. Remove dependencies from your application scenes and scripts, including any standard scenes you created. Under **SiNGRAY > SDK Installer > Maintenance**, use **Preview SDK uninstall**. Review the receipt and blockers. After confirmation, the installer archives eligible unchanged files under G2InstallBackup and restores eligible recorded settings. Keep the local backup and its Report.txt. Review customized files, shared dependencies and generated settings before removing the UPM installer. A complete project snapshot provides a full rollback.
