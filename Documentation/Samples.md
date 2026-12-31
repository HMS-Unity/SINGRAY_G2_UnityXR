# G2 examples | 0.1.0-preview.33

For your own application, choose **SiNGRAY > G2 Settings** to configure the open scene or create a new standard scene and place feature prefabs. For the five example scenes and their build tool, select **Include samples** during SDK import. See [the installation guide](QuickStart.md).

## Choose an example

The package supplies the following scenes. Keep the referenced materials, prefabs, Resources and metadata together.

| Build Samples entry | Scene under Assets/Scenes | Use it for |
| --- | --- | --- |
| Hand | G2HandInteractionExamples.unity | Official MRTK rig, hand interaction and NonNativeKeyboard |
| Camera Viewer | G2CameraViewer.unity | RGB, ToF depth and IR, MR, fisheye, RGBD, cloud, IMU and capture |
| Space | G2Space.unity | Mesh, plane boundaries, tags, QR, local map, static gestures, device information and key events |
| Key Input | G2KeyInput.unity | Key and dial events, source display and virtual actions |
| All-in-One | G2AllInOne.unity | Keys, Hand, Camera, Space and Device in a single test scene |

## All-in-One and Key Input

Open **All-in-One** in installer step 3 or **SiNGRAY > Samples > Open All-in-One**. The default startup page is **Keys**. Use **Hand**, **Camera**, **Space** and **Device** to switch test areas. The Keys and Hand pages show short operating hints. Use the **Virtual** controls in Keys to exercise the sample events. On G2, press the physical keys and turn the dial while the Keys panel is open. Compare the source and action in the panel and the `[G2-Test]` log entries. KnobButton and Adjustment depend on your physical device mapping.

For a focused test, open **SiNGRAY > Build Samples**. Each row has **Open** and **Build APK**. Choose **Key Input** to test the input panel on its own. To build a player, click the desired row's **Build APK** and choose where to save it. All-in-One is one of the five available build choices.

All-in-One and Key Input disable the sample's automatic return-home action. If Android delivers the physical Back event to the app, the input panel reports it. Android or the device home can intercept the key.

Both scenes save UTC-stamped `[G2-Test]` and `[G2-Keyboard]` messages in `G2-Test.log`. Find the log in the project's `Library` directory during Editor Play or in `Application.persistentDataPath` on Android. At 512 KiB the next write rotates the file to `G2-Test.log.1` and opens a new log. One previous file is retained.

## Device page

The fifth All-in-One tab appears when **Calibration** or **Device Diagnostics** is enabled under **SiNGRAY > G2 Settings > Device**. In an upgraded All-in-One scene both options are available by default. Apply and save to change them. The standalone Key Input example keeps its original layout. Device is part of All-in-One and uses the same APK.

1. Select **Diagnostics**. Check the SDK and app versions, connection, firmware, tracked head and hands, recent stream rates, requests and last error. Use **Previous** and **Next** for more rows. For camera history, first open a stream on **Camera**, wait for frames and return here. Leaving Camera stops its requests. **Last seen** shows a past measurement.
2. Select **Calibration** and use **Model -** or **Model +** to choose RGB 480p, 720p or 1080p, ToF, Fisheye, Fisheye PDM, Fisheye SEUCM or Stereo display. Wait for G2 readiness, choose **Read** and inspect the values. Availability depends on the device. The Editor does not generate factory data. There is no 4K calibration selection.
3. Use **Export JSON** for the active section. A calibration export requires a successful read matching the selected model. Check the displayed path after saving. Android uses the app's local `G2/Diagnostics` and `G2/Calibration` folders. See [report fields and storage](API.md#observe-device-and-frame-events).

Use a hand ray or, with **Key Input** enabled, turn the dial or press Volume Up or Down to move the highlight. Press Confirm to activate the selected control. A short Back press leaves Device for the next available page. On other pages with hand tracking enabled, hold Back for at least 0.6 seconds and release to cycle. Without hand tracking a short Back press cycles pages. Android can intercept physical buttons.

## Find the camera sample code

Open Camera Viewer, enter Play and enable RGB. Use **SiNGRAY > Camera Data > Open Viewer Frame Handler** to open the callback in Assets/SiNGRAY/Samples/G2CameraViewer.cs. G2SensorSample.cs demonstrates opening one sensor, subscribing to frames and releasing the stream. In a standard scene, check **RGB**, click **Apply to Scene** and select **G2 RGB** in the Hierarchy.

## G2 Space scan controls

1. Open G2Space. Select Mesh and move slowly around a textured surface. Look for teal triangle edges and a nonzero block count. New viewpoints can trigger updates. The count may stay constant with a stationary headset. Walk around the geometry to check that it remains attached to the room.
2. Switch to Plane and aim the ToF camera at a table or wall. Amber lines trace each boundary. A short segment from its center indicates the normal. Compare the position in both eyes from multiple viewpoints.
3. Fold the panel to see more of the room. Stop the active scan before starting QR Auto or a map action. Confirm that overlays disappear on stop, pause or scene exit.
4. In Editor Play mode, Mesh shows a sample grid. Plane shows two synthetic boundaries. The simulation cannot establish device precision or frame rate.

## Reusable modules

The standard scene uses the same prefabs available under **SiNGRAY > Feature Prefabs**. Its checklist manages linked instances under **G2 Features**. Use each example's own controls. Bind camera modules to a RawImage with **Preview** or access the service from code. The two native detector modules require known widths. The optional QR Auto implementation is in Space.

