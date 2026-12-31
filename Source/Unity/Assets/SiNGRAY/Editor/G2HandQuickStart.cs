using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Singray.NativeXR.Editor;

namespace Singray.Installed
{
    public static class G2HandQuickStart
    {
        public static void Open()
        {
            const string path = "Assets/Scenes/G2HandInteractionExamples.unity";
            if (!System.IO.File.Exists(path)) throw new InvalidOperationException("Import the Hand sample first.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(path);
            if (!GraphicsSettings.currentRenderPipeline)
            {
                var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/XvXRUniversalRenderPipeline.asset");
                if (!pipeline) throw new InvalidOperationException("G2 URP asset missing.");
                GraphicsSettings.defaultRenderPipeline = pipeline;
            }
            if (PlayerSettings.colorSpace != ColorSpace.Linear && Application.isBatchMode)
                PlayerSettings.colorSpace = ColorSpace.Linear;
            var report=G2XRDisplaySetup.ApplyAndroid(true);
            Debug.Log(report.Report);
            if (scene.isDirty && !EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Save the Hand scene manually.");
        }
    }
}
