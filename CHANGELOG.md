# SiNGRAY G2 Unity XR SDK change log

## 0.1.0-preview.33

See the [source guide](Source/README.md) for the selected installer, Unity XR, MRTK 3 and sample files.

### Installation

- Fresh MRTK 3 installations request `com.unity.xr.hands` 1.4.0 from the Unity Registry. The installer no longer includes the XR Hands tarball. Make sure the editor can reach the registry when the package is missing from the local cache.
- Projects with a compatible direct XR Hands dependency can keep it. Preserve any referenced archive while upgrading. A preview.32 project with unchanged SDK files may already report that it is ready.
- The [quick start](Documentation/QuickStart.md) covers TGZ verification, new projects and upgrades. The [integration guide](Documentation/Integration.md#dependency-resolution) explains how to resolve packages and review existing projects.

### Features carried forward from preview.32

The installer changes in preview.33 leave all six SDK payload archives unchanged. Check the installer version in Package Manager. The Device page and the diagnostic JSON report the runtime version, `0.1.0-preview.32`.

- The MRTK 3 checklist includes Calibration and Device Diagnostics alongside the earlier 15 feature prefabs. The All-in-One **Device** page provides eight calibration choices and JSON export for available device profiles or diagnostic reports.
- The 4K camera mode remains available for imaging. No 4K calibration profile is supplied.
- The sample builder provides individual Hand, Camera Viewer, Space and Key Input scenes plus the combined All-in-One scene.

### Compatibility

The runtime baseline remains Unity 2022.3.62f3, URP 14, Android ARM64 and MRTK 3.0.0. Keep legacy MRTK 2.8.3 projects separate. Check the [validation guide](Documentation/Validation.md) for device tests, resource limits and native library alignment. This preview does not establish G2 hardware acceptance or full 16 KB page-size compatibility.

[Releases](https://github.com/HMS-Unity/SINGRAY_G2_UnityXR/releases) · [Upgrade a previous installer](Documentation/QuickStart.md#upgrade-a-previous-installer) · [Original Native SDK repository](https://github.com/HMS-Unity/SiNGRAY_G2_NativeSDK)
