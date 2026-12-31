using System;
using System.Linq;
using Singray.G2;
using Singray.InputSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Singray.NativeXR.Editor
{
    internal static class G2ManagerSetup
    {
        static T[] All<T>(Scene scene) where T : Component => scene.GetRootGameObjects()
            .SelectMany(o => o.GetComponentsInChildren<T>(true)).ToArray();

        [MenuItem("SiNGRAY/G2 SDK Manager", false, 4)]
        internal static void Select()
        {
            var scene = SceneManager.GetActiveScene();
            var manager = All<G2SdkManager>(scene).FirstOrDefault();
            if (!manager && All<SingrayKeyInput>(scene).Length != 0)
            {
                G2StandardSceneWindow.ShowWindow();
                return;
            }
            var obj = manager ? manager.gameObject : AssetDatabase.LoadAssetAtPath<GameObject>(G2SdkInspector.ManagerPath);
            Selection.activeGameObject = obj;
            if (obj) EditorGUIUtility.PingObject(obj);
            if (!manager) Debug.Log("[G2] Use Project Setup on a clean rig to add the scene manager.", obj);
        }

        static string PathOf(Component component) => AnimationUtility.CalculateTransformPath(component.transform, null);

        // Check the live scene again after confirmation. Disabled listeners still count as possible owners.
        internal static string CheckExistingInput(Scene scene, out SingrayKeyInput input)
        {
            input = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
                return "Wait for builds and compilation to finish, then use Edit Mode.";
            if (!scene.IsValid() || !scene.isLoaded || scene != SceneManager.GetActiveScene() || SceneManager.sceneCount != 1 ||
                EditorSceneManager.IsPreviewScene(scene) || PrefabStageUtility.GetCurrentPrefabStage() != null)
                return "Open one active scene outside Prefab Mode.";
            if (scene.path.StartsWith("Packages/") || scene.path.StartsWith("Assets/MRTKOfficial/"))
                return "Save a scene copy under Assets outside MRTKOfficial first.";
            if (All<G2SdkManager>(scene).Length != 0)
                return "A G2 SDK Manager already exists. Refresh the scene settings.";
            var inputs = All<SingrayKeyInput>(scene);
            if (inputs.Length == 0)
                return All<G2MrtkRig>(scene).Length == 0
                    ? "Use Project Setup to connect this scene, or create a standard scene."
                    : "Drag the G2 SDK Manager prefab into this scene, then refresh.";
            if (inputs.Length != 1)
                return "Keep one SingrayKeyInput, including inactive objects. Found " + inputs.Length + " on " +
                    string.Join(", ", inputs.Select(PathOf)) + ".";
            input = inputs[0];
            if (!input.isActiveAndEnabled)
                return "Enable SingrayKeyInput and its GameObject before connecting.";
            if (EditorUtility.IsPersistent(input) || (input.hideFlags & (HideFlags.DontSave | HideFlags.NotEditable)) != 0 ||
                PrefabUtility.IsPartOfImmutablePrefab(input.gameObject) ||
                GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(input.gameObject) != 0)
                return "Use an editable scene object with no missing scripts for SingrayKeyInput.";
            for (var node = input.transform; node; node = node.parent)
            {
                if (node.CompareTag("EditorOnly") || (node.gameObject.hideFlags & (HideFlags.DontSave | HideFlags.NotEditable)) != 0)
                    return "The input hierarchy must be editable and included in the player.";
                if (node.GetComponent<G2FeatureModule>())
                    return "Keep the input outside switchable feature prefabs so the manager stays active.";
            }
            return null;
        }

        internal static G2SdkManager AttachExistingInput(Scene scene, SingrayKeyInput input)
        {
            string problem = CheckExistingInput(scene, out var current);
            if (problem != null) throw new InvalidOperationException(problem);
            if (!input || current != input) throw new InvalidOperationException("The input changed. Check the scene again.");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Connect G2 SDK Manager to existing input");
            try
            {
                var manager = Undo.AddComponent<G2SdkManager>(input.gameObject);
                if (!manager || !manager.isActiveAndEnabled || manager.GetComponent<SingrayKeyInput>() != input ||
                    All<SingrayKeyInput>(scene).Length != 1 || All<G2SdkManager>(scene).Length != 1)
                    throw new InvalidOperationException("Could not attach one manager to the existing input.");
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                return manager;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        internal static bool DrawExistingInput(Scene scene, bool projectSetup = false)
        {
            if (projectSetup && (!scene.IsValid() || !scene.isLoaded || All<G2SdkManager>(scene).Length != 0 ||
                All<SingrayKeyInput>(scene).Length == 0)) return false;
            string problem = CheckExistingInput(scene, out var input);
            if (problem != null && !projectSetup) EditorGUILayout.HelpBox(problem, MessageType.Info);
            if (!input) return false;
            string path = PathOf(input);
            EditorGUILayout.LabelField("Existing key input", path);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Select Input")) Selection.activeGameObject = input.gameObject;
                using (new EditorGUI.DisabledScope(problem != null))
                {
                    if (!GUILayout.Button("Add SDK Manager")) return false;
                }
            }
            if (!EditorUtility.DisplayDialog("Connect existing key input?",
                "Add G2 SDK Manager to " + path + " in this scene?\n\n" +
                "Keep the existing input, event bindings and references. The manager controls key input and hand tracking at runtime. Both start enabled.",
                "Add SDK Manager", "Cancel")) return false;
            var manager = AttachExistingInput(scene, input);
            Selection.activeGameObject = manager.gameObject;
            return true;
        }

        // Only remove the default listener from a newly instantiated native input prefab.
        // Existing application listeners, events and references must never be migrated implicitly.
        internal static void ConnectNew(Scene scene, GameObject input)
        {
            var original = input.GetComponent<SingrayKeyInput>();
            var manager = All<G2SdkManager>(scene).SingleOrDefault();
            var existing = All<SingrayKeyInput>(scene).Where(k => k != original).ToArray();
            if (original) Undo.DestroyObjectImmediate(original);
            if (manager || existing.Length > 0) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(G2SdkInspector.ManagerPath);
            if (!prefab) throw new InvalidOperationException("Restore the G2 SDK Manager prefab.");
            var instance = PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(instance, "Add G2 SDK Manager");
        }

        internal static void Review(G2Review report, Scene scene, bool connected)
        {
            var managers = All<G2SdkManager>(scene);
            var inputs = All<SingrayKeyInput>(scene);
            if (managers.Length > 1) report.Errors.Add("Keep only one G2 SDK Manager.");
            if (managers.Length == 1)
            {
                var manager = managers[0];
                if (!manager.isActiveAndEnabled || manager.CompareTag("EditorOnly") ||
                    inputs.Length != 1 || inputs[0].gameObject != manager.gameObject)
                    report.Errors.Add("Keep one active G2 SDK Manager with its own key input. Check for duplicate listeners.");
            }
            else if (managers.Length == 0 && (connected || inputs.Length != 0))
            {
                string problem = CheckExistingInput(scene, out var input);
                report.Notes.Add(problem ?? "Existing input preserved on " + PathOf(input) + ". Use Add SDK Manager for feature settings.");
            }
            if (managers.Length == 0 && All<G2FeatureModule>(scene).Length > 0 && (connected || inputs.Length != 0))
                report.Errors.Add("Feature prefabs require an active G2 SDK Manager.");
        }
    }
}
