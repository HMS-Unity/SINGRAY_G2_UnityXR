# G2 API guide | 0.1.0-preview.33

## Read device calibration

In **SiNGRAY > G2 Settings > Device**, enable **Calibration**, apply and save. In a standard scene, attach the component below to an active GameObject and bind a UI button to `Read720`. The call runs once on the Unity main thread. It does not open or change a stream. The optional [Device page](Samples.md#device-page) offers the same operation.

~~~~csharp
using Singray.G2;
using UnityEngine;

public sealed class CalibrationExample : MonoBehaviour
{
    public void Read720()
    {
        var manager = G2SdkManager.Active;
        if (!manager || manager.DeviceState != G2DeviceState.Ready) return;
        var service = manager.Calibration;
        if (!service.TryRead(G2CalibrationKind.Rgb720))
        {
            Debug.LogWarning(service.Status);
            return;
        }
        var lens = service.Records[0];
        Debug.Log($"{lens.Model} {lens.Width} x {lens.Height}  fx {lens.Intrinsics[0]}");
    }

    public void SaveLastRead()
    {
        var manager = G2SdkManager.Active;
        if (!manager || manager.DeviceState != G2DeviceState.Ready) return;
        if (manager.Calibration.TryExport(out var path)) Debug.Log(path);
        else Debug.LogWarning(manager.Calibration.Status);
    }
}
~~~~

| `G2CalibrationKind` | Expected result |
| --- | --- |
| `Rgb480`, `Rgb720`, `Rgb1080` | One PDM profile at 640 x 480, 1280 x 720 or 1920 x 1080. Profile selection is independent of the live stream. |
| `ToF` | One ToF PDM record. |
| `Fisheye` | Two Unified records and `ImuFisheyeShiftUs` in microseconds. |
| `FisheyePdm` | Two PDM records in device order. |
| `FisheyeSeucm` | Available camera and model indices with eight native values, `K[0]` through `K[7]`. Dimensions are separate. |
| `StereoDisplay` | Two display PDM records in device order. |

Check `Kind`, `Records`, `Summary`, `Status`, `Lines` or `Json` after a successful read. A failed read discards the prior snapshot. Wait for tracking changes to finish and retry when the device is ready. Re-read after reconnection. Use `Clear()` to release cached results. Availability depends on hardware and firmware. The Editor returns a device-required status.

Pair `IntrinsicFields` with `Intrinsics`. PDM order is `fx, fy, cx, cy, k1, k2, p1, p2, k3, width, height`. Unified order is `fx, fy, cx, cy, xi, width, height`. `Rotation` is a row-major 3 by 3 matrix. `Translation` is a three-element vector in original device units. Preserve the native coordinates and use the original sensor pixels before any preview flip. Keep factory parameters separate from the Unity frame pose.

For [RGB frames](#read-an-rgb-frame), check `frame.HasIntrinsics` and compare actual dimensions with the selected profile. Positive focal lengths alone cannot establish accuracy. `Intrinsics` holds `fx, fy, cx, cy`, `Distortion` holds `k1, k2, p1, p2` and `DistortionK3` holds `k3`. `ExtrinsicPosition` and `ExtrinsicRotation` are converted offsets. 4K frames keep the image, timestamp and pose. They have `HasIntrinsics == false`, zero lens parameters and neutral extrinsic fields. Use matching 720p or 1080p data for calibrated work.

The module offers `ReadCalibration(profile)` and `ExportJson()`. Bind **On Value** for status changes. Use the service methods above to check success or obtain the output path. The underlying readers remain available in `Assets/XRFoundation/Core/Sdk/Xslam/Scripts/API.cs` and the fisheye helper.

| Device data | Reader | Output type |
| --- | --- | --- |
| RGB | `API.readRGBCalibration` | `API.rgb_calibration` |
| ToF | `API.readToFCalibration` | `API.pdm_calibration` |
| Stereo fisheye | `API.readStereoFisheyesCalibration` | `API.stereo_fisheyes` and IMU time shift in microseconds |
| Stereo fisheye PDM | `API.readStereoFisheyesPDMCalibration` | `API.stereo_pdm_calibration` |
| Extended fisheye | `XvXR.Foundation.XvFisheyeCalibration.TryReadSeucm` | SEUCM records by camera and model, camera count and error text |
| Display | `API.readDisplayCalibration` or `API.readStereoDisplayCalibration` | `API.pdm_calibration` or `API.stereo_pdm_calibration` |

Model availability and numerical accuracy require device checks. A method in the API index or an exported native function alone cannot confirm either.

## Observe device and frame events

Enable **Device Diagnostics** to observe firmware, tracking and stream statistics. Add this example to the same scene as the manager. Enable RGB separately for frame callbacks.

~~~~csharp
using Singray.G2;
using UnityEngine;

public sealed class DeviceExample : MonoBehaviour
{
    G2SdkManager manager;
    public double LastRgbTimestamp { get; private set; }

    void OnEnable()
    {
        manager = G2SdkManager.Active;
        if (!manager) return;
        manager.StateChanged += State;
        manager.ErrorOccurred += Error;
        manager.CameraFrameArrived += Frame;
        State(manager.DeviceState);
    }

    void OnDisable()
    {
        if (!manager) return;
        manager.StateChanged -= State;
        manager.ErrorOccurred -= Error;
        manager.CameraFrameArrived -= Frame;
    }

    void State(G2DeviceState state) => Debug.Log(state);
    void Error(string message) => Debug.LogWarning(message);

    void Frame(SingrayG2SensorStream stream, SingrayG2CameraFrame frame)
    {
        if (stream == SingrayG2SensorStream.Rgb && frame.Texture)
            LastRgbTimestamp = frame.Timestamp;
    }

    public void SaveReport()
    {
        if (!manager) return;
        if (manager.Diagnostics.TryExport(out var path)) Debug.Log(path);
        else Debug.LogWarning(manager.Diagnostics.Status);
    }
}
~~~~

- `DeviceState` reports `Stopped`, `Starting`, `Connected`, `Ready`, `Disconnected`, `Paused`, `Simulated` or `Faulted`. `IsReady` includes simulation. Require `Ready` for device calibration. `DeviceConnected` and `DeviceDisconnected` report observed attachment changes. `Initialized` fires on entry to Ready or Simulated and can repeat after resume. Read current state on subscription.
- Connection polling normally runs every 250 ms. Initial detection allows eight seconds. A probe exception delays the next check by two seconds. A scan or map transition may defer loss detection for up to six seconds. The native service owns USB recovery. Release application-owned readers on pause or loss and wait for readiness and fresh timestamps before use.
- `CameraFrameArrived` observes the active product feed. Subscribing never opens a camera. Use `G2FisheyeChannel` to read independent fisheye channels. Inspect `Diagnostics.Lines`, `LastError` and `Json`. `ErrorOccurred` provides selected SDK error summaries. Check individual operation results as well.
- Rates count observed timestamp changes for RGB, depth, IR and supported fisheye channels. A reading needs at least 0.8 seconds. After 1.5 seconds without a fresh frame the last rate is historical. A request is not evidence of delivery. Sample panels own their own requests.
- `TryExport(out string path)` writes local JSON under `Application.persistentDataPath/G2/Diagnostics` or `G2/Calibration` on Android. Editor diagnostics use `<project>/G2Exports/G2/Diagnostics`. The report contains device model, firmware when available, SDK and app versions, status, tracking flags, requests, stream statistics and up to 20 recent events. Images, raw logs, typed input and calibration values are excluded. A separate calibration export contains factory data. Review files before sharing.

## Serve an RGB or MR texture over RTSP

Use the SDK component `Singray.G2.G2RtspStream` in a G2 scene. Set its `source` to `G2RtspSource.Rgb` or `G2RtspSource.MrCapture`, then call `StartStreaming()`. Read `Url`, `Status`, `ReceiverCount` and `SentFrames` to display progress. Stop with `StopStreaming()`. The component releases the listener and its shared feature request on stop. The default setting leaves the service stopped until the application starts it.

Read `stream.BoundPort` and `stream.Url` after `StartStreaming()` succeeds. `BoundPort` is zero while stopped. The serialized `port` field is the preferred port. New configurations use 8555. Existing serialized values, including 8554, remain valid. With `allowPortFallback = true` (the default), an address-in-use error tries the next port. There are at most ten consecutive attempts including the preferred port, capped at 65535. Other errors stop the attempt. Set `allowPortFallback = false` when a receiver requires a fixed port.

The optional Camera Viewer uses `G2RtspSource.External` and submits the displayed image through `SetFrame`. Its RTSP button uses the MR view when a composited frame is available, otherwise RGB. The player connects to the displayed G2 address. The stream carries video-only JPEG over RTP interleaved on RTSP/TCP. Initial encoding settings are 8 frames per second and JPEG quality 65. Encoded frames fit within a 640-pixel long edge. The camera capture resolution can be higher. On a LAN bind address, reachable clients can connect without credentials. Use a trusted network for camera or MR images.

The component reports `ReceiverCount` for clients that started playback and `SentFrames` for outgoing frame transmissions. Check decoded pictures on the receiving player when testing end-to-end delivery. See [Samples.md](Samples.md#receive-rgb-or-mr-video).

## Trace a key input

Install the MRTK 3 samples and open **Key Input** from **SiNGRAY > Build Samples**, or select **Keys** in All-in-One. The panel labels events from its on-screen controls **Virtual**, Editor simulation **SDK Sim** and the physical listener **Device**. The default device mapping covers Confirm, Back, VolumeUp, VolumeDown and both dial directions. KnobButton and Adjustment require a device-specific binding for physical input. Inspect the optional panel implementation in `Assets/SiNGRAY/Samples/G2KeyPanel.cs`. Its test events and UI belong to the sample. Applications can keep their existing public key-input bindings.

## Read an RGB frame

In a standard scene, open **SiNGRAY > G2 Settings**, enable **RGB** and click **Apply to Scene**. Under **G2 Features**, select **G2 RGB**. Assign a UI RawImage to its **Preview** field, or read frames in your own component as below. If your component owns the image, leave the prefab's Preview empty. The enabled module owns its stream request and shares frames from the scene manager.

~~~~csharp
using Singray.G2;
using UnityEngine;
using UnityEngine.UI;

public sealed class RgbPreview : MonoBehaviour
{
    [SerializeField] RawImage image;

    void Update()
    {
        var manager = G2SdkManager.Active;
        if (!image || !manager || manager.gameObject.scene != gameObject.scene ||
            !manager.Cameras.TryGetFrame(G2Feature.Rgb, out var frame))
            return;

        image.texture = frame.Texture;
        image.uvRect = G2CameraFeatures.PreviewUv(G2Feature.Rgb);
    }
}
~~~~

The frame exposes a borrowed Unity texture. Use frame.Width and frame.Height for the actual image dimensions and frame.Timestamp to identify fresh frames. PreviewUv controls display orientation. The original sensor pixel coordinates still apply to RGBD queries. With samples omitted, **SiNGRAY > Camera Data > Open RGB Frame API** and **Select RGB Prefab** remain available.

The optional Camera Viewer sample owns its own stream lifecycle. Press **RGB** in its panel and use **SiNGRAY > Camera Data > Open Viewer Frame Handler** to inspect G2CameraViewer.OnFrame. Filter CameraFrameArrived by SingrayG2SensorStream.Rgb if you need an additional listener, and unsubscribe on disable.

## Feature prefab instances

The G2StandardScene component on **G2 Features** exposes PlacedModules, an ordered read-only list of the window's instances indexed by G2Feature. An unused slot is null. A disabled instance retains its bindings. G2FeatureModule.Feature identifies the request and G2FeatureModule.Manager resolves to the active manager in that scene during its enabled lifetime. Read IsRequested or Status on the manager to inspect the combined scene requests, including features that the application requests directly.

## Scan data in the MRTK 3 track

In the standard scene, select **Plane Detection** and apply. Assign its G2 SDK Manager to this component. Subscribe on the main thread and detach on disable. The prefab already requests the scan.

~~~csharp
using Singray.G2;
using UnityEngine;

public sealed class PlaneReader : MonoBehaviour
{
    [SerializeField] G2SdkManager manager;

    void OnEnable()
    {
        manager.Geometry.PlanesChanged += ReadPlanes;
        ReadPlanes();
    }

    void ReadPlanes()
    {
        foreach (var surface in manager.Geometry.Planes)
            Debug.Log($"{surface.Id} {surface.Center} {surface.Normal} {surface.Boundary.Count}");
    }

    void OnDisable()
    {
        if (!manager) return;
        manager.Geometry.PlanesChanged -= ReadPlanes;
    }
}
~~~

- For mesh scanning use G2Feature.MeshScan, manager.Geometry.MeshesChanged and manager.Geometry.Meshes. The read-only dictionary maps block identifiers to borrowed Unity triangle meshes. Copy vertices and indices before the next update if you need to retain a snapshot. Never destroy or mutate a borrowed mesh.
- G2DetectedPlane exposes Id (opaque, possibly empty), Center (mean of boundary vertices), Normal (unit vector) and Boundary (ordered vertices without a duplicated closing point). Plane detection polls ToF approximately once per second. A missing or rejected frame clears the previous list.
- Both events have no parameters. Read the current collection in the callback, including when it becomes empty. The prefab On Value event reports changes in status or count. Request state and live observations are separate. Check manager.Status(feature) and collection counts.
- Positions are in meters relative to cameraOptions.trackingOrigin or the main camera parent. Use origin.TransformPoint for world positions and origin.TransformDirection for normals. Keep the origin at unit scale. Coordinates already include the SDK to Unity handedness conversion.
- The Core source index covers the shared Core only. The scan facade ships under Assets/SiNGRAY/Features.

Use the Unity main thread for the operations below. The product facade is Singray.G2.SingrayG2Manager.Instance. Check IsSdkReady before starting work and IsSimulation before interpreting results. Auto selects simulation outside an Android player. Mode changes recreate the backend. Release owned streams before calling SetRuntimeMode.

[API-Index.csv](API-Index.csv) lists public and protected Core source declarations for the Android configuration. It includes low-level bindings and legacy types for lookup. It is not a supported-call whitelist. The declaration column is normalized for comparison and is not paste-ready code. Prefer the product facade and the managers below. Native export availability, permissions and actual device support are separate checks.

## Scene service API

Use Singray.G2.G2SdkManager.Active after scene initialization. SetFeature(G2Feature.Rgb, true) requests RGB and SetFeature(G2Feature.Rgb, false) releases that direct request. IsRequested includes enabled module requests. Status describes the current state. For a managed service, read its outputs instead of starting another reader on the product facade.

- Keys exposes the existing SingrayKeyInput. Subscribe and unsubscribe symmetrically.
- Cameras.GetTexture(feature) returns a borrowed texture or null. G2CameraFeatures.PreviewUv supplies the display mapping. TryGetFrame provides original frame dimensions and timestamps. For RGBD call TryGetRgbPixelWorldPosition with an original RGB pixel. The managed result is already in world space. Points up to PointCount are borrowed world-space cloud samples. TrySetAutoFocus returns request acceptance only.
- Spatial.TryGetDetection(out var tag) yields a fresh result containing Mode, Id, Text, Confidence and TrackingPose. Use the tracking origin once. Subscribe to Detected, MapSaved or MapLoaded for notifications. LeftGesture and RightGesture retain the SDK spelling UNKONOW when unavailable. Use SaveMap() and LoadMap(filePath) only after explicit user action. The file must be a supported local map under Application.persistentDataPath.
- On the feature module, On Value supplies a key click name or dial delta, static labels, decoded text, ID or a completed map path according to the feature. Calibration and Device Diagnostics report status changes. A module's Preview accepts a RawImage. Do not destroy borrowed textures.

## RGB, depth and infrared

| Action | API | Caller responsibility |
| --- | --- | --- |
| Choose RGB | ConfigureRgb with SingrayG2RgbSettings | Begin with R1280x720 and wait for the actual frame dimensions |
| Choose ToF | ConfigureTof with SingrayG2TofSettings | Choose the mode before opening the stream |
| Open or close a direct reader | StartSensor, StopSensor, IsSensorRunning | Own one stream per application controller. A running flag does not prove frame arrival |
| Receive frames | CameraFrameArrived | Filter by SingrayG2SensorStream, validate Texture, Width, Height and Timestamp, then unsubscribe on stop |
| Independent fisheye | G2FisheyeChannel(index), Start, Poll, Stop, Dispose | Poll on the main thread. Indices 0 through 3 depend on hardware. Check State and Timestamp |
| Point cloud | StartTofPointCloud, TryGetTofPointCloud, StopTofPointCloud | Consume a fresh array. Coordinate the ToF reader with depth and RGBD |
| Registered point | StartRgbd, TryGetRgbPixelWorldPosition, StopRgbd | Supply a pixel in the original RGB frame. Reject missing depth |

For a minimal owner, see Assets/SiNGRAY/Samples/G2SensorSample.cs in the optional samples. The direct stream names are Rgb, TofDepth, TofInfrared, LeftTrackingCamera, RightTrackingCamera and ComputeCamera. Use G2FisheyeChannel for the four-index API. Do not assume Fisheye2 and Fisheye3 exist in the product enum.

The example displays RGB rotated by 180 degrees. Undo the display UV mapping before querying RGBD. The native adapter already converts the vertical coordinate of the 3D point. In the sample rig, apply the tracking parent once to obtain scene coordinates. Check alignment in a rig with a nonidentity origin before using it for measurement. Never infer pixel validity from a nonempty texture alone.

## Keys, hands and inertial data

- Subscribe to Singray.InputSystem.SingrayKeyInput on the active G2 SDK Manager. Use KeyDown and KeyUp for press state, KeyCancelled to clear held state, KeyClick for one-shot actions and KnobRotated for signed steps. Remove the same handler on disable. Avoid binding a generic click and a per-key UnityEvent to the same command. Exit and selection are application policies.
- StartDeviceEvents and StopDeviceEvents control facade device notifications. Match subscriptions to DeviceEventArrived and AmbientLightChanged. Do not rely on privileged system changes.
- StartImu returns a status. Treat a negative result as unavailable. Poll TryGetImuSample, reject repeated timestamps and nonfinite components, then StopImu.
- Use XR Hands for joint tracking and XvStaticGestureManager.GetCurrentStaticGesture for labels. Unknown or stale input is unavailable. The original enum spelling UNKONOW is retained.

## Tracking and mapping

Use Singray.Foundation.XvTagRecognizerManager for native modes. Add a listener to OnDetectedAprilTagEvent, set Size in meters and call StartTagDetector with RGB_QRCode, RGB_Apriltag or FishEye_Apriltag. Call StopTagDetector and detach the listener on shutdown. Native managers share a session. Do not request incompatible configurations simultaneously. Repeated render callbacks may describe the same observation. Validate the quaternion and position before displaying an outline.

QR Auto is optional sample logic in G2QrDepth. It uses the local ZXing.Net decoder and timestamped RGBD samples. It does not change the native QR API. Treat a decoded payload independently from a valid pose. Do not automatically open payload links. See Samples.md for conditions and limitations.

XvSpatialMapManager.SaveSlamMap returns a candidate path. Wait for onMapSaveCompleteEvent and verify file contents before indexing. LoadSlamMap resets tracking. Get explicit user intent before invoking it. Serialize operations and wait for onMapLoadCompleteEvent, a match for that map and fresh tracking before restoring content. A callback alone does not establish physical alignment. Register and remove static event listeners symmetrically. The Space controller demonstrates extra same-assembly checks. Do not delete a map during a pending operation.

## Recording and cleanup

G2PreviewCapture.Photo saves JPEG. Begin, Push and End write a bounded silent MJPEG AVI. Dispose finalizes the writer. Call Push only for new valid frames of the selected source. Stop before changing dimensions. The Viewer sample saves under G2Captures in Application.persistentDataPath on Android. Keep media private, check storage and obtain permission to capture. This path does not supply the complete legacy recorder suite.

Do not call every imported native symbol directly. In particular, avoid xv_get_sony_tof_image, xslam_stop_skeleton_with_cb and xv_rgb_device_get_rgba unless the exact native provider has been verified. Use the facade for streams and the XR Hands provider for hand lifecycle. Legacy desktop plugin bindings do not establish Android support.
