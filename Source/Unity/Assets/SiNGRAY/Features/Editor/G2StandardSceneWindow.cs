using System;
using System.Collections.Generic;
using System.Linq;
using Singray.G2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Singray.NativeXR.Editor
{
    public sealed class G2StandardSceneWindow : EditorWindow
    {
        const string UndoName = "Apply G2 feature prefabs";
        static int Count => G2SdkInspector.Labels.Length;
        static int Bit(int index) => 1 << index;

        internal sealed class SceneFeatures
        {
            internal G2StandardScene Root;
            internal readonly G2FeatureModule[] Owned = new G2FeatureModule[Count];
            internal readonly G2FeatureModule[] External = new G2FeatureModule[Count];
            internal int Enabled, FixedOn, FixedOff;

            internal bool CanApply(int mask)
            {
                if ((mask >> Count) != 0 || (mask & FixedOn) != FixedOn || (mask & FixedOff) != 0)
                    return false;
                for (int i = 0; i < Count; ++i)
                    if ((mask & Bit(i)) != 0 && G2SdkManager.WithFeature(mask, (G2Feature)i, true) != mask)
                        return false;
                return true;
            }
        }

        [MenuItem("SiNGRAY/G2 Settings", false, 0)]
        [MenuItem("SiNGRAY/Standard Scene", false, 3)]
        public static void ShowWindow() => SettingsService.OpenProjectSettings(G2SettingsProvider.Location);

        internal static SceneFeatures Inspect(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene) ||
                PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Open a G2 standard scene.");

            var objects = scene.GetRootGameObjects();
            var markers = objects.SelectMany(o => o.GetComponentsInChildren<G2StandardScene>(true)).ToArray();
            if (markers.Length != 1 || !markers[0].isActiveAndEnabled)
                throw new InvalidOperationException(markers.Length == 0 ? "Create or open a G2 standard scene." :
                    "Use one active G2 Features root in this scene.");
            var managers = objects.SelectMany(o => o.GetComponentsInChildren<G2SdkManager>(true)).ToArray();
            if (managers.Length != 1 || !managers[0].isActiveAndEnabled)
                throw new InvalidOperationException("Use one active G2 SDK Manager in this scene.");
            if (objects.Any(o => o.GetComponentsInChildren<IG2SensorPanel>(true).Length > 0))
                throw new InvalidOperationException("Use a standalone scene. The sample panel owns its sensor requests.");

            var state = new SceneFeatures { Root = markers[0] };
            var refs = state.Root.PlacedModules;
            for (int i = 0; i < Count; ++i)
            {
                if (managers[0].IsConfigured((G2Feature)i)) state.FixedOn |= Bit(i);
                var m = refs != null && i < refs.Count ? refs[i] : null;
                if (m && m.Feature == (G2Feature)i && m.transform.parent == state.Root.transform)
                    state.Owned[i] = m;
            }
            foreach (var m in objects.SelectMany(o => o.GetComponentsInChildren<G2FeatureModule>(true)))
            {
                int i = (int)m.Feature;
                if (i < 0 || i >= Count) continue;
                if (m.isActiveAndEnabled) state.Enabled |= Bit(i);
                if (state.Owned[i] == m) continue;
                if (!state.External[i] || m.isActiveAndEnabled) state.External[i] = m;
                if (m.isActiveAndEnabled) state.FixedOn |= Bit(i);
                else if (!state.Owned[i]) state.FixedOff |= Bit(i);
            }
            if ((state.FixedOn & Bit((int)G2Feature.StaticGesture)) != 0)
                state.FixedOn |= Bit((int)G2Feature.HandTracking);
            state.FixedOff &= ~state.FixedOn;
            state.Enabled |= state.FixedOn;
            return state;
        }

        /// <summary>Features enabled by this scene, including requests configured outside the checklist.</summary>
        internal static int Read(Scene scene) => Inspect(scene).Enabled;

        /// <summary>Place linked SDK prefab instances. Preserve custom bindings when toggling an existing instance.</summary>
        internal static void Apply(Scene scene, int mask)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene != SceneManager.GetActiveScene())
                throw new InvalidOperationException("Apply features to the active scene in Edit Mode.");
            var state = Inspect(scene);
            if (!state.CanApply(mask))
                throw new InvalidOperationException("Resolve conflicting features or externally configured requests.");
            // Older scenes can have fewer slots. Expand only on explicit Apply, keeping every existing reference.
            if (mask == state.Enabled && state.Root.PlacedModules != null && state.Root.PlacedModules.Count >= Count) return;

            // Resolve the entire request before editing scene objects.
            var toPlace = new Dictionary<int, GameObject>();
            for (int i = 0; i < Count; ++i)
            {
                if ((mask & Bit(i)) == 0 || state.Owned[i] || (state.FixedOn & Bit(i)) != 0) continue;
                string path = G2SdkInspector.Folder + "/G2 " + G2SdkInspector.Labels[i] + ".prefab";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!asset || !asset.TryGetComponent<G2FeatureModule>(out var module) || (int)module.Feature != i)
                    throw new InvalidOperationException("Restore the feature prefab at " + path);
                toPlace.Add(i, asset);
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoName);
            try
            {
                using var serialized = new SerializedObject(state.Root);
                var slots = serialized.FindProperty("modules");
                if (slots.arraySize < Count)
                {
                    int firstNew = slots.arraySize;
                    slots.arraySize = Count;
                    for (int i = firstNew; i < Count; ++i)
                        slots.GetArrayElementAtIndex(i).objectReferenceValue = null;
                }
                foreach (var item in toPlace)
                {
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(item.Value, state.Root.transform);
                    Undo.RegisterCreatedObjectUndo(instance, UndoName);
                    var module = instance.GetComponent<G2FeatureModule>();
                    slots.GetArrayElementAtIndex(item.Key).objectReferenceValue = module;
                    state.Owned[item.Key] = module;
                }
                serialized.ApplyModifiedProperties();
                for (int i = 0; i < Count; ++i)
                {
                    var module = state.Owned[i];
                    if (!module || (state.FixedOn & Bit(i)) != 0) continue;
                    bool on = (mask & Bit(i)) != 0;
                    if (on == module.isActiveAndEnabled) continue;
                    var instance = module.gameObject;
                    Undo.RecordObject(instance, UndoName);
                    instance.SetActive(on);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
                    if (on && !module.enabled)
                    {
                        Undo.RecordObject(module, UndoName);
                        module.enabled = true;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(module);
                    }
                }
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        // Old saved layouts can still contain this window after upgrading.
        void OnGUI()
        {
            if (GUILayout.Button("Open G2 Settings", GUILayout.Height(28))) ShowWindow();
        }
    }
}
