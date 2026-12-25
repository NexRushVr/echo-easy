using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

public static partial class OCEcho
{
    public const bool CopyPhysBones = true;
    const float FingerCurlDegrees = 35f;
    internal static int SamplesPerSecond => Cfg.Rate;
    internal const float ReadySeconds = 3f;
    internal static readonly int[] CountdownChoices = { 0, 1, 2, 3, 5, 10 };
    internal const int FrameRate = 120;
    internal const float PrimeSeconds = 1f / 60f;

    internal sealed class EchoConfig
    {
        public string Root, AssetRoot, Label;
        public string[] Ids;
        public int Slots;
        public int Rate = 8;
        public bool LocalOnly;
        public int ConstraintLimit;
        public bool Sps;
        public bool SmoothToggle;
        public bool Swap;
        public bool EasyMenu;
        public bool SpsDefaultOn;
        public bool[] SwapClones;
        public string MenuPath = "";
        public string[] HideNames = new string[0];
        public GameObject[] HideObjects = new GameObject[0];
        public bool FromTool;
        public string BodyScene, BodyRoot;
        public EchoKind Kind;
        public string[] FrozenIds = new string[0];
        public EchoConfig AsStill() { var c = (EchoConfig)MemberwiseClone(); c.Kind = EchoKind.Still; c.SmoothToggle = false; c.Speeds = false; c.FrozenIds = new string[0]; return c; }
        public EchoHands Hands;
        public string[] SkipBones = new string[0];
        public bool Toes;
        public float SeamOverride = -1f;
        public GameObject BodyObject;
        public bool SpsFromBody = true;
        public bool StartPoseSeam;
        public string[] SpsSkip = new string[0];
        public bool SpsPlug = true, SpsSockets = true;
        public string BodyName;
        public bool ForeignBody => !string.IsNullOrEmpty(BodyRoot) || !string.IsNullOrEmpty(BodyName);
        public bool Ghost => FromTool && ForeignBody;
        public bool EveryOutfit;
        public bool StopOnLeftOff;
        public bool Pocket;
        public bool Speeds;
        public bool Vanish;
        public bool Hop;
        public bool Tricks => Pocket || Speeds || Vanish || Hop;
        public bool CanHide => Pocket || Hop;
        public float Size = 1f;
        public bool Sized => !Mathf.Approximately(Size, 1f);
        public EchoEasySettings.Arrival Arrival;
        public EchoEasySettings.SlowChange Slow;
        public float ShadowSide = EchoEasySettings.DefaultSide;
        public bool Heads;
        public float ReelHold = EchoEasySettings.DefaultHold;
        public bool Bubble;
        public string[] BubbleLines;
    }

    internal const string ForeignArmatureName = "EchoArmature";
    internal static string PuppetRelPath(string wearerRelPath, string wearerArmatureName)
    {
        if (!Cfg.ForeignBody || string.IsNullOrEmpty(wearerArmatureName)) return wearerRelPath;
        if (wearerRelPath == wearerArmatureName) return ForeignArmatureName;
        return wearerRelPath.StartsWith(wearerArmatureName + "/", StringComparison.Ordinal)
            ? ForeignArmatureName + wearerRelPath.Substring(wearerArmatureName.Length) : wearerRelPath;
    }
    internal static string ArmatureNameOf(Transform root)
    {
        var a = root.GetComponent<Animator>();
        var hips = a ? a.GetBoneTransform(HumanBodyBones.Hips) : null;
        while (hips && hips.parent && hips.parent != root) hips = hips.parent;
        return hips && hips.parent == root ? hips.name : null;
    }

    internal static bool CanSwap(int index) =>
        Cfg.Swap && (Cfg.SwapClones == null || (index >= 0 && index < Cfg.SwapClones.Length && Cfg.SwapClones[index]));

    internal const string ToolAssetRoot = "Assets/Echo Easy Clones";
    internal const int SdkConstraintCap = 2000;
    internal const int SdkContactCap = 256;

    internal static EchoConfig FromSettings(EchoEasySettings settings, GameObject root, bool live = false)
    {
        if (!settings) return null;
        var s = (live ? null : settings.Built()) ?? settings.Current();
        int clones = Mathf.Clamp(s.clones, 1, 10);
        var ids = Enumerable.Range(1, clones).Select(i => i.ToString("D2")).ToArray();
        bool shadow = s.kind == EchoEasySettings.CloneKind.Shadow;
        var swap = ids.Select((_, i) => !shadow && EchoEasySettings.SwapFor(s, i)).ToArray();
        string name = root.name.Replace("(Clone)", "").Trim();
        var skip = (s.spsSkip ?? new List<string>()).ToArray();
        var kept = SpsPieceCounts(root).Where(piece => !skip.Contains(piece.path)).ToArray();
        bool sps = EchoEasyAbout.CanCopySps && HasSps(root) && kept.Length > 0;
        return new EchoConfig
        {
            Root = name, AssetRoot = assetRootOverride ?? ToolAssetRoot + "/" + SafeFolderName(name), Label = "echoeasy-tool",
            Ids = ids, Slots = s.kind == EchoEasySettings.CloneKind.Reel ? ReelPoses : Mathf.Max(shadow ? ShadowMinPoses : 2, s.poses), Rate = Mathf.Max(1, s.posesPerSecond), LocalOnly = false,
            ConstraintLimit = SdkConstraintCap, Sps = sps, SpsSkip = skip, SpsPlug = kept.Any(k => k.plugs > 0), SpsSockets = kept.Any(k => k.sockets > 0),
            Swap = swap.Any(x => x), SwapClones = swap,
            EasyMenu = true, SpsDefaultOn = s.clonesStartWithSps, MenuPath = s.menuFolder ?? "",
            HideNames = new string[0], HideObjects = settings.hideOnClones.Where(x => x).ToArray(), FromTool = true,
            Kind = (EchoKind)(int)s.kind, FrozenIds = ids.Skip(clones - EchoEasySettings.StillAmong(s.kind, clones, s.stillClones)).ToArray(), Hands = (EchoHands)(int)s.hands, SkipBones = (s.skipBones ?? new List<string>()).ToArray(),
            Toes = s.toes, SmoothToggle = s.smoothCurve && s.kind == EchoEasySettings.CloneKind.Loop, SeamOverride = s.loopBlendSeconds,
            BodyObject = string.IsNullOrEmpty(s.cloneBody) ? null : settings.cloneBody, BodyName = s.cloneBody, SpsFromBody = s.spsFromStandIn,
            StartPoseSeam = settings.dataVersion >= EchoEasySettings.DataVersion,
            EveryOutfit = s.everyOutfit, StopOnLeftOff = settings.stopIfClonesCantWear, Size = shadow ? 1f : EchoEasySettings.ClampSize(s.cloneSize),
            Arrival = s.arrival, Slow = s.slowChange, ShadowSide = s.shadowSide, Heads = s.headsTurn, ReelHold = s.reelHoldSeconds,
            Bubble = s.bubble, BubbleLines = new[] { s.bubbleFar, s.bubbleMiddle, s.bubbleNear },
            Pocket = s.pocket && !shadow, Vanish = s.decoy && !shadow, Hop = s.hop && clones > 1 && !shadow, Speeds = s.speeds && s.kind == EchoEasySettings.CloneKind.Loop
        };
    }

