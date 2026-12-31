using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using UnityEditor;
using UnityEngine;

namespace Singray.NativeXR.Editor
{
    internal static class G2AndroidReview
    {
        internal static void Inspect(G2Review review)
        {
            string id = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            if (string.IsNullOrWhiteSpace(id)) review.Notes.Add("Enter an Android application identifier before building.");
            if (PlayerSettings.Android.useCustomKeystore)
            {
                if (string.IsNullOrWhiteSpace(PlayerSettings.Android.keystoreName) ||
                    string.IsNullOrWhiteSpace(PlayerSettings.Android.keyaliasName))
                    review.Notes.Add("Select a keystore and key alias in Android Publishing Settings.");
                else if (Path.IsPathRooted(PlayerSettings.Android.keystoreName) && !File.Exists(PlayerSettings.Android.keystoreName))
                    review.Notes.Add("The selected signing keystore is missing. Check Android Publishing Settings.");
            }

            const string manifest = "Assets/Plugins/Android/AndroidManifest.xml";
            if (!File.Exists(manifest)) return;
            var permissions = new HashSet<string>();
            var options = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            try
            {
                using var input = XmlReader.Create(manifest, options);
                while (input.Read())
                    if (input.NodeType == XmlNodeType.Element && input.LocalName == "uses-permission")
                        permissions.Add(input.GetAttribute("name", "http://schemas.android.com/apk/res/android"));
            }
            catch (XmlException)
            {
                review.Errors.Add("Fix the Android manifest XML before building.");
                return;
            }
            if (!permissions.Contains("android.permission.CAMERA"))
                review.Notes.Add("Camera permission is missing from the main manifest. Verify the merged manifest before sensor use.");
            if (!permissions.Contains("android.permission.INTERNET"))
                review.Notes.Add("Internet permission is missing from the main manifest. Check the merged manifest for RTSP.");
            if (permissions.Contains("android.permission.MANAGE_EXTERNAL_STORAGE"))
                review.Notes.Add("Review broad storage permissions before distribution. G2 JSON exports use app storage.");
        }

        [MenuItem("SiNGRAY/Diagnostics/Check Android APK", false, 22)]
        internal static void CheckApk()
        {
            string path = EditorUtility.OpenFilePanel("Check G2 ARM64 libraries", "", "apk");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string report = InspectApk(path, out var summary);
                Debug.Log(report);
                EditorUtility.DisplayDialog("G2 Android APK", summary + "\n\nSee the Console for library names.", "Close");
            }
            catch (Exception e) { EditorUtility.DisplayDialog("G2 Android APK", "Cannot inspect APK. " + e.Message, "Close"); }
        }

        internal static string InspectApk(string path, out string summary)
        {
            const string folder = "lib/arm64-v8a/";
            var incompatible = new List<string>();
            var unknown = new List<string>();
            var expected = new HashSet<string>(StringComparer.Ordinal) {
                "libG2NativeXRInput.so", "libG2NativeXRDisplay.so", "liblauncher-calibration.so",
                "libxslam-unity-wrapper.so", "libil2cpp.so"
            };
            int count = 0;
            using var apk = ZipFile.OpenRead(path);
            foreach (var item in apk.Entries)
            {
                if (!item.FullName.StartsWith(folder, StringComparison.Ordinal) ||
                    !item.FullName.EndsWith(".so", StringComparison.Ordinal)) continue;
                ++count;
                expected.Remove(item.Name);
                using var input = item.Open();
                bool? result = CheckLoadSegments(input);
                if (!result.HasValue) unknown.Add(item.Name);
                else if (!result.Value) incompatible.Add(item.Name);
            }
            summary = $"ARM64 folder   {count} libraries\nBelow 16 KB   {incompatible.Count}\nOther format or unreadable   {unknown.Count}\nMissing G2 requirements   {expected.Count}";
            var text = new StringBuilder("[G2 APK] ").AppendLine(summary);
            foreach (var name in expected) text.AppendLine("Missing    " + name);
            foreach (var name in incompatible) text.AppendLine("Check ELF    " + name);
            foreach (var name in unknown) text.AppendLine("Unknown    " + name);
            return text.Append("ELF load segments only. Check ZIP alignment, signing and device behavior separately.").ToString();
        }

        // Read only the header table. Never extract or execute libraries from the selected APK.
        static bool? CheckLoadSegments(Stream stream)
        {
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            byte[] h = reader.ReadBytes(64);
            if (h.Length != 64 || h[0] != 127 || h[1] != 'E' || h[2] != 'L' || h[3] != 'F' ||
                h[4] != 2 || h[5] != 1 || BitConverter.ToUInt16(h, 18) != 183) return null;
            ulong start = BitConverter.ToUInt64(h, 32);
            int size = BitConverter.ToUInt16(h, 54), count = BitConverter.ToUInt16(h, 56);
            if (start < 64 || start > 65536 || size < 56 || size > 256 || count > 512) return null;
            if (reader.ReadBytes((int)start - 64).Length != (int)start - 64) return null;
            bool found = false;
            for (int i = 0; i < count; ++i)
            {
                byte[] block = reader.ReadBytes(size);
                if (block.Length != size) return null;
                if (BitConverter.ToUInt32(block, 0) != 1) continue;
                found = true;
                ulong alignment = BitConverter.ToUInt64(block, 48);
                if (alignment < 16384 || (alignment & (alignment - 1)) != 0 ||
                    (BitConverter.ToUInt64(block, 8) & 16383) != (BitConverter.ToUInt64(block, 16) & 16383)) return false;
            }
            return found ? true : (bool?)null;
        }
    }
}
