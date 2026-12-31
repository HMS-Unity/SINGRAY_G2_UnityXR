using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Singray.Install
{
    public sealed partial class G2Installer
    {
        const string Home="G2InstallBackup/";
        const string Receipt=Home+"installed-v1.json";
        // Earlier MRTK 3 installations could own this exact archive. New installs use the Unity registry.
        const string HandsPackage="com.unity.xr.hands";
        const string LegacyHandsPath=Prefix+"com.unity.xr.hands-1.4.0.tgz";
        const string LegacyHandsHash="9d741c3463a695ddfa09b55bc45a0737b2c06f0ab9dc381c03c5397e1708c667";
        static string LegacyHandsReference => "file:"+LegacyHandsPath.Substring("Packages/".Length);
        const string Mrtk="Assets/MRTK.Generated/MRTKSettings.asset";
        const string Xr="Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        const string XrKey="com.unity.xr.management.loader_settings";
        const string Urp="Assets/Settings/XvXRUniversalRenderPipeline.asset";
        const string DefaultProfile="Packages/org.mixedrealitytoolkit.core/Configuration/Default Profiles/MRTKProfile.asset";
        static string Stamp() => DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
        static string Digest(string path) { Safe(path); return File.Exists(path)?Hash(path):""; }
        static void Swap(string path,string text)
        {
            Safe(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp=path+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp,text);
            if(File.Exists(path))File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        }
        static JObject ReadRecord()
        {
            Safe(Receipt);
            Require(File.Exists(Receipt),"No installation record. Earlier versions and manually copied files cannot be removed automatically. Restore a pre-install project copy or review files and dependencies manually.");
            var record=JObject.Parse(File.ReadAllText(Receipt));
            Require((int?)record["schema"]==1 && ((int?)record["track"]==2 || (int?)record["track"]==3)
                && record["files"] is JObject && record["settings"] is JObject && record["deps"] is JObject,
                "Invalid G2 installation record. Restore a verified copy.");
            return record;
        }
        static JObject BeginRecord(int version)
        {
            Safe(Receipt);
            if(File.Exists(Receipt))
            {
                var existing=ReadRecord();
                Require((int)existing["track"]==version,"Use the original MRTK generation or a separate project.");
                return existing;
            }
            return new JObject {["schema"]=1,["track"]=version,["files"]=new JObject(),["settings"]=new JObject(),
                ["deps"]=new JObject(),["playerBefore"]=new JObject(),["playerAfter"]=new JObject()};
        }
        static void SaveRecord(JObject record) => Swap(Receipt,record.ToString());
        static void RecordDelta(JObject record,string section,string key,JToken before,JToken after)
        {
            var map=(JObject)record[section];
            if(JToken.DeepEquals(before,after))return;
            if(map[key]==null || !JToken.DeepEquals(map[key]["after"],before))
                map[key]=new JObject{["before"]=before,["after"]=after};
            else map[key]["after"]=after;
        }
        static void TrackPlayer(JObject record,JObject before)
        {
            var after=CapturePlayer();
            bool pairChanged=!JToken.DeepEquals(before[BackendKey],after[BackendKey]) ||
                !JToken.DeepEquals(before[ArchitectureKey],after[ArchitectureKey]);
            if(pairChanged)
            {
                if(!JToken.DeepEquals(record["playerAfter"][BackendKey],before[BackendKey]) ||
                    !JToken.DeepEquals(record["playerAfter"][ArchitectureKey],before[ArchitectureKey]))
                {
                    record["playerBefore"][BackendKey]=before[BackendKey];
                    record["playerBefore"][ArchitectureKey]=before[ArchitectureKey];
                }
                record["playerAfter"][BackendKey]=after[BackendKey];
                record["playerAfter"][ArchitectureKey]=after[ArchitectureKey];
            }
            foreach(var field in after.Properties())
            {
                if(field.Name==BackendKey || field.Name==ArchitectureKey || JToken.DeepEquals(field.Value,before[field.Name]))continue;
                if(!JToken.DeepEquals(record["playerAfter"][field.Name],before[field.Name]))
                    record["playerBefore"][field.Name]=before[field.Name];
                record["playerAfter"][field.Name]=field.Value;
            }
        }
        static string RegisteredXR() => EditorBuildSettings.TryGetConfigObject(XrKey,out Object asset) && asset ? AssetDatabase.GetAssetPath(asset):"";
        static string Pipeline() => GraphicsSettings.defaultRenderPipeline ? AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline):"";
        static IDisposable TrackSetup() => File.Exists(Receipt)?new SetupScope():null;
        sealed class SetupScope : IDisposable
        {
            readonly JObject record=ReadRecord();
            readonly JObject player=CapturePlayer();
            readonly string xr=RegisteredXR(),urp=Pipeline();
            readonly Dictionary<string,string> original=new Dictionary<string,string>();
            readonly Dictionary<string,byte[]> bytes=new Dictionary<string,byte[]>();
            public SetupScope()
            {
                foreach(var path in new[]{Xr,Mrtk})
                {
                    original[path]=Digest(path);
                    if(original[path]!="")
                        Require(!AssetDatabase.LoadAllAssetsAtPath(path).Any(o=>o && EditorUtility.IsDirty(o)),
                            "Save settings before setup: "+path);
                    original[path+".meta"]=Digest(path+".meta");
                    if(original[path]!="")bytes[path]=File.ReadAllBytes(path);
                }
            }
            public void Dispose()
            {
                TrackPlayer(record,player);
                RecordDelta(record,"settings","xr",xr,RegisteredXR());
                RecordDelta(record,"settings","urp",urp,Pipeline());
                foreach(var path in original.Keys)
                {
                    var after=Digest(path);
                    if(after=="" || original[path]==after)continue;
                    var previous=record["settings"][path];
                    if(previous!=null && (string)previous["after"]!=original[path]) continue;
                    if(path.EndsWith(".meta") && original[path]!="") continue;
                    if(original[path]!="" && previous==null)
                    {
                        var backup=Home+"Settings/"+original[path]+".asset";
                        Safe(backup);
                        Directory.CreateDirectory(Path.GetDirectoryName(backup));
                        if(!File.Exists(backup))File.WriteAllBytes(backup,bytes[path]);
                        Require(Digest(backup)==original[path],"Check the settings backup.");
                    }
                    RecordDelta(record,"settings",path,original[path],after);
                }
                SaveRecord(record);
            }
        }

        static void RepairEditor()
        {
            Guard(3);
            var type=Type.GetType("MixedReality.Toolkit.Editor.MRTKSettings, MixedReality.Toolkit.Core.Editor");
            Require(type!=null,"Install MRTK 3 dependencies and restart Unity first.");
            var settings=AssetDatabase.LoadAssetAtPath(Mrtk,type);
            Require(settings,"Open the Hand demo or configure the MRTK rig first.");
            var getter=type.GetMethod("GetProfileForBuildTarget");
            Require(getter!=null,"Check the MRTK 3 package version.");
            var current=getter.Invoke(settings,new object[]{BuildTargetGroup.Standalone}) as Object;
            if(current)
            {
                Debug.Log("[G2-INSTALL] Kept the existing Standalone profile: "+AssetDatabase.GetAssetPath(current)+". Check Synthetic Hands and Hands Aggregator in custom profiles.");
                return;
            }
            var profile=AssetDatabase.LoadAssetAtPath(DefaultProfile,getter.ReturnType);
            Require(profile,"Restore the official MRTK 3 default profile.");
            using(TrackSetup())
            {
                Undo.RecordObject(settings,"Enable Editor hand simulation");
                type.GetMethod("SetProfileForBuildTarget").Invoke(settings,new object[]{BuildTargetGroup.Standalone,profile});
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
            Debug.Log("[G2-INSTALL] Added the official Editor profile. Android settings are unchanged.");
        }


        // Read each serialized option from a fresh object. A stale snapshot could overwrite
        // a previous setter or a customer's changes in the same PlayerSettings asset.
        static SerializedObject OpenPlayerSettings()
        {
            return new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")
                .OfType<PlayerSettings>().First());
        }

        static JToken ReadPlayerOption(string field)
        {
            using (var settings = OpenPlayerSettings())
            {
                var option = settings.FindProperty(field);
                if (option == null) throw new NotSupportedException(field);
                if (field == "activeInputHandler") return option.intValue;
                return option.boolValue;
            }
        }

        static void WritePlayerOption(string field, JToken value)
        {
            using (var settings = OpenPlayerSettings())
            {
                var option = settings.FindProperty(field);
                if (option == null) throw new NotSupportedException(field);
                if (field == "activeInputHandler") option.intValue = (int)value;
                else option.boolValue = (bool)value;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static JObject ReadAndroidGraphics()
        {
            return new JObject
            {
                ["auto"] = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android),
                ["apis"] = new JArray(PlayerSettings.GetGraphicsAPIs(BuildTarget.Android).Select(api => api.ToString()))
            };
        }

        static void WriteAndroidGraphics(JToken value)
        {
            const BuildTarget target = BuildTarget.Android;
            if (value["auto"]?.Type != JTokenType.Boolean || !(value["apis"] is JArray list))
                throw new InvalidDataException("Incomplete graphics API snapshot.");
            bool automatic = (bool)value["auto"];
            var apis = list.Select(token => (GraphicsDeviceType)Enum.Parse(typeof(GraphicsDeviceType), (string)token)).ToArray();
            if (apis.Length == 0 && !automatic) throw new InvalidDataException("Empty manual graphics API list.");

            // Restore the ordered list in manual mode, then reinstate the original Auto flag.
            bool previousAuto = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            var previous = PlayerSettings.GetGraphicsAPIs(target);
            try
            {
                if (previousAuto) PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                if (apis.Length != 0 && !previous.SequenceEqual(apis)) PlayerSettings.SetGraphicsAPIs(target, apis);
                if (automatic) PlayerSettings.SetUseDefaultGraphicsAPIs(target, true);
            }
            catch
            {
                try
                {
                    if (previous.Length != 0) PlayerSettings.SetGraphicsAPIs(target, previous);
                }
                finally { PlayerSettings.SetUseDefaultGraphicsAPIs(target, previousAuto); }
                throw;
            }
        }

        // Use a fixed list of writable fields. Never turn a key from the backup into a property path.
        static void VisitPlayerFields(Action<string, Func<JToken>, Action<JToken>> visit)
        {
            void EnumField<T>(string key, Func<T> read, Action<T> write) where T : struct, Enum
            {
                visit(key, () => read().ToString(), token => write((T)Enum.Parse(typeof(T), (string)token)));
            }

            foreach (string field in new[] { "activeInputHandler", "useCustomMainManifest", "useCustomLauncherManifest",
                "useCustomMainGradleTemplate", "useCustomLauncherGradleManifest", "useCustomBaseGradleTemplate",
                "useCustomGradlePropertiesTemplate" })
                visit(field, () => ReadPlayerOption(field), token => WritePlayerOption(field, token));

            const BuildTargetGroup android = BuildTargetGroup.Android;
            EnumField("Android.scriptingBackend", () => PlayerSettings.GetScriptingBackend(android),
                v => PlayerSettings.SetScriptingBackend(android, v));
            EnumField("Android.targetArchitectures", () => PlayerSettings.Android.targetArchitectures,
                v => PlayerSettings.Android.targetArchitectures = v);
            EnumField("Android.minSdkVersion", () => PlayerSettings.Android.minSdkVersion,
                v => PlayerSettings.Android.minSdkVersion = v);
            EnumField("Android.targetSdkVersion", () => PlayerSettings.Android.targetSdkVersion,
                v => PlayerSettings.Android.targetSdkVersion = v);
            visit("Android.graphicsAPIs", ReadAndroidGraphics, WriteAndroidGraphics);
            var mobile = UnityEditor.Build.NamedBuildTarget.Android;
            visit("Android.mobileMTRendering", () => PlayerSettings.GetMobileMTRendering(mobile),
                token => PlayerSettings.SetMobileMTRendering(mobile, (bool)token));
            EnumField("colorSpace", () => PlayerSettings.colorSpace, v => PlayerSettings.colorSpace = v);
            EnumField("defaultInterfaceOrientation", () => PlayerSettings.defaultInterfaceOrientation,
                v => PlayerSettings.defaultInterfaceOrientation = v);
        }

        static JObject CapturePlayer()
        {
            var snapshot = new JObject();
            VisitPlayerFields((field, read, write) =>
            {
                try { snapshot[field] = read(); }
                catch (Exception) { snapshot[field] = JValue.CreateNull(); }
            });
            return snapshot;
        }

        const string BackendKey = "Android.scriptingBackend";
        const string ArchitectureKey = "Android.targetArchitectures";

        // Unity can silently clear ARM64 when switching to Mono. Compare both values
        // before writing either, then set and check the architecture after the backend.
        static void RestoreAndroidPair(JObject before, JObject after, List<string> report, bool apply)
        {
            const BuildTargetGroup android = BuildTargetGroup.Android;
            if (JToken.DeepEquals(before?[BackendKey], after?[BackendKey]) &&
                JToken.DeepEquals(before?[ArchitectureKey], after?[ArchitectureKey])) return;
            var backend = PlayerSettings.GetScriptingBackend(android);
            var architecture = PlayerSettings.Android.targetArchitectures;
            if ((string)after?[BackendKey] != backend.ToString() ||
                (string)after?[ArchitectureKey] != architecture.ToString())
            {
                report.Add("Keep PlayerSettings Android backend and architectures together (changed or incomplete snapshot).");
                return;
            }
            if (!Enum.TryParse((string)before?[BackendKey], out ScriptingImplementation originalBackend) ||
                !Enum.TryParse((string)before?[ArchitectureKey], out AndroidArchitecture originalArchitecture) ||
                originalArchitecture == AndroidArchitecture.None)
            {
                report.Add("Review PlayerSettings Android backend and architectures (invalid original pair).");
                return;
            }
            string change = "PlayerSettings Android backend and architectures " + backend + " / " + architecture +
                " -> " + originalBackend + " / " + originalArchitecture;
            if (!apply) { report.Add("Restore " + change); return; }
            if (originalBackend != backend) PlayerSettings.SetScriptingBackend(android, originalBackend);
            PlayerSettings.Android.targetArchitectures = originalArchitecture;
            if (PlayerSettings.GetScriptingBackend(android) != originalBackend ||
                PlayerSettings.Android.targetArchitectures != originalArchitecture)
                throw new InvalidOperationException("Could not restore " + change);
            report.Add("Restored " + change);
        }

        static void RestorePlayer(JObject before, JObject after, List<string> report, bool apply)
        {
            RestoreAndroidPair(before, after, report, apply);
            string Show(JToken value) => value.ToString(Newtonsoft.Json.Formatting.None);
            VisitPlayerFields((field, read, write) =>
            {
                if (field == BackendKey || field == ArchitectureKey) return;
                JToken original = before?[field], installed = after?[field];
                if (JToken.DeepEquals(original, installed)) return;
                string label = "PlayerSettings." + field;
                if (original == null || installed == null || original.Type == JTokenType.Null || original.Type != installed.Type)
                {
                    report.Add("Keep " + label + " (incomplete or incompatible snapshot).");
                    return;
                }
                try
                {
                    var current = read();
                    if (!JToken.DeepEquals(current, installed))
                    {
                        report.Add("Keep " + label + " = " + Show(current) + (JToken.DeepEquals(current, original)
                            ? " (already restored)." : " (changed since installation from " + Show(installed) + ")."));
                        return;
                    }
                    string change = label + " " + Show(current) + " -> " + Show(original);
                    if (field == "activeInputHandler") change += " (restart Unity after uninstall)";
                    if (!apply) { report.Add("Restore " + change); return; }
                    write(original);
                    var actual = read();
                    report.Add(JToken.DeepEquals(actual, original)
                        ? "Restored " + change
                        : "Review " + change + " (Unity returned " + Show(actual) + ").");
                }
                catch (Exception e) { report.Add("Review " + label + " (could not verify or restore: " + e.Message + ")."); }
            });
        }


        sealed class Removal
        {
            internal JObject record,manifest;
            internal bool resetPipeline,unregister,resolve,removeAr,archiveLegacyHands;
            internal readonly Dictionary<string,string> move=new Dictionary<string,string>();
            internal readonly Dictionary<string,string> restore=new Dictionary<string,string>();
            internal readonly List<string> notes=new List<string>(),stop=new List<string>();
            internal readonly HashSet<string> folders=new HashSet<string>();
            internal string Report => string.Join("\n",stop.Select(s=>"STOP "+s).Concat(notes)
                .Concat(move.Keys.OrderBy(s=>s).Select(s=>"Archive "+s)));
            internal string Summary => "MRTK "+record["track"]+" | "+move.Count+" files to archive | "+stop.Count+" blockers";
        }

        static Dictionary<string,string> Catalog(int v,HashSet<string> folders)
        {
            var result=new Dictionary<string,string>();
            var index=JObject.Parse(File.ReadAllText(FileFor("catalog.json")));
            foreach(var group in v==3?new[]{"Core","MRTK3","TMP","XRI","Hand3"}:new[]{"Core","MRTK2","TMP"})
            {
                string path=FileFor(group+".zip");
                var expected=(JObject)index[group];
                using(var zip=ZipFile.OpenRead(path))
                foreach(var entry in zip.Entries)
                {
                    var p=entry.FullName;
                    Require(p.StartsWith("Assets/",StringComparison.Ordinal) && !p.Contains("\\") && !p.Contains(":") &&
                        !p.Contains("..") && !p.Contains("//"),"Unexpected SDK path.");
                    Require(expected[p]!=null,"Missing SDK catalog entry.");
                    result[p]=(string)expected[p];
                }
            }
            foreach(var p in result.Keys)
                if(p.EndsWith(".meta")&&!result.ContainsKey(p.Substring(0,p.Length-5)))folders.Add(p);
            foreach(var item in Versions(v).Properties())
            {
                string name=(string)item.Value[1];
                if(string.IsNullOrEmpty(name))continue;
                Require(name==Path.GetFileName(name) && name.EndsWith(".tgz"),"Unexpected dependency name.");
                result[Prefix+name]=(string)item.Value[2];
            }
            return result;
        }
        static void PlanDependencies(Removal plan,bool revert)
        {
            Safe(Manifest);
            plan.manifest=JObject.Parse(File.ReadAllText(Manifest));
            var deps=(JObject)plan.manifest["dependencies"];
            if(!revert){plan.notes.Add("Keep UPM dependencies and local dependency archives.");return;}
            var versions=Versions((int)plan.record["track"]);
            foreach(var field in ((JObject)plan.record["deps"]).Properties())
            {
                var item=versions[field.Name];
                Require(item!=null,"Unknown dependency in record.");
                var expected=string.IsNullOrEmpty((string)item[1])?(string)item[0]:"file:"+Prefix.Substring(9)+(string)item[1];
                bool legacyHands=field.Name==HandsPackage && (int)plan.record["track"]==3 &&
                    (string)field.Value["after"]==LegacyHandsReference;
                if(legacyHands)expected=LegacyHandsReference;
                Require((string)field.Value["after"]==expected,"Unexpected dependency version in record.");
                if((string)deps[field.Name]!=expected)
                {
                    plan.notes.Add("Keep changed dependency "+field.Name);
                    continue;
                }
                if(legacyHands)
                {
                    if((string)plan.record["files"][LegacyHandsPath]!=LegacyHandsHash || Digest(LegacyHandsPath)!=LegacyHandsHash)
                    {
                        plan.notes.Add("Keep XR Hands. The original local archive is unowned, missing or modified.");
                        continue;
                    }
                    plan.archiveLegacyHands=true;
                }
                string original=(string)field.Value["before"];
                if(original==null)
                {
                    deps.Remove(field.Name);
                    if(field.Name==ArPackage)plan.removeAr=true;
                }
                else deps[field.Name]=original;
                plan.notes.Add("Restore "+field.Name+" -> "+(original??"(remove direct dependency)"));
                plan.resolve=true;
            }
        }
        static void PlanSettings(Removal plan)
        {
            var s=plan.record["settings"];
            RestorePlayer((JObject)plan.record["playerBefore"],(JObject)plan.record["playerAfter"],plan.notes,false);
            plan.resetPipeline=Pipeline()==Urp && (string)s["urp"]?["after"]==Urp && (string)s["urp"]?["before"]=="";
            if(plan.resetPipeline)plan.notes.Add("Restore the previously empty default render pipeline.");
            else if(Pipeline()==Urp && plan.move.ContainsKey(Urp))plan.stop.Add("Assign a different default render pipeline before removing the sample asset.");
            foreach(var path in new[]{Xr,Mrtk})
            {
                var current=Digest(path);
                var data=s[path];
                if(current=="")continue;
                var meta=path+".meta";
                var metaDigest=Digest(meta);
                bool modified=AssetDatabase.LoadAllAssetsAtPath(path).Any(o=>o && EditorUtility.IsDirty(o));
                if(data!=null && (string)data["after"]==current && !modified)
                {
                    string original=(string)data["before"];
                    if(original=="")
                    {
                        if(metaDigest!="" && (string)s[meta]?["after"]!=metaDigest)
                        {
                            plan.stop.Add("Check changed settings metadata "+meta);
                            continue;
                        }
                        plan.move[path]=current;
                        if(metaDigest!="")plan.move[meta]=metaDigest;
                    }
                    else
                    {
                        Require(System.Text.RegularExpressions.Regex.IsMatch(original,"^[0-9a-f]{64}$"),"Unexpected settings hash.");
                        var source=Home+"Settings/"+original+".asset";
                        Require(Digest(source)==original,"Settings backup missing or changed: "+path);
                        plan.move[path]=current;
                        plan.restore[path]=source;
                        plan.notes.Add("Restore original contents of "+path);
                    }
                }
                else
                {
                    plan.notes.Add("Keep existing or modified settings "+path);
                    var dependency=path==Xr?"Assets/SiNGRAY/NativeXR/Integration/G2NativeXRLoader.asset":"Assets/SiNGRAY/MRTK3/Settings/G2MrtkProfile.asset";
                    if(plan.move.ContainsKey(dependency) && AssetDatabase.GetDependencies(path,true).Contains(dependency))
                        plan.stop.Add("Detach the G2 reference in "+path+" or restore the settings saved at installation.");
                }
            }
            plan.unregister=RegisteredXR()==Xr && (string)s["xr"]?["before"]=="" && (string)s["xr"]?["after"]==Xr &&
                (plan.move.ContainsKey(Xr)||!File.Exists(Xr));
            if(plan.unregister)plan.notes.Add("Remove the Android XR settings registration added during setup.");
        }

        static void EditMode()
        {
            Require(!EditorApplication.isCompiling && !EditorApplication.isUpdating && !EditorApplication.isPlayingOrWillChangePlaymode &&
                !BuildPipeline.isBuildingPlayer && PrefabStageUtility.GetCurrentPrefabStage()==null,
                "Close Prefab Mode and wait for Edit Mode and a stable Asset Database.");
        }
        static Removal Preview(bool revert)
        {
            try
            {
                if(!Application.isBatchMode)EditorUtility.DisplayProgressBar("G2 SDK","Verifying the install record and files...",0.1f);
                return ReviewFiles(revert);
            }
            finally { if(!Application.isBatchMode)EditorUtility.ClearProgressBar(); }
        }
        static Removal ReviewFiles(bool revert)
        {
            EditMode();
            var plan=new Removal{record=ReadRecord()};
            var allowed=Catalog((int)plan.record["track"],plan.folders);
            var owned=(JObject)plan.record["files"];
            PlanDependencies(plan,revert);
            foreach(var item in owned.Properties())
            {
                string path=item.Name;
                string published;
                if(path==LegacyHandsPath && (int)plan.record["track"]==3 && (string)item.Value==LegacyHandsHash)
                {
                    if(!plan.archiveLegacyHands)
                    {
                        if(revert)plan.notes.Add("Keep local XR Hands archive "+path);
                        continue;
                    }
                    published=LegacyHandsHash;
                }
                else Require(allowed.TryGetValue(path,out published) && (string)item.Value==published,
                        "Unrecognized file or version in the record. Use the original installer. Check "+path);
                if(path.StartsWith(Prefix))
                {
                    if(!revert || ((JObject)plan.manifest["dependencies"]).Properties().Select(pair=>(string)pair.Value).Any(value=>value!=null && value.IndexOf(Path.GetFileName(path),StringComparison.OrdinalIgnoreCase)>=0))
                        continue;
                }
                string hash=Digest(path);
                if(hash==""){plan.notes.Add("Already absent "+path);continue;}
                if(hash!=published){plan.notes.Add("Keep modified "+path);continue;}
                plan.move[path]=hash;
            }
            foreach(string key in owned.Properties().Select(i=>i.Name))
            {
                if(!key.StartsWith("Assets/") || plan.folders.Contains(key))continue;
                string path=key.EndsWith(".meta")?key.Substring(0,key.Length-5):key;
                string meta=path+".meta";
                if((File.Exists(path) && !plan.move.ContainsKey(path)) || (File.Exists(meta) && !plan.move.ContainsKey(meta)))
                {
                    if(plan.move.Remove(path)|plan.move.Remove(meta))plan.notes.Add("Keep the asset and its metadata together: "+path);
                    if(File.Exists(path) && (path.EndsWith(".cs") || path.EndsWith(".asmdef") || path.EndsWith(".unity") || path.EndsWith(".prefab")))
                        if(!plan.stop.Contains("Review modified code or scene "+path))plan.stop.Add("Review modified code or scene "+path);
                }
            }
            if(!Application.isBatchMode)EditorUtility.DisplayProgressBar("G2 SDK","Checking project settings and asset references...",0.8f);
            PlanSettings(plan);
            ReviewSimulationRemoval(plan);
            foreach(var scene in EditorBuildSettings.scenes)
                if(plan.move.ContainsKey(scene.path))plan.notes.Add("Remove sample build entry "+scene.path);
            foreach(string asset in AssetDatabase.GetAllAssetPaths())
            {
                if(!asset.StartsWith("Assets/") || plan.move.ContainsKey(asset) || !File.Exists(asset))continue;
                var extension=Path.GetExtension(asset).ToLowerInvariant();
                if(extension!=".unity" && extension!=".prefab" && extension!=".asset" && extension!=".mat" && extension!=".controller")continue;
                var dependency=AssetDatabase.GetDependencies(asset,true).FirstOrDefault(p=>plan.move.ContainsKey(p) && !plan.restore.ContainsKey(p));
                if(dependency!=null)plan.stop.Add("Detach "+asset+" from "+dependency+" first.");
            }
            plan.notes.Add("Keep the installer and project backups. Review custom scripts and indirect dependencies separately.");
            return plan;
        }



        static string Uninstall(bool revert,string reviewed)
        {
            EditMode();
            Require(!Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty),
                "Save or close modified scenes before uninstalling.");
            AssetDatabase.SaveAssets();
            var plan=Preview(revert);
            Require(plan.stop.Count==0 && plan.Report==reviewed,"The preview changed. Review the current plan again.");
            var backup=Home+"Uninstall-"+Stamp()+"/";
            Safe(backup);
            Directory.CreateDirectory(backup);
            foreach(var p in new[]{Receipt,Manifest,"Packages/packages-lock.json","ProjectSettings/EditorBuildSettings.asset",
                "ProjectSettings/GraphicsSettings.asset","ProjectSettings/ProjectSettings.asset"})
            {
                Safe(p);
                if(File.Exists(p))File.Copy(p,backup+Path.GetFileName(p));
            }
            var report=backup+"Report.txt";
            File.WriteAllText(report,"Uninstall preview\n"+plan.Report+"\n\nActions\n");
            foreach(var p in plan.move)
            {
                Require(Digest(p.Key)==p.Value,"File changed. Review "+p.Key);
                Require((File.GetAttributes(p.Key)&FileAttributes.ReadOnly)==0,"Read-only file: "+p.Key);
                if(!plan.folders.Contains(p.Key))
                    using(File.Open(p.Key,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){}
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var taken=new List<string>();
            var actions=new List<string>();
            var scenes=EditorBuildSettings.scenes;
            var pipeline=GraphicsSettings.defaultRenderPipeline;
            var player=CapturePlayer();
            var registration=RegisteredXR();
            bool manifestWritten=false;
            AssetDatabase.StartAssetEditing();
            try
            {
                if(plan.resetPipeline)GraphicsSettings.defaultRenderPipeline=null;
                if(plan.unregister)EditorBuildSettings.RemoveConfigObject(XrKey);
                if(scenes.Any(s=>plan.move.ContainsKey(s.path)))
                    EditorBuildSettings.scenes=scenes.Where(s=>!plan.move.ContainsKey(s.path)).ToArray();
                foreach(var p in plan.move.Keys.OrderBy(p=>plan.folders.Contains(p)?1:0).ThenByDescending(p=>p.Length))
                {
                    if(plan.folders.Contains(p))
                    {
                        var dir=p.Substring(0,p.Length-5);
                        Safe(dir);
                        if(File.Exists(dir) || (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()))
                        { actions.Add("Kept nonempty folder metadata "+p);continue; }
                        if(Directory.Exists(dir))Directory.Delete(dir,false);
                    }
                    Safe(p);
                    var dest=backup+p;
                    Safe(dest);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Move(p,dest);
                    taken.Add(p);
                    if(plan.restore.TryGetValue(p,out var old))File.Copy(old,p);
                }
                RestorePlayer((JObject)plan.record["playerBefore"],(JObject)plan.record["playerAfter"],actions,true);
                if(plan.resolve){Swap(Manifest,plan.manifest.ToString());manifestWritten=true;}
                AssetDatabase.SaveAssets();
                File.AppendAllText(report,"Archived "+taken.Count+" files.\n"+string.Join("\n",actions)+"\n");
                File.Move(Receipt,backup+"completed.json");
            }
            catch(Exception problem)
            {
                var problems=new List<string>();
                void Recover(Action action)
                {
                    try {action();}
                    catch(Exception e){problems.Add(e.Message);}
                }
                if(manifestWritten)Recover(()=>Swap(Manifest,File.ReadAllText(backup+"manifest.json")));
                foreach(var p in taken.AsEnumerable().Reverse())
                    Recover(()=>
                    {
                        if(File.Exists(p) && plan.restore.TryGetValue(p,out var old) && Digest(p)==Digest(old))
                            File.Move(p,backup+"partial-"+Path.GetFileName(p));
                        Directory.CreateDirectory(Path.GetDirectoryName(p));
                        if(plan.folders.Contains(p))Directory.CreateDirectory(p.Substring(0,p.Length-5));
                        File.Move(backup+p,p);
                    });
                Recover(()=>GraphicsSettings.defaultRenderPipeline=pipeline);
                Recover(()=>EditorBuildSettings.scenes=scenes);
                if(plan.unregister && registration==Xr)
                    Recover(()=>
                    {
                        var obj=AssetDatabase.LoadMainAssetAtPath(Xr);
                        if(obj)EditorBuildSettings.AddConfigObject(XrKey,obj,true);
                    });
                Recover(()=>RestorePlayer(player,CapturePlayer(),actions,true));
                Recover(()=>AssetDatabase.SaveAssets());
                Recover(()=>File.AppendAllText(report,"Interrupted. Review the backup before retrying.\n"+problem+"\n"+string.Join("\n",problems)));
                throw new InvalidOperationException("Uninstall interrupted. Check "+backup+" before retrying. "+problem.Message+" "+string.Join(" ",problems));
            }
            finally { AssetDatabase.StopAssetEditing(); }
            if(actions.Any(a=>a.StartsWith("Review ")))
                Debug.LogWarning("[G2-INSTALL] Some settings need manual review. See "+report);
            Debug.Log("[G2-INSTALL] Archived "+taken.Count+" files. Restart Unity and review "+report);
            if(plan.resolve && !Application.isBatchMode)UnityEditor.PackageManager.Client.Resolve();
            AssetDatabase.Refresh();
            return report;
        }

        bool rollbackPackages;
        Removal preview;
        Vector2 reviewScroll;
        void DrawUninstall()
        {
            bool option=EditorGUILayout.ToggleLeft(new GUIContent("Restore dependencies", "Only for isolated projects. Shared packages may be removed."),rollbackPackages,EditorStyles.boldLabel,GUILayout.Height(24));
            if(option!=rollbackPackages){rollbackPackages=option;preview=null;}
            if(option)EditorGUILayout.HelpBox("Shared packages may be removed. Use an isolated project.",MessageType.Warning);
            GUILayout.Space(6);
            if(GUILayout.Button(new GUIContent("Preview SDK uninstall", "Check SDK references first. A recorded installation from preview.15 or later is required."),GUILayout.Height(34)))
            {
                preview=null;
                try {preview=Preview(rollbackPackages);failed=false;message=null;}
                catch(Exception e){failed=true;message=e.GetBaseException().Message;}
            }
            if(preview==null)return;
            EditorGUILayout.HelpBox("Back up your project before uninstalling.\n"+preview.Summary,preview.stop.Count>0?MessageType.Warning:MessageType.Info);
            if(GUILayout.Button("Copy uninstall report"))EditorGUIUtility.systemCopyBuffer=preview.Report;
            reviewScroll=EditorGUILayout.BeginScrollView(reviewScroll,GUILayout.Height(160));
            foreach(string line in preview.Report.Split('\n'))
                GUILayout.Label(line,EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();
            using(new EditorGUI.DisabledScope(preview.stop.Count!=0))
            {
                if(!GUILayout.Button("Uninstall SDK...",GUILayout.Height(30)))return;
                if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
                if(!EditorUtility.DisplayDialog("Uninstall G2 SDK?",preview.Summary+
                    "\nClose all scenes, archive recorded files and restore eligible settings? "+
                    (rollbackPackages?"Restore the listed package dependencies.":"Keep package dependencies.")+
                    " Restart Unity afterwards. Backups stay in G2InstallBackup.","Uninstall SDK","Cancel"))return;
                try
                {
                    string report=Uninstall(rollbackPackages,preview.Report);
                    failed=File.ReadLines(report).Any(l=>l.StartsWith("Review PlayerSettings"));
                    message=(failed?"Some settings need manual review. ":"")+"Restart Unity. Review "+report+". To remove the installer, use Package Manager after checking the project.";
                }
                catch(Exception e){failed=true;message=e.GetBaseException().Message;Debug.LogException(e);}
                finally {preview=null;rollbackPackages=false;}
            }
        }
    }
}

