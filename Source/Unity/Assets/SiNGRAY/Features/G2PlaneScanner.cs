using System;
using System.Collections.Generic;
#if UNITY_ANDROID && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
#endif
using UnityEngine;

namespace Singray.G2
{
    /// <summary>A snapshot in Unity tracking space. Positions are in meters. The boundary is not closed.</summary>
    public readonly struct G2DetectedPlane
    {
        /// <summary>Opaque native identifier in hexadecimal. May be empty.</summary>
        public readonly string Id;
        /// <summary>Arithmetic mean of the boundary vertices.</summary>
        public readonly Vector3 Center;
        public readonly Vector3 Normal;
        public readonly IReadOnlyList<Vector3> Boundary;

        internal G2DetectedPlane(string id, Vector3 normal, Vector3[] boundary)
        {
            Id = id;
            Normal = normal;
            Boundary = Array.AsReadOnly(boundary);
            Vector3 sum = Vector3.zero;
            foreach (var point in boundary) sum += point;
            Center = sum / boundary.Length;
        }
    }

    // Native transitions are serialized on one worker. The main thread only publishes completed frames.
    internal sealed class G2PlaneScanner : IDisposable
    {
        const int Capacity = 64 * 1024;
        static readonly G2DetectedPlane[] Empty = Array.Empty<G2DetectedPlane>();
        internal string Status { get; private set; } = "Off";
        internal IReadOnlyList<G2DetectedPlane> Planes { get; private set; } = Empty;
        internal int Revision { get; private set; }

