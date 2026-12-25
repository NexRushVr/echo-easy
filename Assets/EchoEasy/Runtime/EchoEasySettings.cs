using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

[DisallowMultipleComponent]
[AddComponentMenu("Echo Easy/Echo Easy Settings")]
public sealed class EchoEasySettings : MonoBehaviour, IEditorOnly
{
    public const int Version = 1;

    [Tooltip("How many clones you can place.")]
    [Range(1, 10)] public int clones = 2;

    [Tooltip("Poses recorded per second. More = smoother but fewer seconds fit.")]
    public int posesPerSecond = 6;

    [Tooltip("Poses per loop. Loop length = poses / poses per second.")]
    public int poses = 39;

    [Tooltip("Per clone: can you swap places with it? The first one adds a live copy of your body; more are nearly free.")]
    public List<bool> swap = new List<bool> { true, true };

    [Tooltip("A placed clone shows its plug and takes any plug from the start (SPS avatars only).")]
    public bool clonesStartWithSps;

    [Tooltip("Where the Clones menu goes in your Action Menu. Empty = the top page.")]
    public string menuFolder = "";

    [Tooltip("Clothes or props the clones should never wear.")]
    public List<GameObject> hideOnClones = new List<GameObject>();

    [Tooltip("Clones get every outfit on your avatar (also the ones that are off now) and switch outfits with you. Off: clones only wear what is on when you add them (fewer meshes on each clone).")]
    public bool everyOutfit = true;

    [Tooltip("Off: a piece of clothing the clones cannot wear is left off them and off your body while you swap, with a warning in the test build and the Console. On: the upload stops instead.")]
    public bool stopIfClonesCantWear;

    [Tooltip("How big the clones are next to you. 1 = your size, 0.5 = half, 2 = double.")]
    [Range(MinSize, MaxSize)] public float cloneSize = 1f;
    public const float MinSize = 0.1f, MaxSize = 5f;
    public static float ClampSize(float size) => size > 0f ? Mathf.Clamp(size, MinSize, MaxSize) : 1f;

    public enum Arrival { None, Pop, Grow, DropIn }
    public enum SlowChange { None, Bigger, Turn, Creep }
    [Tooltip("How a clone appears once it is recorded.")]
    public Arrival arrival;
    [Tooltip("What a placed clone does very slowly while it stands there.")]
    public SlowChange slowChange;
    [Tooltip("Adds Look at me and Look here to the game menu: the clones turn their heads to you, or to a spot you pick by standing there.")]
    public bool headsTurn;
    [Tooltip("A small speech bubble over each clone. Everyone reads the line that fits how close they are.")]
    public bool bubble;
    public string bubbleFar = "psst", bubbleMiddle = "closer...", bubbleNear = "boo";
    [Tooltip("Reel only: how long the clone holds each pose, in seconds.")]
    [Range(MinHold, MaxHold)] public float reelHoldSeconds = DefaultHold;
    public const float MinHold = 1f, MaxHold = 20f, DefaultHold = 4f;
    [Tooltip("Shadow only: how far beside your path the shadow walks, in metres.")]
    [Range(MinSide, MaxSide)] public float shadowSide = DefaultSide;
    public const float MinSide = 0.3f, MaxSide = 2f, DefaultSide = 0.8f;

    [Tooltip("Adds Pocket buttons: a clone disappears but keeps its recording, comes with you, and stands where you are when you press again.")]
    public bool pocket;
    [Tooltip("Adds Freeze, Half speed and Backwards for looping clones, all at once.")]
    public bool speeds;
    [Tooltip("Adds a Vanish button: your own body is gone for up to 8 seconds while your clone stays.")]
    public bool decoy;
    [Tooltip("Adds Hop (one clone shows at a time, every few seconds another one) and Reveal (they appear one after another). Needs two clones or more.")]
    public bool hop;

    public const int DataVersion = 2;
    [HideInInspector] public int dataVersion;

    public enum CloneKind { Loop, Still, Shadow, Reel }
    public enum HandMode { Cupped, Relaxed, Flat, Fist, Snapshot, PerFinger, EveryJoint }

    [Tooltip("Loop: the clone replays a recorded loop. Still: the clone freezes with the pose and face you had when you placed it (fast, cheap). Shadow: a second you that does what you did a few seconds ago. Reel: the clone goes through four poses you strike.")]
    public CloneKind kind;
    [Tooltip("Looping clones only: how many of them, counted from the last one, freeze like a photo instead of replaying your recording. A frozen clone costs far less.")]
    public int stillClones;
    [Tooltip("What the clones' hands do. Presets are free; Snapshot holds your real hand shape; Per finger and Every joint record finger movement and cost loop time.")]
    public HandMode hands;
    [Tooltip("Bones the clones do not record (they stay in their rest pose). Hips cannot be skipped.")]
    public List<string> skipBones = new List<string>();
    [Tooltip("Also record the toes.")]
    public bool toes;
    [Tooltip("Smooth curve between poses instead of straight lines (costs a second set of relays per bone; up to 105 poses).")]
    public bool smoothCurve;
    [Tooltip("Seconds over which the end of the loop eases back into its start. -1 = automatic (20% of the loop, at most 1.5 s). 0 = hard cut.")]
    public float loopBlendSeconds = -1f;
    [Tooltip("Another avatar to use as the clones' body (empty = your own avatar).")]
    public GameObject cloneBody;
    [Tooltip("SPS plugs/sockets (by object path on your avatar) the clones should NOT get. Each piece costs contacts (256 max).")]
    public List<string> spsSkip = new List<string>();
    [HideInInspector] public bool spsFromStandIn;

