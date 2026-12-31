#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Threading;
using UnityEngine;

namespace Singray.NativeXR
{
    // Opt-in development telemetry. The render thread only touches atomic counters.
    internal static class G2DisplayTrace
    {
        static int issuedFrame, glFrame, glCount, reported, lastReport, preparedFrame;
        static int copies, blits, misses, submissions, stalePose, badTargets;
        static string lastTransfer;
        static G2XRDisplayHost host;

        internal static void Begin(G2XRDisplayHost display)
        {
            host = display;
            issuedFrame = glFrame = preparedFrame = lastReport = -1;
            copies = blits = misses = submissions = stalePose = badTargets = glCount = reported = 0;
            lastTransfer = "none";
            Application.logMessageReceivedThreaded -= Observe;
            Application.logMessageReceivedThreaded += Observe;
            Debug.Log($"[G2-STEREO] begin frame={Time.frameCount} api={SystemInfo.graphicsDeviceType}");
        }

        internal static void End(G2XRDisplayHost display)
        {
            if (host != display) return;
            Application.logMessageReceivedThreaded -= Observe;
            Debug.Log($"[G2-STEREO] end frame={Time.frameCount} gl={Volatile.Read(ref glCount)} missed={misses} events={submissions}");
            host = null;
        }

        static void Observe(string message, string stack, LogType type)
        {
            if (message == null || message.IndexOf("GL_INVALID_OPERATION", StringComparison.Ordinal) < 0) return;
            Volatile.Write(ref glFrame, Volatile.Read(ref issuedFrame));
            Interlocked.Increment(ref glCount);
        }

        internal static void Prepared(bool success, int passes)
        {
            if (!success)
            {
                misses++;
                if (misses <= 5 || misses % 90 == 0)
                    Debug.LogWarning($"[G2-STEREO] skip frame={Time.frameCount} passes={passes} missed={misses}");
                return;
            }
            preparedFrame = Time.frameCount;
        }

        internal static void Transfer(bool blit)
        {
            if (blit) blits++; else copies++;
            lastTransfer = blit ? "blit" : "copy";
        }

        internal static void Enqueued(bool matched, int left, int right)
        {
            if (!host) return;
            int frame = Time.frameCount;
            Volatile.Write(ref issuedFrame, frame);
            submissions++;
            if (!matched) stalePose++;
            bool bad = left == 0 || right == 0 || left == right;
            if (bad) badTargets++;
            int errors = Volatile.Read(ref glCount);
            if (submissions > 4 && frame - lastReport < 300 && errors == reported && !(bad && badTargets <= 4)) return;
            lastReport = frame;
            reported = errors;
            string display = host.TryGetStatistics(out var stats) ?
                $"{stats.width}x{stats.height} populated={stats.populated} submitted={stats.submitted} xrErrors={stats.errors}" : "unavailable";
            Debug.Log($"[G2-STEREO] frame={frame} prepared={preparedFrame} slot={frame & 3} targets={left},{right} " +
                $"transfer={lastTransfer} copies={copies} blits={blits} missed={misses} events={submissions} stalePose={stalePose} " +
                $"badTargets={badTargets} gl={errors} lastQueuedAtGL={Volatile.Read(ref glFrame)} display={display}");
        }
    }
}
#endif
