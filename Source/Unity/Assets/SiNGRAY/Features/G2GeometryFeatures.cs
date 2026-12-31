using System;
using System.Collections.Generic;
using Singray.Foundation;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Singray.G2
{
    /// <summary>Scene-owned G2 scans. All callbacks and data access belong on the Unity main thread.</summary>
    public sealed class G2GeometryFeatures : IDisposable
    {
        readonly G2SdkManager manager;
        readonly G2MeshScanner mesh = new G2MeshScanner();
        readonly G2PlaneScanner plane = new G2PlaneScanner();
        readonly List<Vector3> segments = new List<Vector3>();
        readonly List<int> indices = new List<int>();
        Material wire, border;
        GameObject outlines;
        Mesh outlineMesh;
        int drawn = -1, sentMesh, sentPlane;
        string wait;
        G2Feature? active;
        float availableAt;
#if UNITY_ANDROID && !UNITY_EDITOR
        float missingSince = -1;
        static bool ScanTransition() => G2PlaneScanner.Changing || XvSpatialMeshManager.TransitionPending;
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
        static bool asked;
#endif
        internal G2GeometryFeatures(G2SdkManager manager) { this.manager = manager; }

        /// <summary>Borrowed tracking-space triangle meshes. Copy data before the next update if needed.</summary>
        public IReadOnlyDictionary<string, Mesh> Meshes => mesh.Meshes;
        /// <summary>The latest ToF plane boundaries in tracking space.</summary>
        public IReadOnlyList<G2DetectedPlane> Planes => plane.Planes;
        public event Action MeshesChanged;
        public event Action PlanesChanged;
        internal bool Busy => active.HasValue || Draining;
        internal bool Draining => mesh.Draining || plane.Draining || Time.unscaledTime < availableAt;
        internal string Status(G2Feature feature) => wait ??
            (feature == G2Feature.MeshScan ? mesh.Status : plane.Status);

        internal void Tick(bool wantMesh, bool wantPlane)
        {
            G2Feature? next = wantMesh ? G2Feature.MeshScan :
                wantPlane ? G2Feature.PlaneDetection : (G2Feature?)null;
            if (next == null && active == null) { wait = null; return; }
            try
            {
                if (active != next && active.HasValue) Stop();
                wait = null;
                if (next == null) return;
                wait = Blocked();
                if (wait != null)
                {
                    if (active.HasValue)
                    {
                        Debug.Log("[G2-SCAN] suspending: " + wait);
                        Stop();
                    }
                    return;
                }
                if (!active.HasValue)
                {
                    Debug.Log("[G2-SCAN] requested=" + next);
#if UNITY_ANDROID && !UNITY_EDITOR
                    Singray.Engine.XvXRAndroidDevice.SuspendPosePrediction = ScanTransition;
                    if (wantPlane) manager.PreparePlaneTransition();
#endif
                }
                active = next;
                var origin = manager.cameraOptions?.trackingOrigin;
                if (!origin)
                {
                    var eye = Camera.main;
                    if (eye) origin = eye.transform.parent;
                }
                bool show = manager.showGeometry;
                if (show && !wire)
                {
                    var shader = Resources.Load<Shader>("G2GeometryLines");
                    if (shader && shader.isSupported)
                    {
                        wire = new Material(shader) { color = new Color(.07f, .92f, .82f) };
                        border = new Material(shader) { color = new Color(1f, .66f, .09f) };
                    }
                    else wait = "Scan active without line shader";
                }
                if (wantMesh) mesh.Tick(true, origin, wire, show);
                else
                {
                    plane.Tick(true);
                    DrawPlanes(origin, show && border);
                }
            }
            finally { Notify(); }
        }

        string Blocked()
        {
            if (Draining) return "Waiting for scan stop";
            if (manager.Spatial.MapTransition) return "Waiting for map operation";
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
            {
                if (!asked && (manager.cameraOptions?.requestPermission ?? true))
                {
                    asked = true;
                    UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);
                }
                return "Camera permission required";
            }
            asked = false;
            var sdk = SingrayG2Manager.Instance;
            if (sdk.IsSimulation) return "Waiting for G2";
            // Registration temporarily restarts SLAM. Do not tear down the
            // same scan on its first readiness dip.
            if (!sdk.IsSdkReady)
            {
                if (missingSince < 0) missingSince = Time.unscaledTime;
                if (!active.HasValue || Time.unscaledTime - missingSince > 6f) return "Waiting for G2";
            }
            else missingSince = -1;
            if (XvCaptureLease.HasOwners(XvCameraStreamType.TofDepthCameraStream) ||
                XvCaptureLease.HasOwners(XvCameraStreamType.TofIRCameraStream)) return "ToF in use";
#endif
            return null;
        }

        void DrawPlanes(Transform origin, bool show)
        {
            if (!show || Planes.Count == 0)
            {
                if (outlines) outlines.SetActive(false);
                return;
            }
            if (!outlines)
            {
                outlines = new GameObject("G2 Plane Boundaries");
                if (!outlineMesh) outlineMesh = new Mesh { name = "G2 Plane Lines" };
                outlines.AddComponent<MeshFilter>().sharedMesh = outlineMesh;
                var renderer = outlines.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = border;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                drawn = -1;
            }
            if (outlines.transform.parent != origin) outlines.transform.SetParent(origin, false);
            if (!outlines.activeSelf) outlines.SetActive(true);
            if (drawn == plane.Revision) return;
            segments.Clear();
            indices.Clear();
            foreach (var item in Planes)
            {
                var boundary = item.Boundary;
                for (int i = 0; i < boundary.Count; i++)
                {
                    segments.Add(boundary[i]);
                    segments.Add(boundary[(i + 1) % boundary.Count]);
                }
                segments.Add(item.Center);
                segments.Add(item.Center + item.Normal * .12f);
            }
            for (int i = 0; i < segments.Count; i++) indices.Add(i);
            outlineMesh.Clear();
            outlineMesh.SetVertices(segments);
            outlineMesh.SetIndices(indices, MeshTopology.Lines, 0, true);
            drawn = plane.Revision;
        }

        void Notify()
        {
            if (mesh.Revision != sentMesh)
            {
                sentMesh = mesh.Revision;
                MeshesChanged?.Invoke();
            }
            if (plane.Revision != sentPlane)
            {
                sentPlane = plane.Revision;
                PlanesChanged?.Invoke();
            }
        }

        void Stop()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (active.HasValue) availableAt = Time.unscaledTime + .4f;
            if (active == G2Feature.PlaneDetection) manager.PreparePlaneTransition();
#endif
            if (active.HasValue) Debug.Log("[G2-SCAN] release=" + active);
            active = null;
            mesh.Dispose();
            plane.Dispose();
            if (outlines) outlines.SetActive(false);
            if (outlines) Object.Destroy(outlines);
            if (outlineMesh) Object.Destroy(outlineMesh);
            outlines = null;
            outlineMesh = null;
            drawn = -1;
        }

        public void Dispose()
        {
            Stop();
            wait = null;
            if (wire) Object.Destroy(wire);
            if (border) Object.Destroy(border);
            wire = border = null;
            Notify();
        }
    }
}