## Hand

Confirm one rig and a single UI event system. Try far selection, direct manipulation and two-handed interaction. Open the keyboard, type, submit and close it repeatedly. Test cancellation and pause with the keyboard open. The example uses the MRTK keyboard. It does not restore an operating-system keyboard or reproduce the original custom keyboard.

## Camera Viewer

Open **Stream Tips** for receiver instructions. When streaming is unavailable the button shows **View tips**. The **Start RTSP** control becomes available when the scene permits streaming and an RGB or MR view has a recent frame. If the desired control is missing, open **G2 Settings** for that sample scene, enable its feature and apply.

### Receive RGB or MR video

1. Put G2 and the receiving computer on the same trusted network. In Camera Viewer or All-in-One > Camera, open **RGB** or **MR** and wait for an image. Press **Start RTSP**. If both views have a recent frame, the viewer selects MR. Close MR before starting RTSP to select RGB.
2. Copy the full address displayed by G2 **after Start RTSP**. A new configuration first tries `rtsp://<G2-IP>:8555/stream/0`. Older scenes use their saved preferred port. If a port is busy and fallback is enabled, G2 can use a higher port for this session. Use the displayed address, including that port. A listening server waits for a player to request video.
3. In desktop VLC, open **Tools > Preferences > Input / Codecs**. Under **Live555 stream transport**, select **RTP over RTSP (TCP)** and save. Choose **Media > Open Network Stream**, paste the address and click **Play**. On builds with different preference labels, launch VLC with `vlc --rtsp-tcp "rtsp://<G2-IP>:8555/stream/0"`. Use the address from step 2.
4. To use FFplay, replace the URL in the command below with the displayed address. Verify a moving subject in the player and an advancing sent-frame count on G2.

~~~sh
ffplay -rtsp_transport tcp "rtsp://<G2-IP>:8555/stream/0"
~~~

Press **Stop RTSP** to end the session. Closing the source view, stopping all views or leaving the Camera page also stops its stream. If a player stays blank, check that the source still has fresh frames, the address is reachable and TCP transport is selected.

The stream has no authentication or transport encryption. Any client that can reach the listening address can request the camera or MR image. Use a trusted network, get permission to share the scene and close the stream after testing. The MR stream also shows composited virtual content.

### Check camera frames and recording

Start with RGB at 720p and grant camera access. Confirm a changing image, then add depth and infrared one at a time. Close just one panel and check the other views. The final camera reader should unsubscribe when the last relevant view closes. Press Stop all twice, pause, resume and request a stream again. Pausing does not automatically restart capture.

- Use RGBD to pick a pixel with valid depth. A marker is hidden when no reliable sample is available. The cloud can switch to a sampled RGBD representation during shared ToF use.
- Fisheye tiles use independent channel indices. A device may expose fewer than four. Stop or retry one tile without stopping the others.
- MR uses an RGB viewpoint to composite virtual geometry. It does not copy either eye's framebuffer. Verify alignment and occlusion assumptions on hardware. The sample adds no real-world occlusion.
- Record saves silent MJPEG AVI. The capture source is selected in MR, RGB, RGBD order and remains fixed during that recording. Check the saved file after stopping, pausing and closing the source.
- Switch RGB sizes only when no sharing client or recording is active. Wait for new frames before switching again. Avoid switching directly from 4K to 320x240 in custom code. This transition caused a native crash in an earlier build.

## Space

The Space panel shows a hint for the current scan. Mesh and Plane use alternative scan modes. Stop the active scan before starting the other mode, tag detection or QR Auto. A scan shares depth resources with ToF Depth, ToF IR, RGBD and Point Cloud. Release conflicting consumers before requesting the next mode. Independent views such as RGB and hand input can remain active where the device supports the combination.

Print [page two of the target sheet](G2-Targets.pdf) at 100 percent on A4. Check the outer QR symbol width, excluding the margin. The reference is 16 cm. Expect G2 SPACE 01. Select QR Fixed for known width or QR Auto for an estimate. Use page one for 36h11 ID 0. The four detector choices are exclusive. Stop the current mode or select another one after the brief switch delay. Other readouts are independent.

Auto uses one flat, stationary QR and a 5 by 5 depth grid. It requires at least 16 consistent points across all four quadrants and two agreeing observations. The displayed count measures consistency. It cannot reveal a systematic calibration offset. Check the outline from several angles. Use a known-size target if accuracy matters. A read-only message means there is text but no accepted 3D pose. An RGB timeout releases the request. Select Auto again to retry.

Stop Mesh or Plane before saving or loading and wait for scanning to stop. **Map** toggles map visibility. Leave it on to use **Save** and **Load**. Saving creates a local map candidate and places a reference pin 1.25 m ahead of the head at request time. This is not a surface measurement. Load requires a second tap within five seconds, stops detection and resets tracking. Look around the same place. Check the restored pin against the physical reference. After pause or panel disable, reload to confirm alignment. Never treat file creation alone as successful relocalization.

## Scope

This delivery includes the five MRTK 3 scenes listed above. IRToWorld has script coverage only. Scan overlays are opt-in. The RTSP example serves RGB or MR video. Legacy application menus, privileged settings, remote RTSP playback and the full legacy recording and speech stacks remain outside these examples.
