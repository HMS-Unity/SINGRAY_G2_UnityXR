using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using Package = UnityEditor.PackageManager.PackageInfo;

namespace Singray.Install
{
    // The new assembly can load after UPM has dispatched its registration event.
    // Probe on domain load too. The project-local marker survives restarts and script reloads.
    [InitializeOnLoad]
    internal static class G2Welcome
    {
        const string Id = "com.singray.g2.installer";
        const string Marker = "Library/SiNGRAY.G2.Installer.welcome";
        const string SessionKey = Id + ".welcome";
        static double idleSince;
        static int retries;

        static G2Welcome()
        {
            if (Application.isBatchMode || AssetDatabase.IsAssetImportWorkerProcess()) return;
            Events.registeringPackages += change =>
            {
                if (change.removed.Any(p => p.name == Id)) Forget();
            };
            Events.registeredPackages += change =>
            {
                if (change.added.Concat(change.changedTo).Any(p => p.name == Id)) Schedule();
            };
            Schedule();
        }

        static void Schedule()
        {
            retries = 0;
            idleSince = -1;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        static void Poll()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer ||
                EditorUtility.scriptCompilationFailed)
            {
                idleSince = -1;
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            if (idleSince < 0) idleSince = now;
            if (now - idleSince < 0.5) return;
            EditorApplication.update -= Poll;
            try
            {
                var package = Package.FindForAssembly(typeof(G2Installer).Assembly);
                if (package == null && retries++ < 12)
                {
                    idleSince = now;
                    EditorApplication.update += Poll;
                    return;
                }
                ShowOnce(package, G2Installer.ShowInstaller);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[G2-INSTALL] Open SiNGRAY > SDK Installer manually. " + e.Message);
            }
        }

        static bool Eligible(Package package) => package != null && package.name == Id &&
            package.isDirectDependency && package.source == PackageSource.LocalTarball;

        static bool ShowOnce(Package package, Action open)
        {
            if (!Eligible(package) || G2Installer.WaitingForRestart) return false;
            string key = package.version;
            if (SessionState.GetString(SessionKey, "") == key) return false;
            try
            {
                if (!G2Installer.ResumePending && File.Exists(Marker) && File.ReadAllText(Marker) == key)
                {
                    SessionState.SetString(SessionKey, key);
                    return false;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            open();
            Remember(key);
            G2Installer.ResumeShown();
            return true;
        }

        internal static void MarkOpened()
        {
            if (Application.isBatchMode) return;
            var package = Package.FindForAssembly(typeof(G2Installer).Assembly);
            if (Eligible(package))
            {
                Remember(package.version);
                G2Installer.ResumeShown();
            }
        }

        static void Forget()
        {
            EditorApplication.update -= Poll;
            Remember("");
        }

        static void Remember(string version)
        {
            SessionState.SetString(SessionKey, version);
            try
            {
                if (File.Exists(Marker) && (File.GetAttributes(Marker) & FileAttributes.ReparsePoint) != 0) return;
                if (!File.Exists(Marker) || File.ReadAllText(Marker) != version) File.WriteAllText(Marker, version);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[G2-INSTALL] Could not remember the welcome window in Library. " + e.Message);
            }
        }
    }
}
