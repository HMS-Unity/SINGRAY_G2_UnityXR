using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Singray.G2
{
    public enum G2CalibrationKind { Rgb480, Rgb720, Rgb1080, ToF, Fisheye, FisheyePdm, FisheyeSeucm, StereoDisplay }

    /// <summary>One native camera model. Coordinates and array order are unchanged from the device.</summary>
    [Serializable]
    public sealed class G2CalibrationRecord
    {
        [SerializeField] int cameraIndex, modelIndex, width, height;
        [SerializeField] string model;
        [SerializeField] string[] intrinsicFields;
        [SerializeField] double[] intrinsics, rotation, translation;

        public int CameraIndex => cameraIndex;
        public int ModelIndex => modelIndex;
        public int Width => width;
        public int Height => height;
        public string Model => model;
        public IReadOnlyList<string> IntrinsicFields => Array.AsReadOnly(intrinsicFields);
        public IReadOnlyList<double> Intrinsics => Array.AsReadOnly(intrinsics);
        /// <summary>Native 3 by 3 matrix in row-major order.</summary>
        public IReadOnlyList<double> Rotation => Array.AsReadOnly(rotation);
        public IReadOnlyList<double> Translation => Array.AsReadOnly(translation);

        static readonly string[] Pdm = { "fx", "fy", "cx", "cy", "k1", "k2", "p1", "p2", "k3", "width", "height" };
        static readonly string[] Unified = { "fx", "fy", "cx", "cy", "xi", "width", "height" };
        // The extended ABI provides eight values in native order and separate image dimensions.
        static readonly string[] Extended = { "K[0]", "K[1]", "K[2]", "K[3]", "K[4]", "K[5]", "K[6]", "K[7]" };

        internal G2CalibrationRecord(int camera, string type, double[] k, API.ctransform pose,
            int index = 0, int imageWidth = 0, int imageHeight = 0)
        {
            if (type != "PDM" && type != "Unified" && type != "SEUCM")
                throw new InvalidDataException("Unknown calibration model");
            if (camera < 0 || index < 0) throw new InvalidDataException("Invalid camera or model index");
            cameraIndex = camera;
            modelIndex = index;
            model = type;
            intrinsicFields = type == "PDM" ? Pdm : type == "Unified" ? Unified : Extended;
            intrinsics = CopyFinite(k, intrinsicFields.Length, "intrinsics");
            rotation = CopyFinite(pose.rotation, 9, "rotation");
            translation = CopyFinite(pose.translation, 3, "translation");
            if (type != "SEUCM")
            {
                if (k[0] <= 0 || k[1] <= 0) throw new InvalidDataException("Invalid focal length");
                width = Dimension(k[k.Length - 2]);
                height = Dimension(k[k.Length - 1]);
            }
            else
            {
                if (Array.TrueForAll(k, value => value == 0)) throw new InvalidDataException("Empty SEUCM model");
                width = Dimension(imageWidth);
                height = Dimension(imageHeight);
            }
            if (Math.Max(width, height) >= 3840 && Math.Min(width, height) >= 2160)
                throw new InvalidDataException("Unsupported calibration size");
            ValidateRotation(rotation);
        }

        static int Dimension(double value)
        {
            if (value < 1 || value > int.MaxValue || value != Math.Truncate(value))
                throw new InvalidDataException("Invalid calibration dimensions");
            return (int)value;
        }

        static double[] CopyFinite(double[] values, int count, string name)
        {
            if (values == null || values.Length != count ||
                Array.Exists(values, v => double.IsInfinity(v) || double.IsNaN(v)))
                throw new InvalidDataException("Invalid " + name);
            return (double[])values.Clone();
        }

        static void ValidateRotation(double[] r)
        {
            // Allow small rounding errors. Reject a collapsed, sheared or reflected basis.
            for (int i = 0; i < 9; i += 3)
                for (int j = i; j < 9; j += 3)
                {
                    double dot = r[i] * r[j] + r[i + 1] * r[j + 1] + r[i + 2] * r[j + 2];
                    if (!(Math.Abs(dot - (i == j ? 1 : 0)) < 0.01))
                        throw new InvalidDataException("Invalid rotation matrix");
                }
            double det = r[0] * (r[4] * r[8] - r[5] * r[7]) + r[1] * (r[5] * r[6] - r[3] * r[8])
                       + r[2] * (r[3] * r[7] - r[4] * r[6]);
            if (det <= 0) throw new InvalidDataException("Invalid rotation handedness");
        }

        internal void AppendLines(List<string> lines)
        {
            static string N(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
            string Row(double[] v, int i) => N(v[i]) + "  " + N(v[i + 1]) + "  " + N(v[i + 2]);
            lines.Add($"Camera {cameraIndex} / Model {modelIndex} / {model} / {width} x {height}");
            int count = model == "SEUCM" ? intrinsics.Length : intrinsics.Length - 2;
            string Field(int i) => intrinsicFields[i] + " " + N(intrinsics[i]);
            for (int i = 0; i < count; i += 2)
                lines.Add(Field(i) + (i + 1 < count ? "    " + Field(i + 1) : ""));
            for (int i = 0; i < 3; ++i) lines.Add("R" + i + "   " + Row(rotation, i * 3));
            lines.Add("T    " + Row(translation, 0));
        }
    }

    /// <summary>Manual read of one device calibration profile on the Unity main thread.
    /// A failed read discards the previous snapshot. This service never starts a sensor.</summary>
    public sealed class G2Calibration
    {
        [Serializable]
        class Snapshot
        {
            public string kind, readUtc;
            public string coordinates = "Native device frame, row-major rotation, original translation units";
            public G2CalibrationRecord[] records;
        }

        [Serializable]
        sealed class TimedSnapshot : Snapshot
        {
            public int imuFisheyeShiftUs;
        }

        readonly G2SdkManager owner;
        public G2CalibrationKind? Kind { get; private set; }
        public int? ImuFisheyeShiftUs { get; private set; }
        public IReadOnlyList<G2CalibrationRecord> Records { get; private set; }
        public string Status { get; private set; }
        public string Summary { get; private set; }
        public string Json { get; private set; }
        public string[] Lines { get; private set; }

        public G2Calibration(G2SdkManager owner)
        {
            this.owner = owner ? owner : throw new ArgumentNullException(nameof(owner));
            Clear();
        }

        public void Clear()
        {
            Kind = null;
            ImuFisheyeShiftUs = null;
            Records = Array.Empty<G2CalibrationRecord>();
            Lines = Array.Empty<string>();
            Json = Summary = string.Empty;
            Status = "Not read";
        }

        /// <summary>Reads the selected factory profile independently of the current stream resolution.</summary>
        public bool TryRead(G2CalibrationKind kind)
        {
            Clear();
            if ((uint)kind > (uint)G2CalibrationKind.StereoDisplay) return Fail("Unknown calibration profile");
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (!owner || G2SdkManager.Active != owner || !owner.isActiveAndEnabled || !Application.isFocused)
                    return Fail("G2 manager inactive");
                if (G2PlaneScanner.Changing || Singray.Foundation.XvSpatialMeshManager.TransitionPending ||
                    (owner.Spatial?.MapTransition ?? false))
                    return Fail("Wait for the tracking change to finish");
                if (owner.DeviceState != G2DeviceState.Ready) return Fail("Waiting for G2");
                var device = SingrayG2Manager.Instance;
                if (!device || device.IsSimulation || !device.IsSdkReady) return Fail("Waiting for G2");
                return ReadNative(kind);
            }
            catch (InvalidDataException e) { return Fail(e.Message); }
            catch (Exception e) { return Fail("Read failed / " + e.GetType().Name); }
#else
            return Fail("G2 device required");
#endif
        }

        bool Fail(string message)
        {
            Clear();
            Status = message;
            return false;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        bool ReadNative(G2CalibrationKind kind)
        {
            const string unavailable = "Calibration unavailable";
            switch (kind)
            {
                case G2CalibrationKind.Rgb480:
                case G2CalibrationKind.Rgb720:
                case G2CalibrationKind.Rgb1080:
                    API.rgb_calibration rgb = default;
                    if (!API.readRGBCalibration(ref rgb)) return Fail(unavailable);
                    return Publish(kind, new[] { SelectRgb(kind, rgb) });
                case G2CalibrationKind.ToF:
                    API.pdm_calibration tof = default;
                    if (!API.readToFCalibration(ref tof)) return Fail(unavailable);
                    return Publish(kind, new[] { new G2CalibrationRecord(0, "PDM", tof.intrinsic.K, tof.extrinsic) });
                case G2CalibrationKind.Fisheye:
                    API.stereo_fisheyes pair = default;
                    int shift = 0;
                    if (!API.readStereoFisheyesCalibration(ref pair, ref shift) ||
                        pair.calibrations?.Length != 2) return Fail(unavailable);
                    var unified = new G2CalibrationRecord[2];
                    for (int i = 0; i < unified.Length; ++i)
                    {
                        var c = pair.calibrations[i];
                        unified[i] = new G2CalibrationRecord(i, "Unified", c.intrinsic.K, c.extrinsic);
                    }
                    return Publish(kind, unified, shift);
                case G2CalibrationKind.FisheyePdm:
                case G2CalibrationKind.StereoDisplay:
                    API.stereo_pdm_calibration stereo = default;
                    bool ok = kind == G2CalibrationKind.FisheyePdm
                        ? API.readStereoFisheyesPDMCalibration(ref stereo)
                        : API.readStereoDisplayCalibration(ref stereo);
                    if (!ok || stereo.calibrations?.Length != 2) return Fail(unavailable);
                    var pdm = new G2CalibrationRecord[2];
                    for (int i = 0; i < pdm.Length; ++i)
                    {
                        var c = stereo.calibrations[i];
                        pdm[i] = new G2CalibrationRecord(i, "PDM", c.intrinsic.K, c.extrinsic);
                    }
                    return Publish(kind, pdm);
                case G2CalibrationKind.FisheyeSeucm:
                    if (!XvXR.Foundation.XvFisheyeCalibration.TryReadSeucm(out var cameras, out _, out var error))
                        return Fail(error ?? unavailable);
                    var extended = new G2CalibrationRecord[cameras.Length];
                    for (int i = 0; i < extended.Length; ++i)
                    {
                        var c = cameras[i];
                        var pose = new API.ctransform { rotation = c.rotation, translation = c.translation };
                        extended[i] = new G2CalibrationRecord(c.cameraIndex, "SEUCM", c.intrinsic, pose,
                            c.modelIndex, c.width, c.height);
                    }
                    return Publish(kind, extended);
                default:
                    return Fail(unavailable);
            }
        }
#endif

        static G2CalibrationRecord SelectRgb(G2CalibrationKind kind, API.rgb_calibration rgb)
        {
            API.pdm profile;
            int w, h;
            switch (kind)
            {
                case G2CalibrationKind.Rgb480: profile = rgb.intrinsic480; w = 640; h = 480; break;
                case G2CalibrationKind.Rgb720: profile = rgb.intrinsic720; w = 1280; h = 720; break;
                case G2CalibrationKind.Rgb1080: profile = rgb.intrinsic1080; w = 1920; h = 1080; break;
                default: throw new InvalidDataException("Unsupported RGB profile");
            }
            var result = new G2CalibrationRecord(0, "PDM", profile.K, rgb.extrinsic);
            if (result.Width != w || result.Height != h)
                throw new InvalidDataException("RGB calibration size mismatch");
            return result;
        }

        bool Publish(G2CalibrationKind kind, G2CalibrationRecord[] records, int? shift = null)
        {
            if (records == null || records.Length == 0) return Fail("No camera models");
            Snapshot snapshot = shift.HasValue ? new TimedSnapshot { imuFisheyeShiftUs = shift.Value } : new Snapshot();
            snapshot.kind = kind.ToString();
            snapshot.readUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            snapshot.records = records;
            var lines = new List<string> { "Native coordinates / R row-major" };
            if (shift.HasValue) lines.Add("IMU to fisheye shift   " + shift.Value + " us");
            foreach (var record in records) record.AppendLines(lines);
            Json = JsonUtility.ToJson(snapshot, true);
            Lines = lines.ToArray();
            Kind = kind;
            ImuFisheyeShiftUs = shift;
            Records = Array.AsReadOnly(records);
            Summary = kind + " / " + (records.Length == 1
                ? records[0].Width + " x " + records[0].Height
                : records.Length + " models");
            Status = "Read complete";
            return true;
        }

        /// <summary>Writes the last validated snapshot to the application's local G2/Calibration folder.</summary>
        public bool TryExport(out string path)
        {
            path = null;
            if (!Kind.HasValue || string.IsNullOrEmpty(Json))
            {
                Status = "Read a calibration first";
                return false;
            }
            string temporary = null;
            try
            {
#if UNITY_EDITOR
                string root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "G2Exports");
#else
                string root = Application.persistentDataPath;
#endif
                if (string.IsNullOrEmpty(root)) throw new IOException();
                string folder = Path.Combine(root, "G2", "Calibration");
                Directory.CreateDirectory(folder);
                string id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                string output = Path.Combine(folder, Kind.Value + "-" + id + "-" + Guid.NewGuid().ToString("N") + ".json");
                temporary = output + ".tmp";
                File.WriteAllText(temporary, Json);
                File.Move(temporary, output);
                path = output;
                Status = "Saved to G2/Calibration";
                return true;
            }
            catch (Exception e)
            {
                if (temporary != null)
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                Status = "Export failed / " + e.GetType().Name;
                return false;
            }
        }
    }
}