    internal static string SafeFolderName(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ' ? c : '_').ToArray();
        string safe = new string(chars).Trim();
        return safe.Length == 0 ? "Avatar" : safe;
    }

    internal static bool HasSps(GameObject root) =>
        root.GetComponentsInChildren<MonoBehaviour>(true).Any(c => c && (c.GetType().FullName == "VF.Component.VRCFuryHapticPlug"
            || c.GetType().FullName == "VF.Component.VRCFuryHapticSocket" || c.GetType().Name == "VRCFuryHapticPlug"
            || c.GetType().Name == "VRCFuryHapticSocket"))
        || root.GetComponentsInChildren<Transform>(true).Any(t => IsSpsBake(t));

    static readonly Dictionary<int, EchoConfig> BuildConfigs = new Dictionary<int, EchoConfig>();
    internal static void RememberBuildConfig(GameObject avatar)
    {
        BuildConfigs.Clear();
        unsavedCopies.Clear(); editedInPlace.Clear(); movedPlugs.Clear(); movedPlugSkins.Clear(); placedSkins.Clear(); spsSkins.Clear(); versionRests.Clear(); liveVersions.Clear();
        var settings = avatar ? avatar.GetComponent<EchoEasySettings>() : null;
        if (settings && settings.builtVersion > 0) BuildConfigs[avatar.GetInstanceID()] = FromSettings(settings, avatar);
    }

    internal static EchoConfig ConfigFor(GameObject root)
    {
        if (!root) return null;
        if (BuildConfigs.TryGetValue(root.GetInstanceID(), out var remembered)) return remembered;
        var settings = root.GetComponent<EchoEasySettings>();
        if (settings) return settings.builtVersion > 0 ? FromSettings(settings, root) : null;
        return ConfigFor(root.name);
    }

    static partial void AddProjectConfigs(List<EchoConfig> configs);
    static partial void CheckProjectBuild(GameObject root, VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter[] parameters,
        UnityEditor.Animations.AnimatorController fx);
    internal static EchoConfig[] AllConfigs
    {
        get
        {
            var configs = new List<EchoConfig>();
            AddProjectConfigs(configs);
            return configs.ToArray();
        }
    }

    internal static EchoConfig Cfg;

    internal static EchoConfig ConfigFor(string rootName)
    {
        string name = rootName.Replace("(Clone)", "").Trim();
        return AllConfigs.FirstOrDefault(c => c.Root == name);
    }

    internal static void Configure(EchoConfig config)
    {
        Cfg = config ?? throw Failed("no Echo configuration");
        int seamSlots = Mathf.RoundToInt(SeamSeconds * SamplesPerSecond);
        var starts = new List<int> { 0 };
        while (starts[starts.Count - 1] + 15 < Slots) starts.Add(starts[starts.Count - 1] + 15);
        if (Cfg.StartPoseSeam)
        {
            BankStarts = starts.ToArray();
            Banks = starts.Select((start, i) => Enumerable.Range(start, (i + 1 < starts.Count ? starts[i + 1] + 1 : Slots) - start).ToArray()).ToArray();
            if (Banks.Any(b => b.Length > 16) || Banks.Length + 1 > 16)
                throw Failed($"{Slots} poses need {Banks.Length} relay groups; at most 15 fit (fewer poses or fewer poses per second)");
            if (Cfg.SmoothToggle)
            {
                if (Slots > EchoGoals.SmoothLimit) throw Failed($"the smooth curve fits loops of up to {EchoGoals.SmoothLimit} poses, this one has {Slots}: turn off Smooth curve, or make the loop shorter");
                BankStarts = BankStarts.Concat(BankStarts).ToArray();
                Banks = Banks.Concat(Banks.Select(b => b.ToArray())).ToArray();
            }
            return;
        }
        if (starts.Count > 1)
            starts[starts.Count - 1] = Math.Max(starts[starts.Count - 2] + 1, Math.Min(starts[starts.Count - 1], Slots - seamSlots));
        BankStarts = starts.ToArray();
        Banks = starts.Select((start, i) => i + 1 < starts.Count
            ? Enumerable.Range(start, starts[i + 1] - start + 1).ToArray()
            : Enumerable.Range(start, Slots - start).Concat(new[] { 0 }).ToArray()).ToArray();
        if (Banks.Any(b => b.Length > 16) || Slots - BankStarts[BankStarts.Length - 1] < seamSlots)
            throw Failed("relay bank layout does not fit 16 sources or the seam");
        if (Cfg.SmoothToggle)
        {
            if (Banks.Length != 1) throw Failed("the smooth curve only works for loops of 15 poses or fewer: turn off Smooth curve, or make the loop shorter");
            BankStarts = new[] { 0, 0 };
            Banks = new[] { Banks[0], Banks[0].ToArray() };
        }
    }

    internal static bool IsStill(string id) => Cfg.Kind == EchoKind.Still || Array.IndexOf(Cfg.FrozenIds, id) >= 0;
    static T ForClone<T>(string id, Func<T> run)
    {
        if (Array.IndexOf(Cfg.FrozenIds, id) < 0) return run();
        var all = Cfg;
        Configure(all.AsStill());
        try { return run(); }
        finally { Configure(all); }
    }
    static void ForClone(string id, Action run) => ForClone(id, () => { run(); return true; });

    internal static string AssetRoot => Cfg.AssetRoot;
    internal static int Slots => Cfg.Kind == EchoKind.Still ? 1 : Cfg.Slots;
    internal static float TakeSeconds => Cfg.Kind == EchoKind.Reel ? ReelPoses * ReelPoseSeconds : (float)Slots / SamplesPerSecond;
    internal const float SyncSeconds = 1.2f;
    internal static bool ShortTake => TakeSeconds < SyncSeconds;
    internal static float SeamSeconds
    {
        get
        {
            if (Cfg.Kind == EchoKind.Shadow || Cfg.Kind == EchoKind.Reel) return 0f;
            float wanted = Cfg.SeamOverride >= 0f ? Cfg.SeamOverride : Mathf.Min(TakeSeconds * 0.2f, 1.5f);
            return Cfg.StartPoseSeam ? Mathf.Clamp(wanted, 0f, Mathf.Max(0f, TakeSeconds - 1f / SamplesPerSecond)) : wanted;
        }
    }
    internal static int ConstraintLimit => Cfg.ConstraintLimit;
    internal static int[] BankStarts;
    internal static int[][] Banks;