        internal void Tick(bool run)
        {
            if (!run)
            {
                Dispose();
                return;
            }
#if UNITY_EDITOR
            if (Planes.Count == 0)
                Publish(new[]
                {
                    new G2DetectedPlane("sim-table", Vector3.up, new[]
                    {
                        new Vector3(-.65f, -.4f, 1f), new Vector3(-.65f, -.4f, 1.85f),
                        new Vector3(.65f, -.4f, 1.85f), new Vector3(.65f, -.4f, 1f)
                    }),
                    new G2DetectedPlane("sim-wall", Vector3.back, new[]
                    {
                        new Vector3(-1f, -.8f, 2.3f), new Vector3(-1f, .8f, 2.3f),
                        new Vector3(1f, .8f, 2.3f), new Vector3(1f, -.8f, 2.3f)
                    })
                });
            Status = "Simulation";
#elif UNITY_ANDROID
            if (session == null)
            {
                if (Draining) { Status = "Stopping previous scan"; return; }
                var owner = current = session = new Session();
                owner.Starting = true;
                lastWorker = Task.Factory.StartNew(owner.Run, CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            var frame = Interlocked.Exchange(ref session.Latest, null);
            if (frame != null) Publish(frame);
            Status = session.Status;
            if (!lastWorker.IsCompleted && session.IdleSeconds > 4.5)
            {
                Publish(Empty);
                Status = "Waiting for native plane response";
                if (!session.Warned)
                {
                    session.Warned = true;
                    Debug.LogWarning("[G2-SCAN] plane operation pending: " + session.Status);
                }
            }
            else session.Warned = false;
#else
            Status = "G2 device required";
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        sealed class Session
        {
            internal volatile bool Stop, Starting;
            internal static long ResumeAfter;
            internal static void Settling() => Interlocked.Exchange(ref ResumeAfter,
                System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency);
            internal bool Warned;
            internal volatile string Status = "Starting plane detector";
            internal G2DetectedPlane[] Latest;
            long last = System.Diagnostics.Stopwatch.GetTimestamp();
            internal double IdleSeconds => (System.Diagnostics.Stopwatch.GetTimestamp() -
                Interlocked.Read(ref last)) / (double)System.Diagnostics.Stopwatch.Frequency;
            void Touch() => Interlocked.Exchange(ref last, System.Diagnostics.Stopwatch.GetTimestamp());

            // All native calls for this session, including stop, execute on the same worker.
            // A late native return after a pause cannot leak data into the next session.
            internal void Run()
            {
                bool submitted = false;
                try
                {
                    if (Stop) return;
                    Debug.Log("[G2-SCAN] plane native setup rate=5");
                    API.xslam_tof_set_framerate(5);
                    if (Stop) return;
                    Debug.Log("[G2-SCAN] plane start enter");
                    submitted = true;
                    bool result = API.xslam_start_detect_plane_from_tof_nosurface();
                    Settling();
                    Starting = false;
                    Debug.Log("[G2-SCAN] plane start returned=" + result);
                    Touch();
                    var buffer = new byte[Capacity];
                    int read = 0;
                    while (!Stop)
                    {
                        for (int i = 0; i < 20 && !Stop; ++i) Thread.Sleep(50);
                        if (Stop) break;
                        int length = buffer.Length;
                        Array.Clear(buffer, 0, length);
                        bool received;
                        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                        try { received = API.xslam_get_plane_from_tof(pin.AddrOfPinnedObject(), ref length); }
                        finally { pin.Free(); }
                        if (Stop) break;
                        var frame = Empty;
                        bool valid = received && length > 0 && TryDecode(buffer, length, out frame);
                        if (!valid) frame = Empty;
                        string outcome = valid && frame.Length > 0 ? "Detected" :
                            received && length > 0 && !valid ? "Plane data rejected" :
                            !result ? "Waiting for plane data" : "Searching";
                        if (read++ < 3 || read % 5 == 0 || Status != outcome)
                            Debug.Log($"[G2-SCAN] plane poll={read} received={received} bytes={length} valid={valid} count={frame.Length}");
                        Interlocked.Exchange(ref Latest, frame);
                        Status = outcome;
                        Touch();
                    }
                }
                catch (Exception e)
                {
                    Status = "Plane unavailable. Toggle to retry";
                    Interlocked.Exchange(ref Latest, Empty);
                    Debug.LogWarning("[G2-SCAN] plane exception " + e.GetType().Name);
                }
                finally
                {
                    Starting = true;
                    if (submitted)
                    {
                        try
                        {
                            Debug.Log("[G2-SCAN] plane stop enter");
                            bool stopped = API.xslam_stop_detect_plane_from_tof();
                            Debug.Log("[G2-SCAN] plane stop returned=" + stopped);
                        }
                        catch (Exception e) { Debug.LogWarning("[G2-SCAN] plane stop failed " + e.GetType().Name); }
                    }
                    Settling();
                    Starting = false;
                }
            }
        }
        static Task lastWorker;
        internal static bool Changing => (current != null && (current.Starting ||
            (current.Stop && lastWorker != null && !lastWorker.IsCompleted))) ||
            System.Diagnostics.Stopwatch.GetTimestamp() < Interlocked.Read(ref Session.ResumeAfter);
        static Session current;
        Session session;
        internal bool Draining => session == null && (Changing || (lastWorker != null && !lastWorker.IsCompleted));
#else
        internal bool Draining => false;
#endif

        public void Dispose()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (session != null) session.Stop = true;
            session = null;
#endif
            Publish(Empty);
            Status = "Off";
        }

        void Publish(G2DetectedPlane[] frame)
        {
            if (SameFrame(frame)) return;
            Planes = Array.AsReadOnly(frame);
            ++Revision;
        }

        bool SameFrame(G2DetectedPlane[] frame)
        {
            if (frame.Length != Planes.Count) return false;
            for (int i = 0; i < frame.Length; ++i)
            {
                var a = frame[i];
                var b = Planes[i];
                if (a.Id != b.Id || !a.Normal.Equals(b.Normal) || a.Boundary.Count != b.Boundary.Count)
                    return false;
                for (int j = 0; j < a.Boundary.Count; ++j)
                    if (!a.Boundary[j].Equals(b.Boundary[j])) return false;
            }
            return true;
        }

        // Native little-endian packet: count followed by point count, double XYZ triplets,
        // double normal XYZ and offset, then an opaque length-prefixed identifier per plane.
        // Validate an entire update before publishing it. Check counts by division before allocation.
        internal static bool TryDecode(byte[] bytes, int length, out G2DetectedPlane[] frame)
        {
            frame = Empty;
            if (bytes == null || length < 4 || length > bytes.Length || length > Capacity) return false;
            const int VecSize = 24, TailSize = 36;
            int count = BitConverter.ToInt32(bytes, 0);
            int pos = 4;
            if (count < 0 || count > (length - pos) / (4 + 3 * VecSize + TailSize)) return false;
            var result = new G2DetectedPlane[count];
            for (int i = 0; i < count; ++i)
            {
                if (length - pos < 4) return false;
                int points = BitConverter.ToInt32(bytes, pos);
                pos += 4;
                if (points < 3 || points > (length - pos - TailSize) / VecSize) return false;
                var vertices = new Vector3[points];
                int valid = 0;
                for (int j = 0; j < points; ++j)
                {
                    var point = ReadVector(bytes, ref pos);
                    if (!Finite(point.sqrMagnitude)) return false;
                    if (valid == 0 || point != vertices[valid - 1]) vertices[valid++] = point;
                }
                if (valid > 1 && vertices[valid - 1] == vertices[0]) --valid;
                if (valid < 3) return false;
                if (valid != vertices.Length) Array.Resize(ref vertices, valid);

                var normal = ReadVector(bytes, ref pos);
                double offset = BitConverter.ToDouble(bytes, pos);
                pos += 8;
                if (!Finite(normal.sqrMagnitude) || normal.sqrMagnitude < 1e-8f ||
                    double.IsNaN(offset) || double.IsInfinity(offset)) return false;
                normal.Normalize();
                Vector3 area = Vector3.zero;
                for (int j = 2; j < valid; ++j)
                    area += Vector3.Cross(vertices[j - 1] - vertices[0], vertices[j] - vertices[0]);
                float winding = Vector3.Dot(area, normal);
                if (!Finite(winding) || Mathf.Abs(winding) < 1e-8f) return false;
                if (winding < 0) Array.Reverse(vertices);

                int idLength = BitConverter.ToInt32(bytes, pos);
                pos += 4;
                if (idLength < 0 || idLength > length - pos) return false;
                string id = idLength == 0 ? string.Empty : BitConverter.ToString(bytes, pos, idLength);
                pos += idLength;
                result[i] = new G2DetectedPlane(id, normal, vertices);
            }
            frame = result;
            return true;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static Vector3 ReadVector(byte[] bytes, ref int pos)
        {
            var value = new Vector3((float)BitConverter.ToDouble(bytes, pos),
                -(float)BitConverter.ToDouble(bytes, pos + 8), (float)BitConverter.ToDouble(bytes, pos + 16));
            pos += 24;
            return value;
        }
    }
}
