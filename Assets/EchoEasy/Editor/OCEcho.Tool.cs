using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

public static partial class OCEcho
{
    internal sealed class Estimate
    {
        public string Error;
        public int Channels, Existing, PerClone, Live, Total, Banks;
        public int PhysBonesNow, PhysBonesAfter, ContactsNow, SyncedBits;
        public float Seconds;
        public bool Sps;
        public string SpsNote;
        public string OptimizerNote;
        public string[] NotCopied = new string[0];
        public string[] SameName = new string[0];
        public EchoBudgetResult Budget;
        public EchoPlan Plan;
        public int PhysBonesEach;
        public bool Exact;
        public int SpsPuppets;
        public int BuildConstraints, BuildContacts, BuildPhysBones;
        public int SpsConstraintsEach, SpsContactsEach, SpsPhysBonesEach;
        public int BuiltTotal => Total + BuildConstraints;
    }

    internal const int PhysBoneCap = 256;

    internal static List<string> FitProblems(Estimate e)
    {
        var problems = new List<string>();
        if (e.Error != null) { problems.Add(e.Error); return problems; }
        if (e.BuiltTotal > SdkConstraintCap)
            problems.Add($"{e.BuiltTotal:N0} constraints{(e.Exact ? "" : " (with the build reserve)")}: VRChat allows {SdkConstraintCap:N0}");
        int physBones = e.PhysBonesAfter + e.BuildPhysBones;
        if (physBones > PhysBoneCap) problems.Add($"{physBones} PhysBones: VRChat allows {PhysBoneCap}");
        int contacts = e.ContactsNow + e.BuildContacts;
        if (e.Exact && contacts > SdkContactCap) problems.Add($"{contacts} contacts: VRChat allows {SdkContactCap}");
        return problems;
    }
    internal const int BuildReserve = 90;
    internal static int ReserveFor(int spsPuppets) => Math.Max(BuildReserve, 30 + 30 * spsPuppets);
    internal const string QuickCheckFolder = ToolAssetRoot + "/_quickcheck";
    static string assetRootOverride;

    internal static string MeasuredKey(GameObject root, EchoEasySettings settings)
    {
        var c = settings.Current();
        c.poses = 0; c.posesPerSecond = 0; c.loopBlendSeconds = 0f; c.menuFolder = "";
        c.clones = 0; c.swap = new List<bool>();
        c.kind = default; c.stillClones = 0; c.smoothCurve = false;
        c.pocket = c.speeds = c.decoy = c.hop = false;
        string hidden = string.Join(",", settings.hideOnClones.Where(h => h).Select(h => IdentityOf(h)));
        string pieces = string.Join(",", SpsPieceCounts(root).Select(p => (p.plugs + p.sockets > 1 ? $"{p.plugs}P{p.sockets}S:" : p.plugs == 0 ? "S:" : "P:") + p.path));
        string body = settings.cloneBody ? IdentityOf(settings.cloneBody) : "";
        int constraints = CountConstraints(root) - (IsAdded(root) ? CountEchoConstraints(root) : 0);
        int contacts = root.GetComponentsInChildren<ContactBase>(true).Count(x => !InEchoObject(root.transform, x.transform));
        int physBones = root.GetComponentsInChildren<VRCPhysBone>(true).Count(x => !InEchoObject(root.transform, x.transform));
        return WithoutMotionChoices(JsonUtility.ToJson(c)).Replace(",\"pocket\":false,\"speeds\":false,\"decoy\":false,\"hop\":false", "") + $"|hide={hidden}|sps={pieces}|body={body}|avatar={constraints}/{contacts}/{physBones}|v={EchoEasySettings.Version}";
    }

    internal static bool HasLongRec(EchoEasySettings settings)
    {
        var fx = string.IsNullOrEmpty(settings.generatedFolder) ? null : AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(settings.generatedFolder + "/EchoFX.controller");
        return fx && fx.layers.Any(l => l.name.EndsWith(" Wearer", StringComparison.Ordinal) && l.stateMachine.states.Any(s => s.state.name == "Recorded"));
    }

    internal static bool HasShortTake(GameObject root)
    {
        var cfg = ConfigFor(root);
        return cfg != null && cfg.Kind != EchoKind.Shadow && cfg.Kind != EchoKind.Reel && (cfg.Kind == EchoKind.Still || cfg.FrozenIds.Length > 0 || cfg.Slots / (float)cfg.Rate < SyncSeconds);
    }