    static readonly HumanBodyBones[] Recorded =
    {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
        HumanBodyBones.Neck, HumanBodyBones.Head,
        HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        HumanBodyBones.LeftEye, HumanBodyBones.RightEye
    };

    static OCEcho()
    {
        Configure(new EchoConfig
        {
            Root = "", AssetRoot = ToolAssetRoot, Label = "echoeasy-tool", Ids = new[] { "01" }, Slots = 40, ConstraintLimit = SdkConstraintCap
        });
    }

    static readonly HumanBodyBones[] Toes = { HumanBodyBones.LeftToes, HumanBodyBones.RightToes };
    const int FirstFinger = (int)HumanBodyBones.LeftThumbProximal;
    internal static bool IsFinger(HumanBodyBones b) => (int)b >= FirstFinger && (int)b < FirstFinger + 30;
    static bool IsFingerBase(HumanBodyBones b) => IsFinger(b) && ((int)b - FirstFinger) % 3 == 0;
    static IEnumerable<HumanBodyBones> FingerJoints() => Enumerable.Range(FirstFinger, 30).Select(i => (HumanBodyBones)i);

    internal static EchoHands HandsMode => Cfg.Kind == EchoKind.Still && Cfg.Hands == EchoHands.Snapshot ? EchoHands.EveryJoint : Cfg.Hands;

    static IEnumerable<HumanBodyBones> RecordedBones(EchoConfig cfg)
    {
        var skip = new HashSet<string>(cfg.SkipBones ?? new string[0]);
        skip.Remove(nameof(HumanBodyBones.Hips));
        var body = Recorded.Concat(cfg.Toes ? Toes : new HumanBodyBones[0]).Where(b => !skip.Contains(b.ToString()));
        var hands = HandsMode == EchoHands.EveryJoint ? FingerJoints()
            : HandsMode == EchoHands.PerFinger ? FingerJoints().Where(IsFingerBase) : Enumerable.Empty<HumanBodyBones>();
        return body.Concat(hands);
    }

    static float PresetCurl(EchoHands hands) =>
        hands == EchoHands.Relaxed ? 15f : hands == EchoHands.Flat ? 0f : hands == EchoHands.Fist ? 80f : FingerCurlDegrees;

    internal sealed class Channel
    {
        public HumanBodyBones Bone;
        public Transform Live;
        public Transform Body;
        public bool IsHips => Bone == HumanBodyBones.Hips;
        public string Name => Bone.ToString();
    }

    sealed class EchoClone
    {
        public string Id;
        public VRCParentConstraint Anchor;
        public Transform PuppetAnchor;
        public Transform Puppet;
        public VRCConstraintBase[,] Capture;
        public VRCConstraintBase[,] Relay;
        public VRCConstraintBase[] Output;
        public PalmHud Hud;
        public PalmHud Front;
        public int Index;
        public SkinnedMeshRenderer[] Skins;
        public List<VRCConstraintBase> Snapshot = new List<VRCConstraintBase>();
        public VRCConstraintBase LookAim, LookOut;
        public MeshRenderer Bubble;

        public string Param(string suffix) => "OCEcho/" + Id + suffix;
    }

    internal static string Prefix(string id) => "Echo" + id + "_";
    internal const string RigName = "OCEchoRig";
    internal static Transform RigParent(Transform root) => Cfg.LocalOnly ? root.Find(RigName) : root;
    internal static Transform FindAnchor(Transform root, string id)
    {
        var parent = RigParent(root);
        return parent ? parent.Find(Prefix(id) + "Anchor") : null;
    }
    internal static string SlotName(int index) => "Slot" + index.ToString("D2");
    internal static Exception Failed(string reason) => new InvalidOperationException("[OCEcho] FAILED: " + reason);

    internal static Channel[] GetChannels(Animator animator)
    {
        if (!animator || !animator.avatar || !animator.avatar.isValid || !animator.isHuman)
            throw Failed("the avatar needs a humanoid Animator: set the model's Rig to Humanoid in its import settings");
        var channels = RecordedBones(Cfg).Select(b => new Channel { Bone = b, Live = animator.GetBoneTransform(b), Body = animator.GetBoneTransform(b) })
            .Where(c => c.Live).ToArray();
        if (channels.Length == 0 || !channels[0].IsHips)
            throw Failed("humanoid Hips are required");
        if (channels.Select(c => c.Live).Distinct().Count() != channels.Length)
            throw Failed("multiple recorded channels resolve to the same transform");
        return channels;
    }

    internal static EchoPlan PlanFor(Animator animator, Channel[] channels, int existing) => new EchoPlan
    {
        Kind = Cfg.Kind, Clones = Cfg.Ids.Length, StillClones = Cfg.FrozenIds.Length, Poses = Slots, Rate = SamplesPerSecond,
        BodyChannels = channels.Count(c => !IsFinger(c.Bone)), Hands = HandsMode, FingerJoints = FingerJointCount(animator),
        FingerProximals = FingerJoints().Count(b => IsFingerBase(b) && animator.GetBoneTransform(b)),
        Smooth = Cfg.SmoothToggle, Swap = Cfg.Swap,
        ForeignBody = Cfg.Ghost, Sized = Cfg.Sized, Heads = Cfg.Heads, DrivenBones = Cfg.Ghost ? DrivenHumanBones(animator, channels).Count(StandInHas) : -1,
        LiveBones = Cfg.Swap ? LiveBones(animator, channels).Length : 0, Existing = existing, SeamSeconds = SeamSeconds
    };

    internal static HumanBodyBones[] DrivenHumanBones(Animator wearer, Channel[] channels)
    {
        var mode = HandsMode;
        var bones = channels.Select(c => c.Bone).ToList();
        if (mode == EchoHands.Snapshot)
            bones.AddRange(FingerJoints().Where(b => wearer.GetBoneTransform(b)));
        if (mode == EchoHands.PerFinger)
            bones.AddRange(FingerJoints().Where(b => !IsFingerBase(b) && wearer.GetBoneTransform(b)
                && wearer.GetBoneTransform((HumanBodyBones)(FirstFinger + ((int)b - FirstFinger) / 3 * 3))));
        return bones.Distinct().ToArray();
    }

