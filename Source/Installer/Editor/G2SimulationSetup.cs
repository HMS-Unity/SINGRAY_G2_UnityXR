using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Singray.Install
{
    public sealed partial class G2Installer
    {
        const string ArPackage = "com.unity.xr.arfoundation";
        const string UserSimulation = "Assets/XR/UserSimulationSettings";
        const string EnvironmentList = UserSimulation + "/SimulationEnvironmentAssetsManager.asset";
        const string Preferences = UserSimulation + "/Resources/XRSimulationPreferences.asset";
        const string SeedRecord = "arFoundationSettings";

        // Match the serialized defaults from the pinned AR Foundation 5.0.5 package.
        // Script and prefab identifiers belong to that package. Unity supplies new asset GUIDs locally.
        static string SimulationAsset(string path)
        {
            bool manager = path == EnvironmentList;
            Require(manager || path == Preferences, "Unexpected XR simulation settings path.");
            string script = manager ? "378fb4eec0f59ac4c95c0d5b227aa85e" : "b2f528b98f844ed8b6b2d5fdf90b40e6";
            return ("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!114 &11400000\nMonoBehaviour:\n" +
                "  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: 0}\n" +
                "  m_Enabled: 1\n  m_EditorHideFlags: 0\n" +
                "  m_Script: {fileID: 11500000, guid: " + script + ", type: 3}\n" +
                "  m_Name: " + Path.GetFileNameWithoutExtension(path) + "\n  m_EditorClassIdentifier: \n" +
                (manager ?
                    "  m_EnvironmentPrefabPaths:\n  - Packages/com.unity.xr.arfoundation/Assets/Prefabs/DefaultSimulationEnvironment.prefab\n" +
                    "  m_FallbackAtEndOfList: 1\n" :
                    "  m_EnvironmentPrefab: {fileID: 0}\n" +
                    "  m_FallbackEnvironmentPrefab: {fileID: 7576867131100388943, guid: c7b92c392902f4043a03a64032c02fe1, type: 3}\n" +
                    "  m_EnableNavigation: 1\n"));
        }

        static void EnsureXrFolder(string path)
        {
            Safe(path);
            Safe(path + ".meta");
            if (AssetDatabase.IsValidFolder(path)) return;
            if (!Directory.Exists(path))
            {
                int separator = path.LastIndexOf('/');
                AssetDatabase.CreateFolder(path.Substring(0, separator), path.Substring(separator + 1));
            }
            else AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Require(AssetDatabase.IsValidFolder(path), "Check the XR settings folder " + path);
        }

        // A package reload can invalidate the first CreateAsset call inside AR Foundation.
        // Register both paths before the manifest change, while no package import is running.
        static void PrepareSimulation(JObject record, bool installingAr)
        {
            EnsureXrFolder("Assets/XR");
            EnsureXrFolder(UserSimulation);
            EnsureXrFolder("Assets/XR/Resources");
            if (!installingAr) return;
            var known = AssetDatabase.GetAllAssetPaths();
            var missing = new List<string>();
            foreach (var path in new[] { EnvironmentList, Preferences })
            {
                Safe(path);
                Safe(path + ".meta");
                if (File.Exists(path)) continue;
                if (known.Any(other => other.EndsWith("/" + Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)))
                    continue;
                Require(!File.Exists(path + ".meta") && !Directory.Exists(path),
                    "Restore or review the existing XR settings metadata before installation: " + path);
                missing.Add(path);
            }
            if (missing.Count == 0) return;
            if (missing.Contains(Preferences)) EnsureXrFolder(UserSimulation + "/Resources");
            var created = record[SeedRecord] as JObject ?? new JObject();
            record[SeedRecord] = created;
            foreach (var path in missing)
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(SimulationAsset(path));
                created[path] = new JObject { ["asset"] = Digest(path) };
                SaveRecord(record);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var path in missing)
            {
                string guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
                Require(!string.IsNullOrEmpty(guid) && AssetDatabase.GUIDToAssetPath(guid) == path && File.Exists(path + ".meta"),
                    "Unity could not register the simulation settings before package resolution: " + path);
                created[path]["meta"] = Digest(path + ".meta");
                SaveRecord(record);
            }
            Debug.Log("[G2-INSTALL] Registered " + missing.Count + " XR simulation settings before package resolution.");
        }

        static void ReviewSimulationRemoval(Removal plan)
        {
            var saved = plan.record[SeedRecord] as JObject;
            if (saved == null) return;
            var deps = plan.manifest["dependencies"];
            bool removeAr = plan.removeAr && deps["org.mixedrealitytoolkit.input"] == null;
            if (plan.removeAr && !removeAr)
                plan.stop.Add("Keep dependencies while MRTK Input uses AR Foundation.");
            foreach (var path in new[] { EnvironmentList, Preferences })
            {
                if (saved[path] == null)
                {
                    if (removeAr && File.Exists(path))
                        plan.stop.Add("Keep dependencies for existing XR simulation settings " + path);
                    continue;
                }
                var meta = path + ".meta";
                string assetHash = Digest(path), metaHash = Digest(meta);
                if (removeAr && assetHash != "" && metaHash != "" &&
                    assetHash == (string)saved[path]["asset"] && metaHash == (string)saved[path]["meta"] &&
                    File.ReadAllText(path) == SimulationAsset(path) &&
                    !AssetDatabase.LoadAllAssetsAtPath(path).Any(asset => asset && EditorUtility.IsDirty(asset)))
                {
                    plan.move[path] = assetHash;
                    plan.move[meta] = metaHash;
                }
                else if (removeAr && assetHash != "")
                    plan.stop.Add("Keep dependencies for modified XR simulation settings " + path);
                else plan.notes.Add("Keep shared or modified XR simulation settings " + path);
            }
        }
    }
}