    internal static int BitsOf(EchoConfig cfg) => cfg.Ids.Length * (2 + (cfg.Sps && cfg.SpsPlug ? 1 : 0) + (cfg.Sps && cfg.SpsSockets ? 1 : 0)) + (cfg.Swap ? 8 : 0) + (cfg.SmoothToggle ? 1 : 0) + (cfg.Heads ? 2 : 0) + TrickBits(cfg);

    static string WithoutMotionChoices(string json) => System.Text.RegularExpressions.Regex.Replace(json, ",\"(stillClones|arrival|slowChange|shadowSide|headsTurn|reelHoldSeconds|bubble|bubbleFar|bubbleMiddle|bubbleNear)\":(\"(?:[^\"\\\\]|\\\\.)*\"|[^,}]*)", "");

    static string IdentityOf(GameObject o)
    {
        string asset = AssetDatabase.GetAssetPath(o);
        if (!string.IsNullOrEmpty(asset)) return asset;
        var names = new List<string>();
        for (var t = o.transform; t; t = t.parent) names.Insert(0, t.name);
        return "scene:" + string.Join("/", names);
    }

    internal static Estimate EstimateFor(GameObject root, EchoEasySettings settings, bool built = false)
    {
        var e = new Estimate();
        try
        {
            if (!EchoEasyAbout.HasVrcFury) throw Failed(EchoEasyAbout.NeedsVrcFury);
            if (NotInScene(root)) throw Failed(EchoEasyText.NotInScene);
            var cfg = FromSettings(settings, root, live: !built);
            Configure(cfg);
            if (!EchoEasyAbout.CanCopySps && HasSps(root)) e.SpsNote = EchoEasyAbout.Sps3Note;
            e.OptimizerNote = EchoEasyAbout.OptimizerNote(root);
            if (cfg.ForeignBody)
            {
                var picked = cfg.BodyObject;
                if (!picked) throw Failed("the clone body is missing: pick it again in Tools > Echo Easy");
                if (IsSelfBody(root, picked))
                    throw Failed(EchoEasyText.SelfBody);
                if (cfg.Swap) throw Failed("Swap needs your own body: turn off 'Can swap' or clear the clone body");
                if (cfg.Kind == EchoKind.Shadow) throw Failed(EchoEasyText.ShadowBody);
                var bodyAnimator = picked.GetComponent<Animator>();
                var bodyAvatar = bodyAnimator ? bodyAnimator.avatar : null;
                if (!bodyAvatar || !bodyAvatar.isHuman) throw Failed("the clone body needs a humanoid Animator (Rig: Humanoid)");
            }
            var sameName = SpsPieces(root).GroupBy(p => SpsPieceName(p.path)).Where(g => g.Count() > 1
                && g.Any(p => cfg.SpsSkip.Contains(p.path)) && g.Any(p => !cfg.SpsSkip.Contains(p.path))).Select(g => g.Key).ToArray();
            if (sameName.Length > 0)
                throw Failed("SPS pieces with the same name cannot be ticked differently (" + string.Join(", ", sameName)
                    + "): rename one of them in the hierarchy, or tick both the same");
            var shown = (cfg.Ghost ? cfg.BodyObject : root).transform;
            e.NotCopied = shown.GetComponentsInChildren<MeshRenderer>(false).Where(r => r.enabled && r.GetComponent<MeshFilter>() && r.GetComponent<MeshFilter>().sharedMesh
                && !InEchoObject(root.transform, r.transform) && !InPortalRig(r.transform, root.transform) && !(cfg.Sps && OnPlug(r.transform)) && !cfg.HideObjects.Any(h => r.transform.IsChildOf(h.transform))).Select(r => r.name).Distinct().ToArray();
            e.SameName = shown.GetComponentsInChildren<SkinnedMeshRenderer>(cfg.EveryOutfit).Where(r => r.sharedMesh && !InEchoObject(root.transform, r.transform)
                && !KeptOutOfUpload(r.transform, shown) && !cfg.HideObjects.Any(h => r.transform.IsChildOf(h.transform)))
                .GroupBy(r => PathOf(shown, r.transform)).Where(g => g.Count() > 1).Select(g => g.First().name).Distinct().ToArray();
            var animator = root.GetComponent<Animator>();
            var channels = GetChannels(animator);
            e.Channels = channels.Length;
            e.Banks = Banks.Length;
            e.Seconds = TakeSeconds;
            e.Sps = cfg.Sps;
            e.Existing = CountConstraints(root) - (IsAdded(root) ? CountEchoConstraints(root) : 0);
            e.Plan = PlanFor(animator, channels, e.Existing);
            e.Budget = EchoBudget.Compute(e.Plan);
            if (e.Budget.Error != null) throw Failed(e.Budget.Error);
            e.PerClone = e.Budget.PerClone;
            e.Live = e.Budget.Live;
            e.Total = e.Budget.Authored;
            int top = cfg.Ids.Length + cfg.SwapClones.Count(x => x) + 1;
            if (top > 8) throw Failed($"the game menu page would need {top} buttons (8 max): use fewer clones or fewer Swap clones");
            if (cfg.Sps && cfg.Ids.Length > 4) throw Failed(EchoEasyText.SpsClones);
            var armature = channels[0].Live;
            while (armature.parent && armature.parent != root.transform) armature = armature.parent;
            int pbs = e.PhysBonesEach = (cfg.Ghost ? StandInArmature(cfg.BodyObject) : armature)?.GetComponentsInChildren<VRCPhysBone>(true).Length ?? 0;
            e.PhysBonesNow = root.GetComponentsInChildren<VRCPhysBone>(true).Count(p => !InEchoObject(root.transform, p.transform));
            e.PhysBonesAfter = e.PhysBonesNow + pbs * (cfg.Ids.Length + (cfg.Swap ? 1 : 0));
            e.ContactsNow = root.GetComponentsInChildren<ContactBase>(true).Count(c => !InEchoObject(root.transform, c.transform));
            e.SyncedBits = BitsOf(cfg);
            e.SpsPuppets = cfg.Sps ? cfg.Ids.Length + (cfg.Swap ? 1 : 0) : 0;
            e.Exact = settings.measuredBuildConstraints >= 0 && settings.measuredSpsConstraints >= 0 && settings.measuredKey == MeasuredKey(root, settings);
            if (e.Exact)
            {
                e.SpsConstraintsEach = settings.measuredSpsConstraints;
                e.SpsContactsEach = settings.measuredSpsContacts;
                e.SpsPhysBonesEach = settings.measuredSpsPhysBones;
            }
            e.BuildConstraints = e.Exact ? settings.measuredBuildConstraints + e.SpsConstraintsEach * e.SpsPuppets : ReserveFor(e.SpsPuppets);
            e.BuildContacts = e.Exact ? settings.measuredContacts + e.SpsContactsEach * e.SpsPuppets : 0;
            e.BuildPhysBones = e.Exact ? settings.measuredPhysBones + e.SpsPhysBonesEach * e.SpsPuppets : 0;
        }
        catch (Exception ex)
        {
            e.Error = ex.Message.Replace("[OCEcho] FAILED: ", "");
        }
        return e;
    }