    static HashSet<string> standInBones;
    static GameObject standInFor;
    internal static bool StandInHas(HumanBodyBones bone)
    {
        var body = Cfg.BodyObject;
        if (!body) throw Failed("the clone body is missing: pick it again in Tools > Echo Easy");
        if (standInFor != body || standInBones == null)
        {
            var animator = body.GetComponent<Animator>();
            var avatar = animator ? animator.avatar : null;
            if (!avatar || !avatar.isHuman) throw Failed("the clone body needs a humanoid Animator (Rig: Humanoid)");
            standInBones = new HashSet<string>(avatar.humanDescription.human.Select(h => h.humanName));
            standInFor = body;
        }
        return standInBones.Contains(HumanTrait.BoneName[(int)bone]);
    }

    internal static List<(string path, bool plug)> SpsPieces(GameObject root) =>
        AllSpsPieces(root).GroupBy(p => p.path).Select(g => (g.Key, g.First().plug)).ToList();

    internal static List<(string path, int plugs, int sockets)> SpsPieceCounts(GameObject root) =>
        AllSpsPieces(root).GroupBy(p => p.path).Select(g =>
        {
            int Count(bool plug) => Math.Max(g.Count(p => p.plug == plug && !p.baked), g.Count(p => p.plug == plug && p.baked));
            return (g.Key, Count(true), Count(false));
        }).ToList();

