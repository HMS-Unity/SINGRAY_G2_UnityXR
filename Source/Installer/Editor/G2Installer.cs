using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Package = UnityEditor.PackageManager.PackageInfo;

namespace Singray.Install
{
    public sealed partial class G2Installer : EditorWindow
    {
        const string Manifest="Packages/manifest.json";
        const string Prefix="Packages/SiNGRAY-Dependencies/";
        static string Payload => Path.Combine(Package.FindForAssembly(typeof(G2Installer).Assembly).resolvedPath, "Payload~");
        static string FileFor(string name) => Path.Combine(Payload,name);
        static JObject Versions(int version) => (JObject)JObject.Parse(File.ReadAllText(FileFor("versions.json")))[version.ToString()];

        static void Require(bool ok,string status) { if(!ok) throw new InvalidOperationException(status); }
        static string Hash(Stream stream)
        {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static string Hash(string file) { using(var input=File.OpenRead(file))return Hash(input); }
        static void Safe(string dest)
        {
            var path = Path.GetFullPath(dest);
            var parent = Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            Require(path.StartsWith(parent,StringComparison.OrdinalIgnoreCase),"Unexpected destination " + dest);
            for (var item=path;item!=null && item.Length>=parent.Length;item=Path.GetDirectoryName(item))
                if(File.Exists(item) || Directory.Exists(item))
                    Require((File.GetAttributes(item)&FileAttributes.ReparsePoint)==0,"Linked path: "+item);
        }
        static Dictionary<string,string> Current() => Package.GetAllRegisteredPackages().ToDictionary(p=>p.name,p=>p.version);

        static void Guard(int v)
        {
            Require(v==2||v==3,"Select MRTK2 or MRTK3.");
            Require(Application.unityVersion.StartsWith("2022.3."),"Use Unity 2022.3 LTS.");
            Require(EditorUserBuildSettings.activeBuildTarget==BuildTarget.Android,"Switch the build target to Android first.");
            Require(!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling && !BuildPipeline.isBuildingPlayer,"Wait for Edit Mode.");
            var keys=Current().Keys.Concat(((JObject)JObject.Parse(File.ReadAllText(Manifest))["dependencies"]).Properties().Select(p=>p.Name));
            Require(!keys.Any(k=>k.StartsWith(v==3?"com.microsoft.mixedreality.toolkit.":"org.mixedrealitytoolkit.")),
                "The other MRTK generation is installed. Use a separate project.");
            Require(!File.Exists(v==3?"Assets/SiNGRAY/Editor/G2LegacyDemo.cs":"Assets/SiNGRAY/NativeXR/Editor/G2ProjectSetup.cs"),
                "Another G2 adapter exists. Use one framework per project.");
            if(v==2) Require(!GraphicsSettings.currentRenderPipeline,"MRTK2 uses the Built-in 3D template.");
        }
        static void ConfigurePlayer(int v)
        {
            var obj = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").OfType<PlayerSettings>().First());
            var input=obj.FindProperty("activeInputHandler");
            Require(input!=null,"Set Active Input Handling manually, then restart Unity.");
            if(v==3 && input.intValue==0)input.intValue=1;
            if(v==2 && input.intValue==1)input.intValue=2;
            obj.ApplyModifiedPropertiesWithoutUndo();
            if (PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android)!=ScriptingImplementation.IL2CPP)
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android,ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
            if((int)PlayerSettings.Android.minSdkVersion<28)PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel28;
            if ((int)PlayerSettings.Android.targetSdkVersion<34)
                PlayerSettings.Android.targetSdkVersion=(AndroidSdkVersions)34;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.OpenGLES3});
            PlayerSettings.SetMobileMTRendering(UnityEditor.Build.NamedBuildTarget.Android,true);
        }

        static void InstallDeps(int v, bool fresh)
        {
            Guard(v);
            Safe(Manifest);
            Require(!File.Exists("Assets/XRFoundation/Core/Sdk/XR/Resources/XvXRManager.prefab") ||
                File.Exists("Assets/SiNGRAY/Editor/G2LegacyDemo.cs") || File.Exists("Assets/SiNGRAY/Editor/G2HandQuickStart.cs"),
                "Existing G2 SDK detected. Use a new project or a migration copy without the earlier SDK.");
            var current=Current();
            JObject root=JObject.Parse(File.ReadAllText(Manifest));
            var dependencies=(JObject)root["dependencies"];
            var previous=(JObject)dependencies.DeepClone();
            var pending=new Dictionary<string,string>();
            foreach (var item in Versions(v).Properties())
            {
                string key=item.Name, ver=(string)item.Value[0], file=(string)item.Value[1];
                bool unity=key.StartsWith("com.unity.");
                if(current.TryGetValue(key,out var have))
                {
                    if (have==ver && dependencies[key]!=null)continue;
                    if (have!=ver && !unity)
                        throw new InvalidOperationException(key+" "+have+" conflicts with "+ver+". Resolve in a project copy first.");
                    if (unity && dependencies[key]!=null && Version.TryParse(have,out var existing) && Version.TryParse(ver,out var wanted) && existing>=wanted)
                    {
                        Require(existing.Major==wanted.Major,"Incompatible major version of "+key);
                        continue;
                    }
                }
                if(dependencies[key]!=null && !fresh)
                    throw new InvalidOperationException("Resolve the version of "+key+" first. Tested version: "+ver);
                if(string.IsNullOrEmpty(file)) dependencies[key]=ver;
                else
                {
                    Require(Path.GetFileName(file)==file,"Invalid archive path.");
                    string dest=Prefix+file, archive=FileFor(file), expected=(string)item.Value[2];
                    Safe(dest);
                    Require(Hash(archive)==expected,"Archive check failed: "+file);
                    if(File.Exists(dest))Require(Hash(dest)==expected,"Existing file differs: "+dest);
                    else pending.Add(dest,archive);
                    dependencies[key]="file:"+dest.Substring("Packages/".Length);
                }
            }
            string backup="G2InstallBackup/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            Safe(backup);
            Directory.CreateDirectory(backup);
            foreach (var path in new[]{Manifest,"Packages/packages-lock.json","ProjectSettings/ProjectSettings.asset","ProjectSettings/GraphicsSettings.asset","ProjectSettings/EditorBuildSettings.asset"})
                if(File.Exists(path)) File.Copy(path,backup+"/"+Path.GetFileName(path));
            var record=BeginRecord(v);
            var player=CapturePlayer();
            foreach(var change in dependencies.Properties())
                RecordDelta(record,"deps",change.Name,previous[change.Name],change.Value);
            foreach(var file in pending)
                ((JObject)record["files"])[file.Key]=Hash(file.Value);
            SaveRecord(record);
            if(v==3)
            {
                var ar=Versions(v)[ArPackage];
                bool installingAr=!current.ContainsKey(ArPackage) && (string)ar[0]=="5.0.5" &&
                    (string)ar[2]=="d8d8cbde42de33ad27081770617e026ee2562eb10056dc7207d2b5adf484a468" &&
                    (string)dependencies[ArPackage]=="file:SiNGRAY-Dependencies/"+(string)ar[1];
                PrepareSimulation(record,installingAr);
            }
            Directory.CreateDirectory(Prefix);
            foreach(var file in pending)File.Copy(file.Value,file.Key);
            if(fresh)
            {
                ConfigurePlayer(v);
                var space=v==3?ColorSpace.Linear:ColorSpace.Gamma;
                if(PlayerSettings.colorSpace!=space)PlayerSettings.colorSpace=space;
                PlayerSettings.defaultInterfaceOrientation=UIOrientation.LandscapeLeft;
            }
            TrackPlayer(record,player);
            SaveRecord(record);
            var tmp=Manifest+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp,root.ToString());
            File.Replace(tmp,Manifest,null);
            Debug.Log("[G2-INSTALL] Dependency plan written. Backup: "+backup+". Restart Unity before importing assets.");
            if(!Application.isBatchMode)UnityEditor.PackageManager.Client.Resolve();
        }

        static void CheckDeps(int v)
        {
            var current=Current();
            foreach(var item in Versions(v).Properties())
            {
                Require(current.TryGetValue(item.Name,out var ver),"Missing "+item.Name+". Finish step 1 and restart Unity.");
                var expected=(string)item.Value[0];
                if(ver==expected)continue;
                Require(item.Name.StartsWith("com.unity.") && Version.TryParse(ver,out var installed) &&
                    Version.TryParse(expected,out var min) && installed.Major==min.Major && installed>=min,"Check "+item.Name+" version.");
            }
        }

        static string[] Groups(int v,bool demo)
        {
            var groups=new List<string>{"Core","MRTK"+v};
            if(v==3 && !File.Exists("Assets/XRI/Settings/Resources/InteractionLayerSettings.asset") &&
                AssetDatabase.FindAssets("t:InteractionLayerSettings",new[]{"Assets"}).Length==0) groups.Add("XRI");
            if(demo && !File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset") &&
                AssetDatabase.FindAssets("t:TMP_Settings",new[]{"Assets"}).Length==0)groups.Add("TMP");
            if(v==3 && demo)
            {
                foreach(var asset in AssetDatabase.GetAllAssetPaths())
                {
                    if(!asset.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) ||
                       asset=="Assets/SiNGRAY/Samples/zxing.dll")continue;
                    Require(!string.Equals(Path.GetFileName(asset),"zxing.dll",StringComparison.OrdinalIgnoreCase),
                        "Another ZXing library is present. Use a clean project or omit the samples.");
                }
                groups.Add("Hand3");
            }
            return groups.ToArray();
        }

        static bool CanUpdateFile(ZipArchiveEntry entry, JObject owned)
        {
            string path = entry.FullName;
            string previous = (string)owned[path];
            if (string.IsNullOrEmpty(previous) || Digest(path) != previous) return false;

            string metaPath = path + ".meta";
            var meta = entry.Archive.GetEntry(metaPath);
            if (meta == null) return false;
            using (var input = meta.Open())
            {
                string expected = Hash(input);
                if ((string)owned[metaPath] != expected || Digest(metaPath) != expected) return false;
            }
            var scene = SceneManager.GetSceneByPath(path);
            return !scene.IsValid() || !scene.isDirty;
        }

        static void ReplaceOwnedFile(ZipArchiveEntry entry, JObject owned, string backupRoot, List<string> replaced)
        {
            string path = entry.FullName;
            string backup = backupRoot + path;
            string staged = backup + ".new";
            Safe(backup);
            Safe(staged);
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            try
            {
                using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write))
                using (var input = entry.Open()) input.CopyTo(output);
                string next = Hash(staged);
                string previous = (string)owned[path];
                Require(CanUpdateFile(entry, owned), "File or metadata changed during import: " + path);
                File.Replace(staged, path, backup);
                replaced.Add(path);
                Require(Hash(backup) == previous, "File changed during replacement: " + path);
                owned[path] = next;
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }

        static void Import(int v,bool demo)
        {
            Guard(v);
            CheckDeps(v);
            var checks=JObject.Parse(File.ReadAllText(FileFor("checksums.json")));
            var created=new List<string>();
            var conflicts=new List<string>();
            var archives=new List<ZipArchive>();
            var missing=new List<ZipArchiveEntry>();
            var updates=new List<ZipArchiveEntry>();
            var record=BeginRecord(v);
            var owned=(JObject)record["files"];
            var groups=Groups(v,demo).ToList();
            // With samples omitted, update only individual sample assets already owned by this installation.
            var history = v == 3 ? JObject.Parse(File.ReadAllText(FileFor("upgrades.json"))) : new JObject();
            var sampleHistory = history["Hand3"] as JObject;
            bool keepInstalledSamples = !demo && sampleHistory != null &&
                sampleHistory.Properties().Any(item => item.Value.Values<string>().Contains((string)owned[item.Name]));
            if(keepInstalledSamples)groups.Add("Hand3");
            try
            {
                foreach(var group in groups)
                {
                    var previousFiles = history[group] as JObject;
                    var path=FileFor(group+".zip");
                    Require(Hash(path)==(string)checks[group],"Corrupt archive "+group);
                    var zip=ZipFile.OpenRead(path);
                    archives.Add(zip);
                    foreach(var entry in zip.Entries)
                    {
                        var dest=entry.FullName;
                        Require(dest.StartsWith("Assets/") && !dest.Contains("..") && !dest.Contains("\\"),"Invalid SDK path.");
                        if(keepInstalledSamples && group=="Hand3")
                        {
                            string asset=dest.EndsWith(".meta")?dest.Substring(0,dest.Length-5):dest;
                            var historyForAsset = sampleHistory[asset] as JArray;
                            if(historyForAsset == null || !historyForAsset.Values<string>().Contains((string)owned[asset]))continue;
                        }
                        Safe(dest);
                        var prior = previousFiles?[dest] as JArray;
                        string recorded = (string)owned[dest];
                        if(prior != null && recorded != null)
                        {
                            if (prior.Values<string>().Contains(recorded))
                            {
                                if (CanUpdateFile(entry, owned)) updates.Add(entry);
                                else conflicts.Add(dest + " (changed, missing, modified metadata, or unsaved scene)");
                            }
                            else
                            {
                                // A current receipt permits a no-op. Reject unknown receipts, including a deleted file.
                                using (var input = entry.Open())
                                    if (Hash(input) != recorded || Digest(dest) != recorded)
                                        conflicts.Add(dest + " (unexpected receipt, modified or missing file)");
                            }
                            continue;
                        }
                        if(dest.EndsWith(".meta"))
                        {
                            using(var read=new StreamReader(entry.Open()))
                            {
                                var match=System.Text.RegularExpressions.Regex.Match(read.ReadToEnd(),@"(?m)^guid: ([a-f0-9]{32})");
                                if(match.Success)
                                {
                                    var guid=match.Groups[1].Value;
                                    string other=AssetDatabase.GUIDToAssetPath(guid);
                                    if(!string.IsNullOrEmpty(other) && other!=dest.Substring(0,dest.Length-5))conflicts.Add(other+" already owns "+dest);
                                    if(File.Exists(dest))
                                    {
                                        if(!File.ReadAllText(dest).Contains("guid: "+guid))conflicts.Add(dest);
                                        continue;
                                    }
                                }
                            }
                        }
                        if(File.Exists(dest))
                        {
                            using(var input=entry.Open()) if(Hash(input)!=Hash(dest)) conflicts.Add(dest);
                        }
                        else missing.Add(entry);
                    }
                }
                Require(conflicts.Count==0,"Import stopped. No existing files were replaced. Resolve conflicts in a copy:\n"+string.Join("\n",conflicts.Distinct().Take(12)));
                var player=CapturePlayer();
                var additions=new Dictionary<string,string>();
                foreach(var entry in missing)
                {
                    string path=entry.FullName;
                    if(path.EndsWith(".meta") && (File.Exists(path.Substring(0,path.Length-5)) ||
                        Directory.Exists(path.Substring(0,path.Length-5)))) continue;
                    using(var input=entry.Open())additions.Add(path,Hash(input));
                }
                string backupRoot=Home+"panel-"+Stamp()+"/";
                var replaced=new List<string>();
                if(updates.Count>0)
                {
                    Safe(backupRoot+Path.GetFileName(Receipt));
                    Directory.CreateDirectory(backupRoot);
                    File.Copy(Receipt,backupRoot+Path.GetFileName(Receipt));
                }
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach(var entry in missing)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(entry.FullName));
                        using(var dst=new FileStream(entry.FullName,FileMode.CreateNew,FileAccess.Write))
                        using(var src=entry.Open()){ created.Add(entry.FullName); src.CopyTo(dst); }
                    }
                    foreach(var file in additions)owned[file.Key]=file.Value;
                    foreach(var entry in updates)ReplaceOwnedFile(entry,owned,backupRoot,replaced);
                    using(var settings=OpenPlayerSettings())
                    {
                        foreach(var field in new[]{"useCustomMainManifest","useCustomLauncherManifest","useCustomMainGradleTemplate",
                            "useCustomLauncherGradleManifest","useCustomBaseGradleTemplate","useCustomGradlePropertiesTemplate"})
                        {
                            var option=settings.FindProperty(field);
                            if(option!=null)option.boolValue=true;
                        }
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    TrackPlayer(record,player);
                    SaveRecord(record);
                }
                catch(Exception failure)
                {
                    var problems=new List<string>();
                    void Recover(Action action)
                    {
                        try { action(); }
                        catch(Exception error) { problems.Add(error.Message); }
                    }
                    foreach(string path in Enumerable.Reverse(replaced))
                        Recover(()=>File.Replace(backupRoot+path,path,null));
                    foreach(string path in Enumerable.Reverse(created))
                        Recover(()=>File.Delete(path));
                    Recover(()=>RestorePlayer(player,CapturePlayer(),new List<string>(),true));
                    if(problems.Count>0)
                        throw new InvalidOperationException("Check import recovery in "+backupRoot+
                            ". "+string.Join(" ",problems),failure);
                    throw;
                }
                finally { AssetDatabase.StopAssetEditing(); }
                Debug.Log("[G2-INSTALL] Imported "+created.Count+" new files and updated "+replaced.Count+
                    " SDK files. Wait for script compilation.");
            }
            finally {foreach(var z in archives)z.Dispose();}
            AssetDatabase.Refresh();
        }

        static void OpenDemo(int v)
        {
            Guard(v);
            CheckDeps(v);
            string type=v==3?"Singray.Installed.G2HandQuickStart":"Singray.Legacy.G2LegacyDemo";
            var method=Type.GetType(type+", Assembly-CSharp-Editor")?.GetMethod("Open",BindingFlags.Static|BindingFlags.Public);
            Require(method!=null,"Finish importing the SDK and wait for compilation.");
            using(TrackSetup()) method.Invoke(null,null);
        }

        static void OpenViewer()
        {
            const string path="Assets/Scenes/G2CameraViewer.unity";
            Require(File.Exists(path),"Import the MRTK3 samples first.");
            OpenAfterSetup(()=>OpenDemo(3),path);
        }

        static void OpenSpace()
        {
            const string path="Assets/Scenes/G2Space.unity";
            Require(File.Exists(path),"Import the MRTK3 samples first.");
            OpenAfterSetup(()=>OpenDemo(3),path);
        }

        static void OpenAfterSetup(Action setup,string path)
        {
            bool opened=false;
            void Observe(Scene scene,OpenSceneMode mode)
            {
                opened=scene.path=="Assets/Scenes/G2HandInteractionExamples.unity";
            }
            EditorSceneManager.sceneOpened+=Observe;
            try { setup(); }
            finally { EditorSceneManager.sceneOpened-=Observe; }
            if(opened && !SceneManager.GetActiveScene().isDirty)
                EditorSceneManager.OpenScene(path);
        }

    }
}