    static Transform StandInArmature(GameObject body)
    {
        var hips = body && body.GetComponent<Animator>() ? body.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips) : null;
        if (!hips) return null;
        var armature = hips;
        while (armature.parent && armature.parent != body.transform) armature = armature.parent;
        return armature;
    }

    static readonly System.Text.RegularExpressions.Regex AnchorName = new System.Text.RegularExpressions.Regex("^Echo(Live|Look|[0-9][0-9](_Side)?|[A-Z])_Anchor$");

    internal static IEnumerable<Transform> EchoObjects(Transform root)
    {
        foreach (Transform child in root)
            if (child.name == RigName || AnchorName.IsMatch(child.name))
                yield return child;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith(HudGatePrefix, StringComparison.Ordinal)) yield return t;
    }

    static bool InEchoObject(Transform root, Transform t) => EchoObjects(root).Any(e => t.IsChildOf(e));

    static int CountEchoConstraints(GameObject root) =>
        EchoObjects(root.transform).Sum(t => t.GetComponentsInChildren<VRCConstraintBase>(true).Length);

    internal static bool IsAdded(GameObject root) => root && EchoObjects(root.transform).Any();

    static List<string> MeshesForClones(GameObject root, EchoEasySettings s, bool every)
    {
        var echo = EchoObjects(root.transform).ToArray();
        return root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.sharedMesh && (every || r.enabled && r.gameObject.activeInHierarchy)
                && !echo.Any(e => r.transform.IsChildOf(e)) && !KeptOutOfUpload(r.transform, root.transform) && !InPortalRig(r.transform, root.transform)
                && !s.hideOnClones.Any(h => h && r.transform.IsChildOf(h.transform)))
            .Select(r => PathOf(root.transform, r.transform)).Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    internal static string[] MeshesAddedSince(GameObject root, EchoEasySettings s)
    {
        var built = root && s ? s.Built() : null;
        if (built == null || s.builtMeshes == null || s.builtMeshes.Count == 0 || !string.IsNullOrEmpty(built.cloneBody)) return new string[0];
        return MeshesForClones(root, s, built.everyOutfit).Except(s.builtMeshes).ToArray();
    }

    internal const string StaleTag = "[OCEchoUpdate]";
    internal static void WarnWhenStale(GameObject avatar)
    {
        if (ConfigFor(avatar) == null) { if (IsAdded(avatar)) Debug.LogWarning(StaleTag + " " + EchoEasyText.SettingsGone); return; }
        var late = MeshesAddedSince(avatar, avatar.GetComponent<EchoEasySettings>());
        if (late.Length > 0) Debug.LogWarning(StaleTag + " " + EchoEasyText.AddedLater(late));
    }

    internal static string Add(GameObject root)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw Failed(EchoEasyText.InPlayMode);
        var settings = root.GetComponent<EchoEasySettings>();
        if (!settings) throw Failed("add Echo Easy settings first");
        EndUndo();
        var preflight = EstimateFor(root, settings);
        if (preflight.Error != null) throw Failed(preflight.Error);
        CheckRemovable(root);
        var previous = TopEchoObjects(root).Select(t => (t, parent: t.parent, index: t.GetSiblingIndex())).ToArray();
        var previousParts = EchoComponents(root, settings).ToArray();
        var partsBefore = new HashSet<Component>(root.GetComponents<Component>());
        int previousVersion = settings.builtVersion;
        var report = new StringBuilder();
        GameObject aside = null;
        try
        {
            if (previous.Length > 0)
            {
                aside = new GameObject("EchoEasyPrevious");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(aside, root.scene);
                foreach (var p in previous) p.t.SetParent(aside.transform, false);
            }
            settings.builtVersion = 0;
            var pieces = new HashSet<string>(SpsPieces(root).Select(p => p.path));
            settings.spsSkip?.RemoveAll(path => !pieces.Contains(path));
            Generate(root, report);
        }
        catch
        {
            foreach (var t in TopEchoObjects(root).Where(t => !previous.Any(p => p.t == t))) UnityEngine.Object.DestroyImmediate(t.gameObject);
            foreach (var c in root.GetComponents<Component>().Where(c => c && !partsBefore.Contains(c)).ToArray()) UnityEngine.Object.DestroyImmediate(c);
            foreach (var p in previous) { p.t.SetParent(p.parent, false); p.t.SetSiblingIndex(p.index); }
            settings.builtVersion = previousVersion;
            if (aside && aside.transform.childCount == 0) UnityEngine.Object.DestroyImmediate(aside);
            throw;
        }
        if (aside) UnityEngine.Object.DestroyImmediate(aside);
        foreach (var part in previousParts) if (part) UnityEngine.Object.DestroyImmediate(part);
        settings.builtVersion = EchoEasySettings.Version;
        settings.builtWith = EchoEasyAbout.Release;
        settings.builtJson = JsonUtility.ToJson(settings.Current());
        settings.builtMeshes = MeshesForClones(root, settings, true);
        settings.generatedFolder = report.ToString().Split('\n').Select(l => l.Trim())
            .Where(l => l.StartsWith("OCECHO_AUTHORED_OK", StringComparison.Ordinal))
            .Select(l => l.Substring(l.IndexOf("assets=", StringComparison.Ordinal) + 7)).FirstOrDefault() ?? "";
        SaveSettings(settings);
        EditorSceneManager.MarkSceneDirty(root.scene);
        return report.ToString();
    }

    static void EndUndo() => Undo.FlushUndoRecordObjects();

    internal static int Remove(GameObject root)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw Failed(EchoEasyText.InPlayMode);
        EndUndo();
        CheckRemovable(root);
        int removed = 0;
        foreach (var t in TopEchoObjects(root))
        {
            UnityEngine.Object.DestroyImmediate(t.gameObject);
            removed++;
        }
        var settings = root.GetComponent<EchoEasySettings>();
        foreach (var component in EchoComponents(root, settings).ToArray()) { UnityEngine.Object.DestroyImmediate(component); removed++; }
        if (settings) { settings.builtVersion = 0; settings.builtJson = ""; settings.builtWith = ""; settings.generatedFolder = ""; settings.builtMeshes = new List<string>(); SaveSettings(settings); }
        EditorSceneManager.MarkSceneDirty(root.scene);
        return removed;
    }

    internal const string PhoneTag = "[OCEchoPhone]";
    internal static bool? PhoneBuildForTests;
    internal static bool PhoneBuild => PhoneBuildForTests
        ?? (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android || EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS);

    internal static void LeaveClonesOutOnPhones(GameObject avatar)
    {
        if (!PhoneBuild) return;
        var settings = avatar ? avatar.GetComponent<EchoEasySettings>() : null;
        if (!settings || ConfigFor(avatar) == null) return;
        var parameters = AssetDatabase.LoadAssetAtPath<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters>(settings.generatedFolder + "/EchoParameters.asset");
        int objects = 0;
        foreach (var t in TopEchoObjects(avatar)) { UnityEngine.Object.DestroyImmediate(t.gameObject); objects++; }
        foreach (var component in EchoComponents(avatar, settings).ToArray()) UnityEngine.Object.DestroyImmediate(component);
        BuildConfigs[avatar.GetInstanceID()] = null;
        if (parameters) AddToVrcFury(avatar, null, null, parameters);
        Debug.Log($"{PhoneTag} {EchoEasyText.PhoneLeftOut} ({objects} objects taken out, {(parameters ? parameters.parameters.Length : 0)} parameters kept)");
        if (!parameters) Debug.LogWarning($"{PhoneTag} {EchoEasyText.PhoneNoParameters}");
    }

    internal static bool NotInScene(GameObject root) => EditorUtility.IsPersistent(root) || EditorSceneManager.IsPreviewSceneObject(root);

    static Transform[] TopEchoObjects(GameObject root)
    {
        var all = EchoObjects(root.transform).Distinct().ToArray();
        return all.Where(t => !all.Any(o => o != t && t.IsChildOf(o))).ToArray();
    }

    static IEnumerable<MonoBehaviour> EchoComponents(GameObject root, EchoEasySettings settings)
    {
        string generated = !settings ? null : string.IsNullOrEmpty(settings.generatedFolder) ? AssetRootFor(root) + "/" : settings.generatedFolder + "/";
        return root.GetComponents<MonoBehaviour>().Where(c => c && c.GetType().FullName == "VF.Model.VRCFury" && ReferencesFolder(c, generated));
    }

    static void CheckRemovable(GameObject root)
    {
        if (NotInScene(root)) throw Failed(EchoEasyText.NotInScene);
        if (TopEchoObjects(root).Any(t => PrefabUtility.IsPartOfPrefabInstance(t) && !PrefabUtility.IsAddedGameObjectOverride(t.gameObject)
            && !PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject).transform.IsChildOf(t)))
            throw Failed(EchoEasyText.InPrefab);
    }

    internal static string AssetRootFor(GameObject root) => ToolAssetRoot + "/" + SafeFolderName(root.name.Replace("(Clone)", "").Trim());

    static bool ReferencesFolder(UnityEngine.Object component, string folder)
    {
        if (string.IsNullOrEmpty(folder)) return false;
        var so = new SerializedObject(component);
        var it = so.GetIterator();
        while (it.Next(true))
        {
            if (it.propertyType != SerializedPropertyType.ObjectReference || !it.objectReferenceValue) continue;
            string path = AssetDatabase.GetAssetPath(it.objectReferenceValue);
            if (!string.IsNullOrEmpty(path) && path.StartsWith(folder, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    internal sealed class TestResult
    {
        public bool Passed;
        public int Constraints, Contacts, PhysBones;
        public List<string> Lines = new List<string>();
        public List<string> Errors = new List<string>();
        public List<string> Others = new List<string>();
        public string StoppedBy = "", Reason = "";
    }

    static bool quietBuild;
    internal static bool TestRunning => quietBuild;
    static readonly List<string> quietFailures = new List<string>();

    internal static bool BuildFailed(Exception ex)
    {
        Debug.LogException(ex);
        if (!quietBuild) { EchoUploadLog.EchoStopped(ex.Message.Replace("[OCEcho] FAILED: ", "")); return false; }
        quietFailures.Add(ex.Message.Replace("[OCEcho] FAILED: ", ""));
        return true;
    }

    internal static TestResult TestBuild(GameObject root)
    {
        var result = new TestResult();
        bool stopped = false, sdk = false;
        var copy = UnityEngine.Object.Instantiate(root);
        copy.name = root.name;
        var errors = new List<(string message, string stack)>();
        void Log(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            { result.Errors.Add(EchoUploadLog.FirstLine(message)); errors.Add((message, stack)); }
            else
                foreach (string line in message.Split('\n'))
                    if (line.StartsWith("[OCEcho", StringComparison.Ordinal) || line.StartsWith("OCECHO_", StringComparison.Ordinal)) result.Lines.Add(line.Trim());
        }
        Application.logMessageReceived += Log;
        quietBuild = true;
        quietFailures.Clear();
        try
        {
            sdk = VRC.SDKBase.Editor.BuildPipeline.VRCBuildPipelineCallbacks.OnPreprocessAvatar(copy);
            stopped = quietFailures.Count > 0;
            result.Passed = sdk && !stopped;
            result.Lines.Add($"OCECHO_TEST sdk={sdk} echoFailures={quietFailures.Count}");
            result.Others = EchoUploadLog.Others(errors);
            if (stopped) result.StoppedBy = EchoToolNames.Echo;
            else if (!sdk) (result.StoppedBy, result.Reason) = EchoUploadLog.Blame(errors, EchoUploadLog.FullName);
            foreach (string failure in quietFailures)
                if (!result.Errors.Any(e => e.Contains(failure))) result.Errors.Add(failure);
            result.Constraints = CountConstraints(copy);
            result.Contacts = copy.GetComponentsInChildren<ContactBase>(true).Length;
            result.PhysBones = copy.GetComponentsInChildren<VRCPhysBone>(true).Length;
        }
        finally
        {
            quietBuild = false;
            quietFailures.Clear();
            Application.logMessageReceived -= Log;
            if (copy) UnityEngine.Object.DestroyImmediate(copy);
        }
        if (result.Constraints > SdkConstraintCap) { result.Passed = false; result.Errors.Add($"{result.Constraints} constraints: VRChat allows {SdkConstraintCap}"); }
        if (result.Contacts > SdkContactCap) { result.Passed = false; result.Errors.Add($"{result.Contacts} contacts: VRChat allows {SdkContactCap}"); }
        if (result.PhysBones > PhysBoneCap) { result.Passed = false; result.Errors.Add($"{result.PhysBones} PhysBones: VRChat allows {PhysBoneCap}"); }
        var cfg = FromSettings(root.GetComponent<EchoEasySettings>(), root);
        void Need(bool needed, string prefix, string what)
        {
            if (needed && sdk && !stopped && !result.Lines.Any(l => l.StartsWith(prefix, StringComparison.Ordinal)))
            { result.Passed = false; result.Errors.Add("the " + what + " build step did not run"); }
        }
        if (PhoneBuild && result.Lines.Any(l => l.StartsWith(PhoneTag, StringComparison.Ordinal))) return result;
        Need(true, "[OCEchoFace]", "face");
        Need(true, OutfitTag, "clothes");
        Need(true, OutfitToggleTag, "outfit switch");
        Need(cfg != null && cfg.Sps, "[OCEchoSps]", "SPS");
        Need(cfg != null && cfg.Swap, "[OCEchoSwap]", "swap");
        Need(cfg != null && cfg.Vanish, "[OCEchoSwap]", "vanish");
        Need(true, "[OCEcho] BUILD VALIDATED", "final check");
        return result;
    }

    internal sealed class QuickResult
    {
        public TestResult Test;
        public int Authored, SpsPuppets;
        public int BuildConstraints, BuildContacts, BuildPhysBones;
        public int SpsConstraints, SpsContacts, SpsPhysBones;
        public string Key;
    }

    internal static QuickResult QuickCheck(GameObject root)
    {
        var settings = root.GetComponent<EchoEasySettings>();
        if (!settings) throw Failed("add Echo Easy settings first");
        if (PhoneBuild) throw Failed(EchoEasyText.PhoneQuickCheck);
        var quick = new QuickResult { Key = MeasuredKey(root, settings) };
        var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        string folder = QuickCheckFolder + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        bool ownScene = !string.IsNullOrEmpty(active.path);
        var temp = ownScene ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : default;
        assetRootOverride = folder;
        GameObject copy = null;
        try
        {
            if (ownScene) UnityEngine.SceneManagement.SceneManager.SetActiveScene(temp);
            copy = UnityEngine.Object.Instantiate(root);
            copy.name = root.name;
            var copySettings = copy.GetComponent<EchoEasySettings>();
            copySettings.poses = Mathf.Min(copySettings.poses, 2);
            Add(copy);
            var e = EstimateFor(copy, copySettings);
            if (e.Error != null) throw Failed(e.Error);
            quick.Authored = CountConstraints(copy);
            LastSpsBuild = null;
            quick.Test = TestBuild(copy);
            var sps = LastSpsBuild;
            int puppets = quick.SpsPuppets = e.SpsPuppets;
            if (puppets > 0 && (sps == null || sps.Puppets != puppets))
                throw Failed($"the SPS build step reported {(sps == null ? "nothing" : sps.Puppets + " puppets")}, expected {puppets}");
            int Each(int total, string what)
            {
                if (puppets == 0) return 0;
                if (total % puppets != 0) throw Failed($"SPS {what} {total} do not split evenly over {puppets} puppets");
                return total / puppets;
            }
            quick.SpsConstraints = Each(sps?.Constraints ?? 0, "constraints");
            quick.SpsContacts = Each(sps?.Senders ?? 0, "contacts");
            quick.SpsPhysBones = Each(sps?.PhysBones ?? 0, "PhysBones");
            quick.BuildConstraints = quick.Test.Constraints - quick.Authored - quick.SpsConstraints * puppets;
            quick.BuildContacts = quick.Test.Contacts - e.ContactsNow - quick.SpsContacts * puppets;
            quick.BuildPhysBones = quick.Test.PhysBones - e.PhysBonesAfter - quick.SpsPhysBones * puppets;
            quick.Test.Lines.Add($"OCECHO_QUICK authored={quick.Authored} build adds: constraints {quick.BuildConstraints} + {quick.SpsConstraints} x {puppets} SPS puppets,"
                + $" contacts {quick.BuildContacts} + {quick.SpsContacts} x {puppets}, PhysBones {quick.BuildPhysBones} + {quick.SpsPhysBones} x {puppets}");
        }
        finally
        {
            assetRootOverride = null;
            LastSpsBuild = null;
            try { if (copy) UnityEngine.Object.DestroyImmediate(copy); }
            catch (Exception ex) { Debug.LogException(ex); }
            try { if (active.IsValid()) UnityEngine.SceneManagement.SceneManager.SetActiveScene(active); }
            catch (Exception ex) { Debug.LogException(ex); }
            try { if (ownScene) EditorSceneManager.CloseScene(temp, true); }
            catch (Exception ex) { Debug.LogException(ex); }
            if (AssetDatabase.IsValidFolder(folder) && !AssetDatabase.DeleteAsset(folder))
                Debug.LogError("[EchoEasy] Quick check could not remove its own folder " + folder + " (safe to remove by hand)");
        }
        if (quick.Test.Passed)
        {
            settings.measuredBuildConstraints = quick.BuildConstraints;
            settings.measuredContacts = quick.BuildContacts;
            settings.measuredPhysBones = quick.BuildPhysBones;
            settings.measuredSpsConstraints = quick.SpsConstraints;
            settings.measuredSpsContacts = quick.SpsContacts;
            settings.measuredSpsPhysBones = quick.SpsPhysBones;
            settings.measuredKey = quick.Key;
            SaveSettings(settings);
        }
        return quick;
    }
}
