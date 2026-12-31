using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Singray.Foundation;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Singray.G2
{
    // Core copies borrowed native buffers before raising meshChanged. Keep only
    // the latest update per map and touch Unity objects on the main thread.
    internal sealed class G2MeshScanner : IDisposable
    {
        // Each unit represents one vector or face. Bound the working set,
        // including pending callbacks and the order history of removed maps.
        const int PendingBudget = 1200000, ResidentBudget = 1800000;
        const int MaxRecords = 4096, MaxSurfaces = 512, UpdatesPerFrame = 2;

        sealed class Record
        {
            internal uint Id, Version;
            internal long Order;
            internal NowXslamSurface Pending;
        }

        sealed class Surface
        {
            internal Mesh Wire;
            internal MeshRenderer Renderer;
            internal int Units;
        }

        // UInt64.GetHashCode XORs its halves. Regular grids contain thousands of
        // consecutive vertex pairs with identical XOR, so mix the endpoints first.
        sealed class EdgeComparer : IEqualityComparer<ulong>
        {
            public bool Equals(ulong a, ulong b) => a == b;
            public int GetHashCode(ulong edge) =>
                unchecked((int)(((uint)(edge >> 32) * 2654435761u) ^ (uint)edge));
        }

        readonly object gate = new object();
        readonly Dictionary<string, Record> records = new Dictionary<string, Record>();
        readonly Queue<Record> queue = new Queue<Record>();
        readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        readonly Dictionary<string, Surface> surfaces = new Dictionary<string, Surface>();
        readonly List<Vector3> positions = new List<Vector3>(), normals = new List<Vector3>();
        readonly List<int> triangles = new List<int>(), edges = new List<int>();
        readonly HashSet<ulong> unique = new HashSet<ulong>(new EdgeComparer());
        bool accepting;
        volatile bool limited;
        int queuedUnits, residentUnits;
        GameObject root, overlay;
        Material material;
#if UNITY_ANDROID && !UNITY_EDITOR
        XvSpatialMeshManager scanner;
        float retryAt;
#endif

        internal G2MeshScanner() => Meshes = new ReadOnlyDictionary<string, Mesh>(meshes);
        internal IReadOnlyDictionary<string, Mesh> Meshes { get; }
        internal int Revision { get; private set; }
        internal string Status { get; private set; } = "Off";
        internal bool Draining => !root && (XvSpatialMeshManager.TransitionPending ||
                                             XvSpatialMeshManager.CurrentGeneration != 0);

        internal void Tick(bool run, Transform trackingOrigin, Material lines, bool show)
        {
            if (!run)
            {
                if (accepting || Status != "Off") Dispose();
                return;
            }
#if UNITY_EDITOR || UNITY_ANDROID
            if (accepting && (!root || !overlay)) Dispose();
            if (!root)
            {
                root = new GameObject("G2 Mesh Scan");
                root.transform.SetParent(trackingOrigin, false);
                overlay = new GameObject("Mesh outlines");
                overlay.transform.SetParent(root.transform, false);
                lock (gate) accepting = true;
#if UNITY_EDITOR
                Enqueue(Simulation());
#else
                scanner = root.AddComponent<XvSpatialMeshManager>();
                XvSpatialMeshManager.meshChanged += Enqueue;
                scanner.StartMeshDetection();
#endif
            }
            if (root.transform.parent != trackingOrigin) root.transform.SetParent(trackingOrigin, false);
            if (material != lines)
            {
                material = lines;
                foreach (var view in surfaces.Values) view.Renderer.sharedMaterial = material;
            }
            bool visible = show && lines;
            if (overlay.activeSelf != visible) overlay.SetActive(visible);
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!scanner.IsDetecting)
            {
                if (scanner.IsStarting) Status = "Waiting for G2";
                else
                {
                    Status = "Mesh scan unavailable. Retrying";
                    if (retryAt == 0)
                    {
                        ResetData();
                        retryAt = Time.unscaledTime + 3f;
                    }
                    if (Time.unscaledTime >= retryAt && scanner.isActiveAndEnabled)
                    {
                        retryAt = 0;
                        scanner.StartMeshDetection();
                    }
                }
                return;
            }
            retryAt = 0;
#endif
            for (int i = 0; i < UpdatesPerFrame; i++)
            {
                NowXslamSurface block;
                lock (gate)
                {
                    if (queue.Count == 0) break;
                    var record = queue.Dequeue();
                    block = record.Pending;
                    record.Pending = null;
                    queuedUnits -= Cost(block);
                }
                if (block.session == XvSpatialMeshManager.CurrentGeneration) Apply(block);
            }
#if UNITY_EDITOR
            Status = "Simulation";
#else
            Status = meshes.Count == 0 ? "Scanning" : "Mesh live";
#endif
            if (limited) Status += " / capacity reached";
            if (show && !lines) Status += " / material missing";
#else
            Status = "G2 device required";
#endif
        }

        static int Cost(NowXslamSurface data) => data == null ? 0 : data.vList0_t.Count * 2 + data.vListt_t.Count;

        // A callback can arrive off-thread or after unsubscription. Recheck its
        // session under the same lock used to close the queue.
        void Enqueue(NowXslamSurface data)
        {
            if (data == null || string.IsNullOrEmpty(data.mapID)) return;
            lock (gate)
            {
                if (!accepting || data.session != XvSpatialMeshManager.CurrentGeneration) return;
                if (!records.TryGetValue(data.mapID, out var record))
                {
                    if (records.Count >= MaxRecords) { limited = true; return; }
                    records.Add(data.mapID, record = new Record());
                }
                if (data.order <= record.Order ||
                    (data.id == record.Id && data.version != 0 && record.Version != 0 &&
                     unchecked((int)(data.version - record.Version)) < 0)) return;
                int total = queuedUnits - Cost(record.Pending) + Cost(data);
                if (total > PendingBudget) { limited = true; return; }
                queuedUnits = total;
                record.Id = data.id;
                record.Order = data.order;
                record.Version = data.version;
                if (record.Pending == null) queue.Enqueue(record);
                record.Pending = data;
            }
        }

        void Apply(NowXslamSurface data)
        {
            string id = data.mapID;
            int units = Cost(data);
            surfaces.TryGetValue(id, out var view);
            if (units == 0)
            {
                if (view == null) return;
                residentUnits -= view.Units;
                ReleaseView(view);
                Release(meshes[id]);
                surfaces.Remove(id);
                meshes.Remove(id);
                Revision++;
                return;
            }
            if (residentUnits + units - (view?.Units ?? 0) > ResidentBudget ||
                (view == null && surfaces.Count >= MaxSurfaces))
            {
                limited = true;
                return;
            }
            if (view == null)
            {
                var obj = new GameObject("Surface " + id);
                obj.transform.SetParent(overlay.transform, false);
                var wire = DynamicMesh("G2 edges " + id);
                obj.AddComponent<MeshFilter>().sharedMesh = wire;
                var renderer = obj.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.sharedMaterial = material;
                surfaces.Add(id, view = new Surface { Renderer = renderer, Wire = wire });
                meshes.Add(id, DynamicMesh("G2 surface " + id));
            }
            residentUnits += units - view.Units;
            view.Units = units;
            positions.Clear();
            normals.Clear();
            triangles.Clear();
            edges.Clear();
            unique.Clear();
            // Mirror native Y once and reverse winding for the public triangles.
            foreach (var p in data.vList0_t) positions.Add(new Vector3(p.x, -p.y, p.z));
            foreach (var n in data.vList1_t) normals.Add(new Vector3(n.x, -n.y, n.z));
            foreach (var face in data.vListt_t)
            {
                int a = (int)face.z, b = (int)face.y, c = (int)face.x;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                Edge(a,b); Edge(b,c); Edge(c,a);
            }
            var mesh = meshes[id];
            Prepare(mesh);
            mesh.SetNormals(normals);
            mesh.SetIndices(triangles, MeshTopology.Triangles, 0);
            Prepare(view.Wire);
            view.Wire.SetIndices(edges, MeshTopology.Lines, 0, false);
            view.Wire.bounds = mesh.bounds;
            Revision++;
        }

        void Edge(int a, int b)
        {
            if (a > b) (a,b) = (b,a);
            if (!unique.Add(((ulong)(uint)a << 32) | (uint)b)) return;
            edges.Add(a); edges.Add(b);
        }

        static Mesh DynamicMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            return mesh;
        }

        void Prepare(Mesh mesh)
        {
            mesh.Clear();
            var format = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            if (mesh.indexFormat != format) mesh.indexFormat = format;
            mesh.SetVertices(positions);
        }

        static void Release(Object value)
        {
            if (!value) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }

        static void ReleaseView(Surface view)
        {
            if (view.Renderer)
            {
                view.Renderer.gameObject.SetActive(false);
                Release(view.Renderer.gameObject);
            }
            Release(view.Wire);
        }

        void ResetData()
        {
            lock (gate)
            {
                records.Clear();
                queue.Clear();
                queuedUnits = 0;
                limited = false;
            }
            foreach (var view in surfaces.Values) ReleaseView(view);
            foreach (var mesh in meshes.Values) Release(mesh);
            if (meshes.Count > 0) Revision++;
            meshes.Clear();
            surfaces.Clear();
            residentUnits = 0;
        }

        public void Dispose()
        {
            lock (gate) accepting = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            XvSpatialMeshManager.meshChanged -= Enqueue;
            if (scanner) scanner.StopMeshDetection();
            scanner = null;
            retryAt = 0;
#endif
            ResetData();
            // Scratch buffers are reused during a scan. Release their peak
            // capacity when the application switches away from this feature.
            positions.Clear(); positions.TrimExcess();
            normals.Clear(); normals.TrimExcess();
            triangles.Clear(); triangles.TrimExcess();
            edges.Clear(); edges.TrimExcess();
            unique.Clear(); unique.TrimExcess();
            if (root) root.SetActive(false);
            Release(root);
            root = overlay = null;
            material = null;
            Status = "Off";
        }

#if UNITY_EDITOR
        static NowXslamSurface Simulation()
        {
            var block = new NowXslamSurface
            {
                order = 1, mapID = "Simulation", vList0_t = new List<Vector3>(),
                vList1_t = new List<Vector3>(), vListt_t = new List<Vector3uint>()
            };
            const int columns = 13;
            for (int row = 0; row <= 8; row++)
            for (int col = 0; col < columns; col++)
            {
                block.vList0_t.Add(new Vector3((col - 6) * .17f, .65f, .8f + row * .17f));
                block.vList1_t.Add(Vector3.down);
                if (row == 0 || col == 0) continue;
                uint k = (uint)(block.vList0_t.Count - 1);
                block.vListt_t.Add(new Vector3uint { x = k - (uint)columns - 1u, y = k - (uint)columns, z = k });
                block.vListt_t.Add(new Vector3uint { x = k - (uint)columns - 1u, y = k, z = k - 1u });
            }
            return block;
        }
#endif
    }
}