    [HideInInspector] public int measuredBuildConstraints = -1, measuredContacts = -1, measuredPhysBones = -1;
    [HideInInspector] public int measuredSpsConstraints = -1, measuredSpsContacts = -1, measuredSpsPhysBones = -1;
    [HideInInspector] public string measuredKey = "";

    bool Legacy => dataVersion < DataVersion;

    void Reset()
    {
        dataVersion = DataVersion;
        kind = CloneKind.Loop;
        stillClones = 0;
        hands = HandMode.Snapshot;
        skipBones = new List<string>();
        toes = false;
        smoothCurve = false;
        loopBlendSeconds = -1f;
        menuFolder = "";
    }

    public void UpgradeKeepingBehaviour()
    {
        if (!Legacy) return;
        kind = CloneKind.Loop;
        stillClones = 0;
        hands = HandMode.Cupped;
        skipBones = new List<string>();
        toes = false;
        smoothCurve = false;
        loopBlendSeconds = -1f;
        cloneBody = null;
        dataVersion = DataVersion;
    }

    [HideInInspector] public string generatedFolder = "";
    [HideInInspector] public int builtVersion;
    [HideInInspector] public string builtJson = "";
    [HideInInspector] public List<string> builtMeshes = new List<string>();
    [HideInInspector] public string builtWith = "";

    [Serializable]
    public sealed class Choices
    {
        public int clones, posesPerSecond, poses;
        public List<bool> swap = new List<bool>();
        public bool clonesStartWithSps;
        public string menuFolder = "";
        public CloneKind kind;
        public HandMode hands;
        public List<string> skipBones = new List<string>();
        public bool toes, smoothCurve;
        public float loopBlendSeconds = -1f;
        public string cloneBody = "";
        public bool spsFromStandIn;
        public List<string> spsSkip = new List<string>();
        public float cloneSize = 1f;
        public List<string> hiddenOnClones = new List<string>();
        public int stillClones;
        public bool pocket, speeds, decoy, hop;
        public bool everyOutfit;
        public Arrival arrival;
        public SlowChange slowChange;
        public float shadowSide = DefaultSide;
        public bool headsTurn;
        public float reelHoldSeconds = DefaultHold;
        public bool bubble;
        public string bubbleFar = "", bubbleMiddle = "", bubbleNear = "";
    }

    public Choices Current()
    {
        var c = new Choices
        {
            clones = clones, posesPerSecond = posesPerSecond, poses = poses,
            swap = new List<bool>(swap.GetRange(0, Math.Min(swap.Count, Math.Max(0, clones)))),
            clonesStartWithSps = clonesStartWithSps, menuFolder = menuFolder ?? "", everyOutfit = everyOutfit, cloneSize = ClampSize(cloneSize),
            arrival = arrival, slowChange = slowChange, headsTurn = headsTurn,
            pocket = pocket, speeds = speeds, decoy = decoy, hop = hop
        };
        c.bubble = bubble;
        if (bubble) { c.bubbleFar = bubbleFar ?? ""; c.bubbleMiddle = bubbleMiddle ?? ""; c.bubbleNear = bubbleNear ?? ""; }
        foreach (var hidden in hideOnClones) if (hidden) c.hiddenOnClones.Add(PathFrom(hidden.transform));
        if (Legacy) return c;
        c.kind = kind;
        c.stillClones = StillAmong(kind, clones, stillClones);
        c.hands = hands;
        c.skipBones = new List<string>(skipBones ?? new List<string>());
        c.toes = toes;
        c.smoothCurve = smoothCurve;
        c.loopBlendSeconds = loopBlendSeconds;
        c.cloneBody = cloneBody ? cloneBody.name : "";
        c.spsFromStandIn = spsFromStandIn;
        c.spsSkip = new List<string>(spsSkip ?? new List<string>());
        if (kind == CloneKind.Shadow) c.shadowSide = Mathf.Clamp(shadowSide, MinSide, MaxSide);
        if (kind == CloneKind.Reel) c.reelHoldSeconds = Mathf.Clamp(reelHoldSeconds, MinHold, MaxHold);
        return c;
    }

    public static int StillAmong(CloneKind kind, int clones, int wanted) => kind == CloneKind.Loop ? Mathf.Clamp(wanted, 0, Math.Max(0, clones - 1)) : 0;

    string PathFrom(Transform t)
    {
        string path = t.name;
        for (t = t.parent; t && t != transform; t = t.parent) path = t.name + "/" + path;
        return path;
    }

    public Choices Built() => builtVersion > 0 && !string.IsNullOrEmpty(builtJson) ? JsonUtility.FromJson<Choices>(builtJson) : null;

    public bool ChangedSinceAdd
    {
        get
        {
            if (builtVersion <= 0) return false;
            var current = Current();
            if (BuiltBeforeEveryOutfit) current.everyOutfit = false;
            var built = Built();
            if (!builtJson.Contains("\"hiddenOnClones\"")) built.hiddenOnClones = current.hiddenOnClones;
            return JsonUtility.ToJson(built) != JsonUtility.ToJson(current);
        }
    }

    public bool BuiltBeforeEveryOutfit => builtVersion > 0 && !string.IsNullOrEmpty(builtJson) && !builtJson.Contains("\"everyOutfit\"");

    public static bool SwapFor(Choices c, int clone) => clone >= 0 && clone < c.swap.Count && c.swap[clone];
    public bool SwapFor(int clone) => SwapFor(Current(), clone);
}
