# Validation and acceptance | 0.1.0-preview.33

This checklist covers the MRTK 3 track. Record the installer hash, Unity version, project state and test result for each run. Keep Editor simulation, an Android build and observations on a physical G2 separate. The checks below do not certify a particular firmware or device.

## Package and dependency checks

1. Follow the [quick start](QuickStart.md) in a clean Unity 2022.3.62f3 URP 14 project with Android selected. Check the installer version in Package Manager and resolve dependencies.
2. On a clean install, verify that Package Manager resolves `com.unity.xr.hands` 1.4.0 from the Unity Registry. In `Packages/manifest.json`, confirm that this dependency uses the version string `1.4.0`. Restart the editor and check that **Import SDK files** becomes available.
3. In a copy of an older installation with a working local XR Hands archive, repeat the [upgrade](QuickStart.md#upgrade-a-previous-installer). Check that the existing direct dependency still resolves and that the original file is intact. Review **Preview SDK uninstall** with the default dependency options before testing removal in a disposable project.
4. If you distribute an application, verify the final Unity and Android package versions, third-party notices, signing identity and permissions for that application.

## Sample build window checks

With the Android target active, open **SiNGRAY > Build Samples**. Open each sample and confirm the correct scene. Cancel the APK save dialog once, then build All-in-One. Check that only one build starts, the APK exists and there is no IMGUI layout error after the build. Verify that the scene list and Android output options are unchanged. Reopen the window and check the controls again.

## Device calibration checks

These are acceptance steps for the MRTK 3 track. Record the SDK version, firmware, test conditions and observed results.

1. Open All-in-One and follow the [Device page instructions](Samples.md#device-page). Confirm that each Device option works independently and clearing both hides the tab. Test hand navigation, dial and button focus, page limits and returning to Keys. Repeat with an upgraded scene and a new standard scene.
2. In Play Mode, export a simulated report. Verify that calibration fails clearly and cannot export mock values. On G2, follow [Read device calibration](API.md#read-device-calibration) for all eight choices. Record unavailable profiles separately. Inspect model count, indices, dimensions, numerical values and the IMU shift when present. Verify that an unsuccessful read clears the previous result.
3. Match 720p and 1080p profiles to actual frames. Compare focal lengths and principal points, then check reprojection against a known target. Test ToF, fisheye and display accuracy separately. Confirm 4K capture still produces images, `HasIntrinsics` is false and no lower-resolution profile is presented as a 4K model.
4. Start RGB, depth, IR and available fisheye channels in supported combinations. Check fresh timestamps and delivered rates. Stop each and verify that old statistics are marked historical. Verify that opening Diagnostics alone never starts a stream. Compare exported JSON with the selected screen and confirm that raw log text, sensor imagery, input strings and factory values are absent from the diagnostic report.
5. Check startup without hardware, attach, pause, resume, disconnect and reconnect in a controlled test. Record the observed states. Verify that stale readings clear and active requests receive new frames before reuse. Test scan transitions separately. Native USB recovery and physical tracking require hardware validation.

## Android output checks

Review **Check setup** before building. Verify the application ID, signing selection, Android permission prompts and final merged manifest. Run **SiNGRAY > Diagnostics > Check Android APK** on the newly built APK. Inspect missing ARM64 dependencies and any unreadable entries in the Console. Legacy native dependencies can report ELF load alignment below 16 KB. Verify the required platform page sizes, APK ZIP alignment, signing and target-device operation independently. This SDK revision does not replace the native binaries.

## Editor hand ray checks

With the Android target active, create a standard scene with Hand Tracking. In Play Mode, sweep each simulated hand in empty space, stop, release and reacquire tracking. Watch for overshoot after moving across the screen. Move toward a far target and compare the line endpoint to the reticle. Pinch and drag a movable MRTK control, then release. Check near interaction separately in the Hand example. Exit Play Mode and confirm that no ray or prefab edits were saved. Repeat with both hands. Test hardware tracking separately on G2.

## Installer and scene integration checks

Use disposable project copies for changes to existing scenes and settings.

1. In a fresh MRTK 3 project, turn off **Include samples** and install dependencies. Fully close and reopen Unity. Confirm the retained track and sample choice. Check that the new-project preset is clear, then import explicitly. Verify access to **G2 Settings** without sample scenes. Test a second project with samples enabled and confirm the choices remain independent.
2. In a copy of preview.31 or preview.32, replace the TGZ through Package Manager. Check the status before importing. An unchanged preview.32 payload may already be ready. Apply pending SDK file updates, wait for compilation and rerun the installer. Check the installed state and repeat the import. Review backups before making changes to any files the conflict report lists.
3. In a copy with one existing key listener and no G2 SDK Manager, inspect the listener and cancel the first attachment. Confirm no change. Then attach the manager, test Undo, reattach, save and reopen. Verify one listener, one manager on the same object and unchanged key events. Test duplicate and disabled listeners separately.
4. Create a standard scene and review the guide for each feature. Check the API and prefab targets. Select RGB, inspect pending changes and revert. Verify that no object was added. Apply, bind a RawImage, save, disable RGB and apply again. Re-enable RGB and verify the assignment survives. Change a binding with pending checklist options and use Undo and Redo. Confirm that the options stay pending while the binding changes.
5. Cancel the standard scene creation confirmation and check that your scene and project settings stay intact. Run **Check setup**. Check the reported startup scene for a normal Android build and verify **Copy report** and **Build Settings**.
6. Open the combined sample. Change available controls and the initial page, then confirm the panel behavior in Play Mode. Keep Android selected for simulation and inspect the separate physical device results on G2.

## RTSP port acceptance

1. Create a new configuration and start RGB or MR streaming with its preferred port 8555 available. Compare the displayed URL and `BoundPort`. In VLC choose **RTP over RTSP (TCP)**, open that URL and confirm moving video.
2. Reopen a scene with an older saved port. Check its preferred port before and after starting. Occupy that port with a local test listener, start RTSP with fallback enabled and connect to the actual port displayed. Stop both listeners and start again to check reuse of the preferred port.
3. With fallback disabled, check that a busy preferred port reports the failure. With fallback enabled, check that ten occupied consecutive ports exhaust the attempts and a preferred port near 65535 stays within the valid range. A bind error unrelated to an occupied port should surface immediately.
4. Stop streaming and check that `BoundPort` returns zero and the receiver disconnects. Record the actual port and observed receiver output for each start. Check previously saved scenes and optional samples separately on the target G2 firmware.

## Scene settings and RTSP acceptance

Open **Stream Tips** in Camera Viewer. Check that the instructions, active source, URL, receiver status and sent frames remain readable. Exercise a disconnected receiver, a connected player displaying moving video, stream stop and restart. Use VLC in TCP mode or FFplay with `-rtsp_transport tcp`. Verify decoding at the receiver and record the device and firmware for a G2 test. Use a scene you have permission to share.

1. On Android, open **Edit > Project Settings > XR Plug-in Management > SiNGRAY G2** or select **G2 Settings** in installer step 3. Confirm that the settings page is usable with **Include samples** off. On the Android loader tab, check **SiNGRAY G2 Native XR** with **Initialize XR on Startup** off.
2. Open two different G2 scenes. Change one scene's options, apply, save and reopen both. Confirm that each scene retains its own values. In All-in-One, change the initial page and available controls. Enter Play and check the navigation, sensor controls and options that were turned off.
3. In Camera Viewer or All-in-One > Camera, open RGB or MR, wait for frames and start RTSP. Connect an RTSP/TCP player to the displayed address. Check changing content, frame count, image orientation and source selection. Repeat after stop, receiver disconnect, pause and scene exit. Repeat on G2 with permission denial and a busy port.
4. Check the MRTK 3 upgrade from preview.26 and from an older receipted installation. Test unchanged files, an edited sample script, an edited metadata file and a project with samples off. Confirm the importer backs up replacements and leaves previously unowned optional files alone when samples are off.

## Optional sample acceptance

Use a project copy on the MRTK 3 track. Keep Android selected. Record the package hash, project state, Editor version and, for device results, G2 firmware.

1. On a preview.24 project, install the new TGZ, select **Include samples** and run **Import SDK files**. Check that **All-in-One** and **Build Samples** open and that Hand, Camera Viewer and Space remain selectable.
2. In a fresh SDK-only installation, open **G2 Settings**, choose **New Standard Scene**, select a feature and apply it. Confirm the five example scenes and their Build Samples window appear after installing the optional sample files.
3. Open All-in-One. Check its initial Keys page. Exercise the virtual controls, switch through Hand, Camera, Space and Device, then return to Keys. Check that hidden pages release their requests and key events appear once.
4. Open the standalone Key Input scene. Record virtual input and physical G2 input separately. Test Confirm, Back, VolumeUp, VolumeDown and both dial directions using the configured mappings. Record additional bindings and the actual device result for KnobButton or Adjustment.
5. In **Build Samples**, build the chosen scene to a new APK. Check its startup scene and application identifier. Compare the application's build scene list before and after the operation. On G2, exercise the features using the native sensors, physical controls and the rendered stereo view.

Record Editor simulation, archive inspection, APK compilation and physical G2 observations separately.

## Standard scene acceptance

Use Unity 2022.3.62f3 with Android Build Support, URP 14 and the MRTK 3 track. Use a project with resolved dependencies for these scene checks. Test interactive Package Manager import, window focus and on-device behavior separately.

1. In a test project select MRTK 3, finish dependency setup, then use Import SDK files. Leave Include samples off for the SDK-only case. Open G2 Settings from the installer or the SiNGRAY menu.
2. Choose New Standard Scene and a new project asset path. Check for one official MRTK XR Rig, one G2 SDK Manager and an empty G2 Features root. Verify creation leaves the existing scene asset and the build scene list intact.
3. Select RGB and Key Input. Apply to Scene, then inspect the connected prefab instances under G2 Features. Apply other compatible requests, save and reopen the scene. Change a binding, deselect, apply and reselect the feature. The instance and binding should survive. Check Undo and Redo in Edit Mode.
4. Select Mesh Scan, then Plane Detection. Verify the checklist removes the conflicting scan and Apply changes the active instances. Assign Static Gesture and check that Hand Tracking is also selected. Check how the checklist treats a feature already requested by a separate scene object.
5. With Android still selected, enter Play and inspect RGB, using a RawImage if an in-application preview is needed. Check for simulated scan data. Add the saved scene to Build Settings, choose its startup position and build an ARM64 IL2CPP player.
6. On G2, launch from the intended home, check both eyes and head tracking, grant required permissions and exercise only the selected features. Check real frame timestamps, physical input, scan alignment, interruption and recovery on the target firmware.

Keep a copy of a project with the previous installer. Repeat the standard scene creation check after upgrading the installer. If a customer has edited an SDK-owned setup script, check the conflict report before merging. Retain the project's original settings and installation receipt for removal testing.

## Hardware scope

Editor sensor frames and geometry are simulated. An Android build demonstrates packaging. This revision requires separate G2 hardware testing, including stable startup from the intended home, optical alignment, physical interaction and camera handoff. Test permission denial, repeated start and stop, sleep and resume, scene reload and long-running capture. Record device, firmware, selected features and the actual observed result. Exclude private imagery and decoded marker content from reports.

## Scan acceptance

Earlier preview.22 tests on a single G2 received native plane boundaries and mesh updates. A sleep interruption ended one run. Earlier builds could also fail during native USB initialization when a remote launch overlapped shutdown of the device's 3D home. Recheck device handoff and pause and resume behavior on your firmware.

- Start the application from the intended G2 home. Grant camera permission, wait for tracking and check both eyes for stable lines, stripe artifacts and pose drift. Leave scans off in your application until this check passes.
- Switch between Mesh, Plane and QR Auto. Repeat during pause, resume, permission denial, temporary tracking loss and scene teardown. Check for orphaned objects, stale data or a stuck depth camera.
- Compare surfaces with measured table and wall positions. Watch frame time, temperature and memory on long scans. The overlay limits upload work to two mesh blocks per frame and caps resident scan data. A capacity warning indicates an incomplete scan.