    static List<(string path, bool plug, bool baked)> AllSpsPieces(GameObject root)
    {
        var pieces = new List<(string path, bool plug, bool baked)>();
        var echo = EchoObjects(root.transform).ToArray();
        bool Counts(Transform t) => !echo.Any(e => t.IsChildOf(e)) && !KeptOutOfUpload(t, root.transform);
        foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!c) continue;
            string type = c.GetType().FullName;
            bool plug = type == "VF.Component.VRCFuryHapticPlug" || c.GetType().Name == "VRCFuryHapticPlug";
            bool socket = type == "VF.Component.VRCFuryHapticSocket" || c.GetType().Name == "VRCFuryHapticSocket";
            if ((plug || socket) && Counts(c.transform)) pieces.Add((PathOf(root.transform, c.transform), plug, false));
        }
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (IsSpsBake(t) && t.parent && Counts(t))
                pieces.Add((PathOf(root.transform, t.parent), IsPlugBake(t), true));
        return pieces;
    }

    internal static int FingerJointCount(Animator animator) => !animator ? 0 :
        Enumerable.Range((int)HumanBodyBones.LeftThumbProximal, 30).Count(i => animator.GetBoneTransform((HumanBodyBones)i));

    internal static int CountConstraints(GameObject root) =>
        root.GetComponentsInChildren<VRCConstraintBase>(true).Length +
        root.GetComponentsInChildren<Component>(true).Count(c => c is IConstraint && !(c is VRCConstraintBase));

    public static void Generate(GameObject root, StringBuilder report)
    {
        if (!root || report == null) throw Failed("missing avatar root or report");
        var toolSettings = root.GetComponent<EchoEasySettings>();
        Configure(toolSettings ? FromSettings(toolSettings, root, live: true) : ConfigFor(root));
        var animator = root.GetComponent<Animator>();
        var channels = GetChannels(animator);
        int existing = CountConstraints(root);
        int n = Cfg.Ids.Length;
        int loops = n - Cfg.FrozenIds.Length;
        int capture = loops * Slots * channels.Length;
        int relays = loops * Banks.Length * channels.Length;
        int outputs = loops * channels.Length;
        int liveBones = Cfg.Swap ? LiveBones(animator, channels).Length : 0;
        var budget = EchoBudget.Compute(PlanFor(animator, channels, existing));
        if (budget.Error != null) throw Failed(budget.Error);
        int expected = budget.Authored;
        foreach (var line in budget.Lines) report.AppendLine("OCECHO_BUDGET " + line);
        report.AppendLine($"OCECHO_CONFIG {Cfg.Label} root='{Cfg.Root}' clones={n}{(loops < n ? $" ({n - loops} frozen)" : "")} slots={Slots} rate={SamplesPerSecond}/s take={TakeSeconds}s seam={SeamSeconds}s"
            + $" localOnly={Cfg.LocalOnly} banks=" + string.Join("/", Banks.Select(b => b[0] + ".." + b[b.Length - 1] + "(" + b.Length + ")")));
        report.AppendLine($"OCECHO_CONSTRAINTS existing={existing} anchors={n} slots={capture} relays={relays} outputs={outputs} hipsWorld={n} live={(Cfg.Swap ? liveBones + 1 : 0)} total={expected}");
        if (expected > ConstraintLimit)
            throw Failed($"expected {expected} constraints including the wearer, limit {ConstraintLimit}");
        if (root.transform.Find(RigName) || Cfg.Ids.Any(id => root.transform.Find(Prefix(id) + "Anchor")))
            throw Failed("Echo anchors already exist on the source avatar");
        if (Cfg.LocalOnly)
        {
            var rig = Child(root.transform, RigName);
            rig.gameObject.SetActive(false);
        }

        if (Cfg.ForeignBody && Cfg.Swap) throw Failed("Swap needs the wearer's own body; a foreign clone body cannot swap");
        var body = Cfg.ForeignBody ? LoadForeignBody(root) : null;
        try
        {
            GenerateFrom(root, body ? body : root, animator, channels, expected, report);
        }
        finally
        {
            if (body) UnityEngine.Object.DestroyImmediate(body);
        }
        if (Cfg.FromTool)
        {
            if (root.scene.GetRootGameObjects().Any(g => g.name == "EchoBodySource")) throw Failed("the temporary clone body copy is left in the scene");
        }
        else if (root.scene.GetRootGameObjects().Any(g => g != root && g.GetComponentInChildren<VRC.Core.PipelineManager>(true)))
            throw Failed("a second avatar id is left in the scene");
    }

    internal static void SaveSettings(EchoEasySettings s)
    {
        EditorUtility.SetDirty(s);
        PrefabUtility.RecordPrefabInstancePropertyModifications(s);
    }

    internal static bool IsSelfBody(GameObject root, GameObject body) =>
        root && body && (body == root || root.transform.IsChildOf(body.transform) || body.transform.IsChildOf(root.transform));

    static GameObject LoadForeignBody(GameObject root)
    {
        if (Cfg.Ghost)
        {
            var picked = Cfg.BodyObject;
            if (!picked) throw Failed("the clone body is missing: pick it again in Tools > Echo Easy");
            if (IsSelfBody(root, picked))
                throw Failed(EchoEasyText.SelfBody);
            var copy = UnityEngine.Object.Instantiate(picked);
            if (copy.scene != root.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, root.scene);
            copy.name = "EchoBodySource";
            copy.transform.localScale = picked.transform.lossyScale;
            foreach (var id in copy.GetComponentsInChildren<VRC.Core.PipelineManager>(true)) UnityEngine.Object.DestroyImmediate(id);
            foreach (var settings in copy.GetComponentsInChildren<EchoEasySettings>(true)) UnityEngine.Object.DestroyImmediate(settings);
            copy.SetActive(true);
            return copy;
        }
        var wearerScene = root.scene;
        var bodyScene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(Cfg.BodyScene, UnityEditor.SceneManagement.OpenSceneMode.Additive);
        try
        {
            var source = bodyScene.GetRootGameObjects().SingleOrDefault(g => g.name == Cfg.BodyRoot);
            if (!source) throw Failed("clone body root '" + Cfg.BodyRoot + "' not found in " + Cfg.BodyScene);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(wearerScene);
            var copy = UnityEngine.Object.Instantiate(source);
            copy.name = "EchoBodySource";
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, wearerScene);
            copy.SetActive(true);
            return copy;
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.CloseScene(bodyScene, true);
        }
    }

    static void GenerateFrom(GameObject root, GameObject source, Animator animator, Channel[] channels, int expected, StringBuilder report)
    {
        var sourceAnimator = source.GetComponent<Animator>();
        if (source != root)
        {
            if (!sourceAnimator || !sourceAnimator.isHuman) throw Failed("the clone body needs a humanoid Animator (Rig: Humanoid)");
            OntoBody(channels, sourceAnimator);
            report.AppendLine($"OCECHO_BODY {(Cfg.Ghost ? Cfg.BodyName : Cfg.BodyRoot + " from " + Cfg.BodyScene)} (wearer records, this body plays)");
            if (Cfg.Ghost) ghost = MeasureGhost(animator, sourceAnimator, report);
        }
        var armature = channels[0].Body;
        while (armature.parent && armature.parent != source.transform) armature = armature.parent;
        if (armature.parent != source.transform) throw Failed("humanoid armature is outside the avatar");
        bool offToo = Cfg.EveryOutfit && source == root;
        var plugObjects = offToo ? SpsPieces(root).Where(p => p.plug).Select(p => root.transform.Find(p.path)).Where(t => t).ToArray() : new Transform[0];
        var switchedRenderers = offToo ? SwitchedRenderers(root) : new HashSet<SkinnedMeshRenderer>();
        var skins = source.GetComponentsInChildren<SkinnedMeshRenderer>(offToo)
            .Where(r => ((r.enabled && r.gameObject.activeInHierarchy) || ((r.enabled || switchedRenderers.Contains(r)) && offToo && !InEchoObject(root.transform, r.transform)
                    && !IsPlugMesh(r, armature, plugObjects)
                    && r.bones.All(b => !b || b.IsChildOf(source.transform)) && (!r.rootBone || r.rootBone.IsChildOf(source.transform))))
                && !Cfg.HideNames.Any(n => r.name.Contains(n))
                && !Cfg.HideObjects.Any(h => r.transform.IsChildOf(h.transform))
                && !KeptOutOfUpload(r.transform, source.transform)
                && !(source == root && InPortalRig(r.transform, root.transform))
                && (r.sharedMesh || !Cfg.FromTool)).ToArray();
        if (skins.Length == 0 || skins.Any(r => !r.sharedMesh))
            throw Failed("expected enabled default skinned renderers with meshes");
        var physics = CopyPhysBones ? armature.GetComponentsInChildren<VRCPhysBone>(true) : Array.Empty<VRCPhysBone>();
        report.AppendLine("OCECHO_CHANNELS " + string.Join(", ", channels.Select(c => c.Name)));
        foreach (var skin in skins) report.AppendLine("OCECHO_SKIN " + PathOf(source.transform, skin.transform));
        foreach (var component in physics)
            report.AppendLine("OCECHO_PHYSBONE " + PathOf(source.transform, component.transform)
                + $" enabled={component.enabled} active={component.gameObject.activeInHierarchy}");

        string assets = CreateAssetFolder();
        var hudAssets = CreateHudAssets(assets);
        var all = Cfg;
        var clones = Cfg.Ids.Select((id, index) =>
        {
            var clone = ForClone(id, () =>
            {
                var own = channels;
                if (!ReferenceEquals(all, Cfg))
                {
                    own = GetChannels(animator);
                    if (source != root) OntoBody(own, sourceAnimator);
                }
                return BuildClone(root, source, sourceAnimator, own, armature, skins, physics, id, report);
            });
            clone.Index = index;
            return clone;
        }).ToArray();
        BuildHeads(root, animator, channels, clones, report);
        BuildBubbles(channels, clones, assets);
        Live = Cfg.Swap ? BuildLiveBody(root, animator, channels, armature, skins, physics, clones, report) : null;
        foreach (var clone in clones) clone.Hud = ForClone(clone.Id, () => BuildHud(animator, clone, hudAssets));
        foreach (var clone in clones) clone.Front = ForClone(clone.Id, () => BuildFrontHud(root, animator, clone, hudAssets));
        BuildFx(root, clones, assets, report);
        ForgetUndo(assets + "/EchoFX.controller");
        var placed = root.GetComponentsInChildren<Transform>(true).Select(t => (t, position: t.localPosition, rotation: t.localRotation, scale: t.localScale)).ToArray();
        animator.Rebind();
        foreach (var (t, position, rotation, scale) in placed)
        {
            if (t.localPosition != position) t.localPosition = position;
            if (t.localRotation != rotation) t.localRotation = rotation;
            if (t.localScale != scale) t.localScale = scale;
        }
        foreach (var c in channels)
            if (animator.GetBoneTransform(c.Bone) != c.Live)
                throw Failed($"the wearer's Animator binds {c.Bone} to {PathOf(root.transform, animator.GetBoneTransform(c.Bone))} instead of its own bone");
        report.AppendLine("OCECHO_BINDING wearer Animator binds its own bones (" + channels.Length + " checked)");
        int actual = CountConstraints(root);
        if (actual != expected || actual > ConstraintLimit)
            throw Failed($"counted {actual} constraints after generation, expected {expected}");
        report.AppendLine($"OCECHO_AUTHORED_OK constraints={actual} assets={assets}");
    }

    static void OntoBody(Channel[] channels, Animator body)
    {
        foreach (var c in channels)
        {
            c.Body = body.GetBoneTransform(c.Bone);
            if (!c.Body && (!Cfg.Ghost || c.IsHips)) throw Failed("the clone body has no " + c.Bone + " bone");
        }
    }

    static EchoClone BuildClone(GameObject root, GameObject source, Animator sourceAnimator, Channel[] channels, Transform armature,
        SkinnedMeshRenderer[] skins, VRCPhysBone[] physics, string id, StringBuilder report)
    {
        string prefix = Prefix(id);
        var anchor = Child(RigParent(root.transform), prefix + "Anchor");
        var clone = new EchoClone
        {
            Id = id,
            Anchor = AddConstraint<VRCParentConstraint>(anchor, false, true),
            PuppetAnchor = Child(anchor, prefix + "PuppetAnchor"),
            Capture = new VRCConstraintBase[Slots, channels.Length],
            Relay = new VRCConstraintBase[Cfg.Kind == EchoKind.Still ? 0 : Banks.Length, channels.Length],
            Output = new VRCConstraintBase[Cfg.Kind == EchoKind.Still ? 0 : channels.Length]
        };
        AddSource(clone.Anchor, root.transform, 1f);
        clone.PuppetAnchor.localPosition = Vector3.zero;
        clone.PuppetAnchor.localRotation = Quaternion.identity;
        clone.PuppetAnchor.localScale = Vector3.one * Cfg.Size;
        clone.Puppet = Child(clone.PuppetAnchor, "Puppet");
        var hipsParent = Cfg.Ghost ? Child(clone.PuppetAnchor, "HipsScale") : clone.PuppetAnchor;
        if (Cfg.Ghost) hipsParent.localScale = Vector3.one * ghost.Scale;
        var hipsProxy = Child(hipsParent, "HipsProxy");
        var bodyRoot = Cfg.Ghost ? Child(clone.Puppet, "EchoBody") : clone.Puppet;
        if (Cfg.Ghost) bodyRoot.localScale = Divide(source.transform.lossyScale, root.transform.lossyScale);
        var copies = new Dictionary<Transform, Transform> { { source.transform, bodyRoot } };
        foreach (var bone in armature.GetComponentsInChildren<Transform>(true)) CopyPath(bone, copies);
        foreach (var channel in channels) CopyPath(channel.Body, copies);
        foreach (var skin in skins) CopySkin(skin, copies);
        foreach (var skin in skins) if (!skin.enabled) copies[skin.transform].gameObject.SetActive(false);
        foreach (var component in physics)
            if (component.rootTransform)
                foreach (var bone in component.rootTransform.GetComponentsInChildren<Transform>(true)) CopyPath(bone, copies);
        foreach (var component in physics) CopyPhysics(component, copies, report, id);
        var wearerAnimator = root.GetComponent<Animator>();
        var ghostCopies = Cfg.Ghost ? new Dictionary<Transform, Transform> { { root.transform, clone.Puppet } } : copies;
        if (Cfg.Ghost)
        {
            foreach (var bone in HumanBones(wearerAnimator)) CopyPath(bone, ghostCopies);
            var wearerArmature = root.transform.Find(ArmatureNameOf(root.transform));
            ghostCopies[wearerArmature].localScale = wearerArmature.localScale * ghost.Scale;
            ghostCopies[wearerArmature].name = ForeignArmatureName;
            copies[armature].name = "EchoBodyArmature";
        }
        bool preset = HandsMode != EchoHands.Snapshot && HandsMode != EchoHands.PerFinger && HandsMode != EchoHands.EveryJoint;
        var hands = Cfg.Ghost && !preset
            ? BuildHands(wearerAnimator, wearerAnimator, channels, ghostCopies, clone, id, report)
            : BuildHands(wearerAnimator, sourceAnimator, channels, copies, clone, id, report);
        if (Cfg.ForeignBody && !Cfg.Ghost) copies[armature].name = ForeignArmatureName;
        VerifyPuppet(clone.Puppet, skins.Length, physics.Length);
        clone.Skins = clone.Puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (var skin in clone.Skins) skin.enabled = false;

        Transform Driven(Channel channel) => Cfg.Ghost ? ghostCopies[channel.Live] : copies[channel.Body];
        if (Cfg.Kind == EchoKind.Still)
        {
            bool scaled = Cfg.Ghost || Cfg.Sized;
            for (int b = 0; b < channels.Length; b++)
            {
                var channel = channels[b];
                if (scaled && channel.IsHips)
                {
                    var slot = Child(anchor, prefix + "StillHips");
                    clone.Capture[0, b] = NewBoneConstraint(slot, true, false, false);
                    AddSource(clone.Capture[0, b], channel.Live, 1f);
                    AddSource(NewBoneConstraint(hipsProxy, true, true, true), slot, 1f);
                    AddSource(AddConstraint<VRCParentConstraint>(Driven(channel), false, true), hipsProxy, 1f);
                    continue;
                }
                clone.Capture[0, b] = NewBoneConstraint(Driven(channel), channel.IsHips, !channel.IsHips, false);
                AddSource(clone.Capture[0, b], channel.Live, 1f);
            }
            if (!scaled) UnityEngine.Object.DestroyImmediate(hipsProxy.gameObject);
            int stillFollowers = Cfg.Ghost ? BuildFollowers(wearerAnimator, sourceAnimator, channels, ghostCopies, copies, report, id) : 0;
            report.AppendLine($"OCECHO_CLONE {id} still bones={channels.Length} constraints={channels.Length + 1 + hands.held + 2 * hands.follows + stillFollowers + (scaled ? 2 : 0)}"
                + $" skins={skins.Length} physBones={physics.Length} curledJoints={hands.curled}/30");
            return clone;
        }

        var hipsSource = Cfg.Kind == EchoKind.Shadow ? BuildSide(root, id, channels[0].Live) : channels[0].Live;
        var slotRoot = Child(anchor, prefix + "Slots");
        for (int slot = 0; slot < Slots; slot++)
        {
            var frame = Child(slotRoot, SlotName(slot));
            for (int b = 0; b < channels.Length; b++)
            {
                var channel = channels[b];
                var target = Child(frame, channel.Name);
                clone.Capture[slot, b] = NewBoneConstraint(target, channel.IsHips, !channel.IsHips, false);
                AddSource(clone.Capture[slot, b], channel.IsHips ? hipsSource : channel.Live, 1f);
                target.localRotation = channel.IsHips
                    ? Quaternion.Inverse(anchor.rotation) * channel.Live.rotation : channel.Live.localRotation;
                if (channel.IsHips) target.localPosition = anchor.InverseTransformPoint(channel.Live.position);
            }
        }

        var playback = Child(anchor, prefix + "Relays");
        var relayRoots = Banks.Select((_, i) => Child(playback, "R" + i)).ToArray();
        for (int b = 0; b < channels.Length; b++)
        {
            var channel = channels[b];
            var puppetBone = Driven(channel);
            for (int bank = 0; bank < Banks.Length; bank++)
            {
                var relay = NewBoneConstraint(Child(relayRoots[bank], channel.Name), channel.IsHips, true, true);
                clone.Relay[bank, b] = relay;
                int[] sources = Banks[bank];
                for (int i = 0; i < sources.Length; i++)
                    AddSource(relay, clone.Capture[sources[i], b].transform, i == 0 ? 1f : 0f);
            }
            var output = NewBoneConstraint(channel.IsHips ? hipsProxy : puppetBone, channel.IsHips, true, true);
            clone.Output[b] = output;
            for (int bank = 0; bank < Banks.Length; bank++)
                AddSource(output, clone.Relay[bank, b].transform, bank == 0 ? 1f : 0f);
            if (Cfg.StartPoseSeam) AddSource(output, clone.Capture[0, b].transform, 0f);
            if (channel.IsHips)
                AddSource(AddConstraint<VRCParentConstraint>(puppetBone, false, true), hipsProxy, 1f);
        }
        int followers = Cfg.Ghost ? BuildFollowers(wearerAnimator, sourceAnimator, channels, ghostCopies, copies, report, id) : 0;
        report.AppendLine($"OCECHO_CLONE {id} bones={channels.Length} slots={Slots} constraints={(Slots + Banks.Length + 1) * channels.Length + 2 + hands.held + 2 * hands.follows + followers}"
            + $" skins={skins.Length} physBones={physics.Length} curledJoints={hands.curled}/30");
        return clone;
    }

    sealed class GhostInfo
    {
        public float Scale;
        public Dictionary<HumanBodyBones, Quaternion> WearerRef, BodyRef;
    }
    static GhostInfo ghost;

    static GhostInfo MeasureGhost(Animator wearer, Animator body, StringBuilder report)
    {
        var info = new GhostInfo { WearerRef = ReferencePose(wearer, out float wearerHips), BodyRef = ReferencePose(body, out float bodyHips) };
        if (wearerHips <= 0.01f || bodyHips <= 0.01f) throw Failed($"could not measure hips heights (wearer {wearerHips}, clone body {bodyHips})");
        info.Scale = bodyHips / wearerHips;
        report.AppendLine(FormattableString.Invariant($"OCECHO_GHOST scale={info.Scale:0.0000} wearerHips={wearerHips:0.000} bodyHips={bodyHips:0.000} body={Cfg.BodyName}"));
        return info;
    }

    static Dictionary<HumanBodyBones, Quaternion> ReferencePose(Animator animator, out float hipsHeight)
    {
        var root = animator.transform;
        var saved = root.GetComponentsInChildren<Transform>(true).Select(t => (t, t.localPosition, t.localRotation, t.localScale)).ToArray();
        var handler = new HumanPoseHandler(animator.avatar, root);
        try
        {
            var pose = new HumanPose();
            handler.GetHumanPose(ref pose);
            pose.muscles = new float[pose.muscles.Length];
            pose.bodyRotation = Quaternion.identity;
            handler.SetHumanPose(ref pose);
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            hipsHeight = Vector3.Dot(hips.position - root.position, root.up);
            return Enumerable.Range(0, (int)HumanBodyBones.LastBone).Select(i => (HumanBodyBones)i)
                .Where(b => animator.GetBoneTransform(b))
                .ToDictionary(b => b, b => Quaternion.Inverse(root.rotation) * animator.GetBoneTransform(b).rotation);
        }
        finally
        {
            foreach (var (t, position, rotation, scale) in saved) { t.localPosition = position; t.localRotation = rotation; t.localScale = scale; }
            handler.Dispose();
        }
    }

    static IEnumerable<Transform> HumanBones(Animator animator) =>
        Enumerable.Range(0, (int)HumanBodyBones.LastBone).Select(i => animator.GetBoneTransform((HumanBodyBones)i)).Where(t => t);

    static int BuildFollowers(Animator wearer, Animator body, Channel[] channels, Dictionary<Transform, Transform> ghostCopies,
        Dictionary<Transform, Transform> bodyCopies, StringBuilder report, string id)
    {
        int count = 0;
        foreach (var bone in DrivenHumanBones(wearer, channels))
        {
            var bodyBone = body.GetBoneTransform(bone);
            if (!bodyBone || !bodyCopies.TryGetValue(bodyBone, out var target)) continue;
            var frame = Child(ghostCopies[wearer.GetBoneTransform(bone)], BodyFramePrefix + bone);
            frame.localRotation = Quaternion.Inverse(ghost.WearerRef[bone]) * ghost.BodyRef[bone];
            var follow = bone == HumanBodyBones.Hips ? (VRCConstraintBase)AddConstraint<VRCParentConstraint>(target, false, true)
                : AddConstraint<VRCRotationConstraint>(target, false, true);
            AddSource(follow, frame, 1f);
            count++;
        }
        report.AppendLine($"OCECHO_FOLLOWERS {id} {count} stand-in bones follow the ghost");
        return count;
    }

    internal const string SpsMountPrefix = "EchoSpsMount_", BodyFramePrefix = "EchoBodyFrame_";

    static Vector3 Divide(Vector3 a, Vector3 b) => new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);

    static Transform CopyPath(Transform source, Dictionary<Transform, Transform> copies)
    {
        if (!source) return null;
        if (copies.TryGetValue(source, out var existing)) return existing;
        if (!source.parent) throw Failed("puppet reference is outside the avatar: " + source.name);
        var copy = Child(CopyPath(source.parent, copies), source.name);
        copy.localPosition = source.localPosition;
        copy.localRotation = source.localRotation;
        copy.localScale = source.localScale;
        copy.gameObject.layer = source.gameObject.layer;
        copy.gameObject.SetActive(source.gameObject.activeSelf);
        copies.Add(source, copy);
        return copy;
    }

    static void CopySkin(SkinnedMeshRenderer skin, Dictionary<Transform, Transform> copies)
    {
        var target = CopyPath(skin.transform, copies).gameObject.AddComponent<SkinnedMeshRenderer>();
        EditorUtility.CopySerialized(skin, target);
        target.sharedMesh = skin.sharedMesh;
        target.sharedMaterials = skin.sharedMaterials;
        target.bones = skin.bones.Select(b => CopyPath(b, copies)).ToArray();
        target.rootBone = CopyPath(skin.rootBone, copies);
        target.probeAnchor = skin.probeAnchor && copies.TryGetValue(skin.probeAnchor, out var probe) ? probe : null;
        target.lightProbeProxyVolumeOverride = null;
        target.localBounds = skin.localBounds;
        for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
            target.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
    }

    static void CopyPhysics(VRCPhysBone source, Dictionary<Transform, Transform> copies, StringBuilder report, string id)
    {
        var target = copies[source.transform].gameObject.AddComponent<VRCPhysBone>();
        EditorUtility.CopySerialized(source, target);
        target.rootTransform = CopyPath(source.rootTransform, copies);
        target.ignoreTransforms = source.ignoreTransforms == null ? new List<Transform>() :
            source.ignoreTransforms.Where(t => t && copies.ContainsKey(t)).Select(t => copies[t]).ToList();
        target.colliders?.Clear();
        target.parameter = "";
        target.resetWhenDisabled = true;
        if (source.ignoreTransforms != null && source.ignoreTransforms.Count != target.ignoreTransforms.Count)
            report.AppendLine($"OCECHO_PHYSBONE_NOTE {id} {source.name} discarded null or out-of-puppet ignore references");
    }

    static (int curled, int held, int follows) BuildHands(Animator wearer, Animator body, Channel[] channels,
        Dictionary<Transform, Transform> copies, EchoClone clone, string id, StringBuilder report)
    {
        var mode = HandsMode;
        int curled = 0, held = 0, follows = 0;
        switch (mode)
        {
            case EchoHands.Snapshot:
                foreach (var joint in FingerJoints())
                {
                    var live = wearer.GetBoneTransform(joint);
                    var bodyBone = body.GetBoneTransform(joint);
                    if (!live || !bodyBone || !copies.TryGetValue(bodyBone, out var puppet)) continue;
                    var capture = AddConstraint<VRCRotationConstraint>(puppet, true, false);
                    AddSource(capture, live, 1f);
                    clone.Snapshot.Add(capture);
                    held++;
                }
                break;
            case EchoHands.PerFinger:
                foreach (var baseJoint in FingerJoints().Where(IsFingerBase))
                {
                    var baseBody = body.GetBoneTransform(baseJoint);
                    if (!baseBody || !copies.TryGetValue(baseBody, out var basePuppet) || !basePuppet.parent) continue;
                    for (int k = 1; k <= 2; k++)
                    {
                        var jointBody = body.GetBoneTransform((HumanBodyBones)((int)baseJoint + k));
                        if (!jointBody || !copies.TryGetValue(jointBody, out var jointPuppet)) continue;
                        var frame = Child(basePuppet.parent, "EchoFollowFrame_" + jointBody.name);
                        frame.localRotation = basePuppet.localRotation * Quaternion.Inverse(jointPuppet.localRotation);
                        var follow = Child(frame, "EchoFollow_" + jointBody.name);
                        AddSource(AddConstraint<VRCRotationConstraint>(follow, false, true), basePuppet, 1f);
                        AddSource(AddConstraint<VRCRotationConstraint>(jointPuppet, true, true), follow, 1f);
                        follows++;
                    }
                }
                break;
            case EchoHands.EveryJoint:
                break;
            default:
                float degrees = PresetCurl(mode);
                if (degrees != 0f) curled = CurlFingers(body, copies, true, degrees) + CurlFingers(body, copies, false, degrees);
                break;
        }
        report.AppendLine($"OCECHO_HANDS {id} mode={mode} held={held} follows={follows} curled={curled}"
            + $" recordedFingerJoints={channels.Count(c => IsFinger(c.Bone))}");
        return (curled, held, follows);
    }

    static int CurlFingers(Animator animator, Dictionary<Transform, Transform> copies, bool left, float degrees)
    {
        if (!GetPalm(animator, left, out var hand, out _, out _, out var palmNormal)) return 0;
        int first = (int)(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
        int curled = 0;
        for (int finger = 0; finger < 5; finger++)
        for (int joint = 0; joint < 3; joint++)
        {
            int index = first + 3 * finger + joint;
            var live = animator.GetBoneTransform((HumanBodyBones)index);
            if (!live || !copies.TryGetValue(live, out var puppet)) continue;
            var next = joint < 2 ? animator.GetBoneTransform((HumanBodyBones)(index + 1)) :
                live.childCount == 1 ? live.GetChild(0) : null;
            var previous = joint == 0 ? hand : animator.GetBoneTransform((HumanBodyBones)(index - 1));
            var direction = next ? next.position - live.position : previous ? live.position - previous.position : Vector3.zero;
            var axis = Vector3.Cross(direction.normalized, palmNormal);
            if (axis.sqrMagnitude < 0.01f) continue;
            puppet.localRotation *= Quaternion.AngleAxis(degrees, live.InverseTransformDirection(axis.normalized));
            curled++;
        }
        return curled;
    }

    static void ForgetUndo(string controllerPath)
    {
        Undo.FlushUndoRecordObjects();
        foreach (var part in AssetDatabase.LoadAllAssetsAtPath(controllerPath).Where(x => x)) Undo.ClearUndo(part);
    }

    static string CreateAssetFolder()
    {
        string made = "Assets";
        foreach (string part in AssetRoot.Split('/').Skip(1))
        {
            if (!AssetDatabase.IsValidFolder(made + "/" + part)) AssetDatabase.CreateFolder(made, part);
            made += "/" + part;
        }
        string path = AssetDatabase.GenerateUniqueAssetPath(AssetRoot + "/Take");
        string guid = AssetDatabase.CreateFolder(AssetRoot, System.IO.Path.GetFileName(path));
        if (string.IsNullOrEmpty(guid)) throw Failed("could not create Echo asset folder");
        return AssetDatabase.GUIDToAssetPath(guid);
    }

    static Transform Child(Transform parent, string name)
    {
        var child = new GameObject(name).transform;
        child.SetParent(parent, false);
        return child;
    }

    internal static string PathOf(Transform root, Transform target) => AnimationUtility.CalculateTransformPath(target, root);

    static VRCConstraintBase NewBoneConstraint(Transform target, bool hips, bool local, bool active) =>
        hips ? (VRCConstraintBase)AddConstraint<VRCParentConstraint>(target, local, active) :
            AddConstraint<VRCRotationConstraint>(target, local, active);

    static readonly System.Reflection.MemberInfo SmoothingFactor = typeof(VRCConstraintBase).GetMember("SmoothingFactor").FirstOrDefault();

    static T AddConstraint<T>(Transform target, bool local, bool active) where T : VRCConstraintBase
    {
        var constraint = target.gameObject.AddComponent<T>();
        constraint.GlobalWeight = 1f;
        if (SmoothingFactor is System.Reflection.PropertyInfo property) property.SetValue(constraint, 0f);
        else if (SmoothingFactor is System.Reflection.FieldInfo field) field.SetValue(constraint, 0f);
        constraint.SolveInLocalSpace = local;
        constraint.Locked = true;
        constraint.RebakeOffsetsWhenUnfrozen = false;
        constraint.FreezeToWorld = false;
        constraint.IsActive = active;
        return constraint;
    }

    static void AddSource(VRCConstraintBase constraint, Transform source, float weight) =>
        constraint.Sources.Add(new VRCConstraintSource(source, weight, Vector3.zero, Vector3.zero));
}
