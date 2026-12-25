using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.SDKBase;

public static partial class OCEcho
{
    internal const string LiveId = "Live";
    internal const string Swap = "OCEcho/Swap";
    internal const string SwapMenu = "OCEcho/SwapMenu";
    const float SwapStepSeconds = 0.1f;
    const float SwapRestSeconds = 0.5f;

    internal static IEnumerable<string> PuppetIds => Cfg.Swap ? Cfg.Ids.Concat(new[] { LiveId }) : Cfg.Ids;

    sealed class LiveBody
    {
        public VRCParentConstraint Anchor;
        public Transform Puppet;
        public SkinnedMeshRenderer[] Skins;
        public int Bones;
    }

    static LiveBody Live;

    static Transform[] LiveBones(Animator animator, Channel[] channels) =>
        Recorded.Select(b => animator.GetBoneTransform(b)).Where(t => t).Concat(channels.Select(c => c.Live))
            .Concat(Enumerable.Range((int)HumanBodyBones.LeftThumbProximal, 30)
                .Select(b => animator.GetBoneTransform((HumanBodyBones)b)).Where(t => t))
            .Distinct().ToArray();

    static LiveBody BuildLiveBody(GameObject root, Animator animator, Channel[] channels, Transform armature,
        SkinnedMeshRenderer[] skins, VRCPhysBone[] physics, EchoClone[] clones, StringBuilder report)
    {
        string prefix = Prefix(LiveId);
        var anchor = Child(RigParent(root.transform), prefix + "Anchor");
        var live = new LiveBody { Anchor = AddConstraint<VRCParentConstraint>(anchor, false, true) };
        var swappable = Swappable(clones);
        if (swappable.Length == 0) throw Failed("Swap is on but no clone can swap");
        for (int i = 0; i < swappable.Length; i++) AddSource(live.Anchor, swappable[i].Anchor.transform, i == 0 ? 1f : 0f);
        var puppetAnchor = Child(anchor, prefix + "PuppetAnchor");
        live.Puppet = Child(puppetAnchor, "Puppet");
        var copies = new Dictionary<Transform, Transform> { { root.transform, live.Puppet } };
        foreach (var bone in armature.GetComponentsInChildren<Transform>(true)) CopyPath(bone, copies);
        foreach (var skin in skins) CopySkin(skin, copies);
        foreach (var skin in skins) if (!skin.enabled) copies[skin.transform].gameObject.SetActive(false);
        foreach (var component in physics)
            if (component.rootTransform)
                foreach (var bone in component.rootTransform.GetComponentsInChildren<Transform>(true)) CopyPath(bone, copies);
        foreach (var component in physics) CopyPhysics(component, copies, report, LiveId);
        var bones = LiveBones(animator, channels);
        foreach (var bone in bones)
        {
            if (!copies.TryGetValue(bone, out var target)) throw Failed("live body is missing bone " + bone.name);
            var constraint = NewBoneConstraint(target, bone == channels[0].Live, true, true);
            AddSource(constraint, bone, 1f);
        }
        live.Bones = bones.Length;
        VerifyPuppet(live.Puppet, skins.Length, physics.Length);
        live.Skins = live.Puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (var skin in live.Skins) skin.enabled = false;
        foreach (var clone in swappable) AddSource(clone.Anchor, anchor, 0f);
        report.AppendLine($"OCECHO_SWAP live body: {bones.Length} live bones + 1 anchor = {bones.Length + 1} constraints, {live.Skins.Length} skins,"
            + $" {physics.Length} PhysBones, swappable clones {string.Join(",", swappable.Select(c => c.Id))} (0 constraints each), 1 synced Int");
        return live;
    }

    static EchoClone[] Swappable(EchoClone[] clones) => clones.Where(c => CanSwap(c.Index)).ToArray();

    static VRCExpressionParameters.Parameter[] SwapParams() => new[] { (Swap, true), (SwapMenu, false) }.Select(p => new VRCExpressionParameters.Parameter
    {
        name = p.Item1, valueType = VRCExpressionParameters.ValueType.Int, networkSynced = p.Item2, saved = false, defaultValue = 0f
    }).ToArray();

    static VRCAvatarParameterDriver SetInts(AnimatorState state, float value, params string[] names)
    {
        var driver = state.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
        driver.localOnly = true;
        driver.parameters = names.Select(n => new VRC_AvatarParameterDriver.Parameter { name = n, value = value, type = VRC_AvatarParameterDriver.ChangeType.Set }).ToList();
        return driver;
    }

    static void AddSwapMenuLayer(AnimatorController controller, EchoClone[] swappable)
    {
        var layer = AddLayer(controller, "OCEcho Swap Menu");
        var choices = new[] { 0f }.Concat(swappable.Select(c => c.Index + 1f)).ToArray();
        var states = choices.Select(n => State(layer, "Choice" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), null)).ToArray();
        layer.defaultState = states[0];
        for (int i = 0; i < states.Length; i++) SetInts(states[i], choices[i], Swap);
        foreach (var from in states)
            for (int i = 0; i < states.Length; i++)
                if (from != states[i]) TransitionInt(from, states[i], (SwapMenu, AnimatorConditionMode.Equals, choices[i]));
    }

    static void AddSwapLayer(Transform root, AnimatorController controller, string folder, EchoClone[] clones)
    {
        var live = Live ?? throw Failed("swap layer without a live body");
        clones = Swappable(clones);
        var layer = AddLayer(controller, "OCEcho Swap");
        string livePath = PathOf(root, live.Anchor.transform);
        AnimationClip Clip(string name, float length, int? liveOn, bool liveFrozen, bool showLive,
            params (EchoClone clone, bool? frozen, bool onLive)[] cloneAnchors)
        {
            var clip = NewClip("Swap_" + name);
            for (int i = 0; i < clones.Length; i++)
                SetConstant(clip, EditorCurveBinding.FloatCurve(livePath, typeof(VRCParentConstraint), WeightName(i)),
                    i == (liveOn ?? 0) ? 1f : 0f, length);
            SetConstant(clip, Property(root, live.Anchor, nameof(VRCConstraintBase.FreezeToWorld)), liveFrozen ? 1f : 0f, length);
            foreach (var skin in live.Skins)
                SetConstant(clip, EditorCurveBinding.FloatCurve(PathOf(root, skin.transform), typeof(SkinnedMeshRenderer), "m_Enabled"),
                    showLive ? 1f : 0f, length);
            foreach (var clone in clones)
            {
                var entry = cloneAnchors.FirstOrDefault(c => c.clone == clone);
                bool onLive = entry.clone != null && entry.onLive;
                SetWeight(root, clip, clone.Anchor, 0, new[] { new Keyframe(0f, onLive ? 0f : 1f), new Keyframe(length, onLive ? 0f : 1f) });
                SetWeight(root, clip, clone.Anchor, 1, new[] { new Keyframe(0f, onLive ? 1f : 0f), new Keyframe(length, onLive ? 1f : 0f) });
                if (entry.clone != null && entry.frozen.HasValue)
                    SetConstant(clip, Property(root, clone.Anchor, nameof(VRCConstraintBase.FreezeToWorld)), entry.frozen.Value ? 1f : 0f, length);
            }
            return SaveClip(folder, clip);
        }
        var normal = State(layer, "Normal", Clip("Normal", PrimeSeconds, null, false, false));
        layer.defaultState = normal;
        foreach (var clone in clones)
        {
            float n = clone.Index + 1;
            string play = clone.Param("Play"), latch = clone.Param("Captured");
            string id = clone.Id;
            int source = Array.IndexOf(clones, clone);
            var inA = State(layer, "In" + id + "A", Clip("In" + id + "A", SwapStepSeconds, source, false, false));
            var inB = State(layer, "In" + id + "B", Clip("In" + id + "B", SwapStepSeconds, source, true, true, (clone, false, false)));
            var swapped = State(layer, "Swapped" + id, Clip("Swapped" + id, PrimeSeconds, source, true, true, (clone, true, false)));
            var outA = State(layer, "Out" + id + "A", Clip("Out" + id + "A", SwapStepSeconds, source, true, true, (clone, false, true)));
            var outB = State(layer, "Out" + id + "B", Clip("Out" + id + "B", SwapStepSeconds, source, true, false, (clone, true, true)));
            var stopA = State(layer, "Stop" + id + "A", outA.motion);
            SetInts(stopA, 0f, Swap, SwapMenu);
            TransitionInt(normal, inA, (Swap, AnimatorConditionMode.Equals, n), (play, AnimatorConditionMode.If, 0f), (latch, AnimatorConditionMode.If, 0f));
            if (Cfg.CanHide) NotWhileHidden(normal, clone.Id);
            Transition(inA, inB, true);
            Transition(inB, swapped, true);
            TransitionInt(swapped, stopA, (play, AnimatorConditionMode.IfNot, 0f));
            TransitionInt(swapped, stopA, (latch, AnimatorConditionMode.IfNot, 0f));
            TransitionInt(swapped, outA, (Swap, AnimatorConditionMode.NotEqual, n));
            Transition(outA, outB, true);
            Transition(stopA, outB, true);
            Transition(outB, normal, true);
        }
    }

    static void AddSwapSleepLayer(Transform root, AnimatorController controller, string folder, EchoClone[] clones)
    {
        var layer = AddLayer(controller, "OCEcho Swap Rest");
        AnimationClip Clip(string name, bool on, float length)
        {
            var clip = NewClip("Swap_" + name);
            SetAwake(root, clip, Live.Anchor.transform, on, length);
            return SaveClip(folder, clip);
        }
        var asleep = State(layer, "Asleep", Clip("Asleep", false, PrimeSeconds));
        var awake = State(layer, "Awake", Clip("Awake", true, PrimeSeconds));
        var leaving = State(layer, "Leaving", Clip("Leaving", true, SwapRestSeconds));
        layer.defaultState = asleep;
        var values = Swappable(clones).SelectMany(c => new[] { c.Param("Rec"), c.Param("Play") }).ToArray();
        foreach (var from in new[] { asleep, leaving })
        {
            foreach (string value in values) Transition(from, awake, false, (value, true));
            TransitionInt(from, awake, (Swap, AnimatorConditionMode.NotEqual, 0f));
        }
        TransitionInt(awake, leaving, values.Select(v => (v, AnimatorConditionMode.IfNot, 0f)).Append((Swap, AnimatorConditionMode.Equals, 0f)).ToArray());
        Transition(leaving, asleep, true);
    }

    internal static string MirrorSwap(GameObject avatar)
    {
        Configure(ConfigFor(avatar));
        if (!Cfg.Swap && !Cfg.Vanish) return null;
        var root = avatar.transform;
        var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
        var fx = descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
        if (!fx) throw Failed("compiled FX controller is missing");
        string fxPath = AssetDatabase.GetAssetPath(fx);
        if (!IsTemp(fxPath)) throw Failed("FX controller is a project asset (" + fxPath + "), refusing to edit it");
        string folder = System.IO.Path.GetDirectoryName(fxPath).Replace('\\', '/');
        var anchors = PuppetIds.Select(id => FindAnchor(root, id)).ToArray();
        if (anchors.Any(a => !a)) throw Failed("an Echo anchor is missing");
        bool InEcho(Transform t) => anchors.Any(a => t.IsChildOf(a)) || t.GetComponentsInParent<Transform>(true).Any(p => p.name.StartsWith(HudGatePrefix, StringComparison.Ordinal));
        var livePuppet = Cfg.Swap ? FindAnchor(root, LiveId).Find(Prefix(LiveId) + "PuppetAnchor/Puppet") : null;

        var driven = new HashSet<(string, Type, string)>();
        var drivenBySwap = new HashSet<(string, Type, string)>();
        foreach (var layer in fx.layers)
            foreach (var clip in ClipsOf(layer.stateMachine))
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    driven.Add((b.path, b.type, b.propertyName));
                    if (layer.name.EndsWith("OCEcho Swap", StringComparison.Ordinal)) drivenBySwap.Add((b.path, b.type, b.propertyName));
                }
        if (Cfg.Swap && drivenBySwap.Count == 0) throw Failed("the OCEcho Swap layer is missing from the compiled FX");

        var entries = new List<(string path, Type type, string prop, float? swapped, float? normal, float scene)>();
        void Add(Transform t, Type type, string prop, float swappedValue, float normalValue, bool restoreSwapped)
        {
            string path = PathOf(root, t);
            bool other = driven.Contains((path, type, prop));
            entries.Add((path, type, prop, restoreSwapped && other ? (float?)null : swappedValue, !restoreSwapped && other ? (float?)null : normalValue, normalValue));
        }
        int hiddenRenderers = 0, wearerBakes = 0, liveBakes = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (InEcho(r.transform) || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
            if (!r.enabled && !driven.Contains((PathOf(root, r.transform), r.GetType(), "m_Enabled"))) continue;
            Add(r.transform, r.GetType(), "m_Enabled", 0f, r.enabled ? 1f : 0f, false);
            hiddenRenderers++;
        }
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!IsSpsBake(t)) continue;
            if (!InEcho(t)) { Add(t, typeof(GameObject), "m_IsActive", 0f, t.gameObject.activeSelf ? 1f : 0f, false); wearerBakes++; }
            else if (livePuppet && t.IsChildOf(livePuppet))
            {
                var wearer = root.Find(PathOf(livePuppet, t));
                Add(t, typeof(GameObject), "m_IsActive", wearer && wearer.gameObject.activeSelf ? 1f : 0f, 0f, true);
                liveBakes++;
            }
        }
        if (livePuppet)
            foreach (var skin in livePuppet.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(x => !drivenBySwap.Contains((PathOf(root, x.transform), typeof(SkinnedMeshRenderer), "m_Enabled"))))
            {
                var wearer = root.Find(PathOf(livePuppet, skin.transform));
                var wearerSkin = wearer ? wearer.GetComponent<SkinnedMeshRenderer>() : null;
                if (wearerSkin) Add(skin.transform, typeof(SkinnedMeshRenderer), "m_Enabled", wearerSkin.enabled || liveVersions.Contains(skin) ? 1f : 0f, 0f, true);
            }

        var machine = AddFaceLayer(fx, "OCEcho Swap Body");
        AnimationClip Make(string name, bool swapped)
        {
            var clip = new AnimationClip { name = "EchoSwapBody_" + name, frameRate = FrameRate };
            foreach (var e in entries)
            {
                float? v = swapped ? e.swapped : e.normal;
                if (v.HasValue)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(e.path, e.type, e.prop), AnimationCurve.Constant(0f, PrimeSeconds, v.Value));
            }
            return SaveTemp(folder, clip);
        }
        var shown = machine.AddState("Shown"); shown.writeDefaultValues = false; shown.motion = Make("Shown", false);
        machine.defaultState = shown;
        var hiddenClip = Make("Hidden", true);
        var restoreClip = new AnimationClip { name = "EchoSwapBody_Restore", frameRate = FrameRate };
        foreach (var e in entries.Where(e => e.swapped.HasValue))
            AnimationUtility.SetEditorCurve(restoreClip, EditorCurveBinding.FloatCurve(e.path, e.type, e.prop), AnimationCurve.Constant(0f, PrimeSeconds, e.normal ?? e.scene));
        var restore = machine.AddState("Restore"); restore.writeDefaultValues = false; restore.motion = SaveTemp(folder, restoreClip);
        var settle = restore.AddTransition(shown); settle.hasExitTime = true; settle.exitTime = 1f; settle.hasFixedDuration = true; settle.duration = 0f;
        foreach (string id in Cfg.Ids.Where((_, i) => CanSwap(i)))
        {
            int n = Array.IndexOf(Cfg.Ids, id) + 1;
            string Resolve(string name)
            {
                if (fx.parameters.Any(x => x.name == name)) return name;
                var renamed = fx.parameters.Where(x => x.name.EndsWith("_" + name, StringComparison.Ordinal)).ToArray();
                if (renamed.Length != 1)
                    throw Failed($"swap parameter {name}: {renamed.Length} compiled matches ["
                        + string.Join(", ", fx.parameters.Where(x => x.name.Contains(id)).Select(x => x.name)) + "]");
                return renamed[0].name;
            }
            string play = Resolve("OCEcho/" + id + "Play"), latch = Resolve("OCEcho/" + id + "Captured");
            var hidden = machine.AddState("Hidden" + id); hidden.writeDefaultValues = false; hidden.motion = hiddenClip;
            var t = shown.AddTransition(hidden); t.hasExitTime = false; t.duration = 0f;
            t.AddCondition(AnimatorConditionMode.Equals, n, Swap); t.AddCondition(AnimatorConditionMode.If, 0f, play); t.AddCondition(AnimatorConditionMode.If, 0f, latch);
            if (Cfg.CanHide) NotWhileHidden(shown, id);
            foreach (var (mode, threshold, param) in new[] { (AnimatorConditionMode.NotEqual, (float)n, Swap), (AnimatorConditionMode.IfNot, 0f, play), (AnimatorConditionMode.IfNot, 0f, latch) })
            {
                var back = hidden.AddTransition(restore); back.hasExitTime = false; back.duration = 0f;
                back.AddCondition(mode, threshold, param);
            }
        }
        if (Cfg.Vanish)
        {
            var gone = new AnimationClip { name = "EchoSwapBody_Vanish", frameRate = FrameRate };
            string livePath = livePuppet ? PathOf(root, livePuppet) + "/" : null;
            foreach (var e in entries)
            {
                float? v = livePath != null && e.path.StartsWith(livePath, StringComparison.Ordinal) ? e.normal : e.swapped;
                if (v.HasValue) AnimationUtility.SetEditorCurve(gone, EditorCurveBinding.FloatCurve(e.path, e.type, e.prop), AnimationCurve.Constant(0f, PrimeSeconds, v.Value));
            }
            AddVanishStates(fx, machine, shown, restore, SaveTemp(folder, gone));
        }
        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();
        int leftSwapped = entries.Count(e => !e.swapped.HasValue), leftNormal = entries.Count(e => !e.normal.HasValue);
        return $"[OCEchoSwap] {Cfg.Label}: hides {hiddenRenderers} wearer renderers + {wearerBakes} wearer SPS bakes while swapped;"
            + $" live body SPS {liveBakes} bakes on only while swapped; {entries.Count} curves, {leftNormal} left to other layers when"
            + $" not swapped, {leftSwapped} left to the wearer's toggles while swapped";
    }

    static IEnumerable<AnimationClip> ClipsOf(AnimatorStateMachine machine)
    {
        foreach (var child in machine.states)
            foreach (var clip in ClipsOf(child.state.motion)) yield return clip;
        foreach (var sub in machine.stateMachines)
            foreach (var clip in ClipsOf(sub.stateMachine)) yield return clip;
    }

    static IEnumerable<AnimationClip> ClipsOf(Motion motion)
    {
        if (motion is AnimationClip clip) yield return clip;
        else if (motion is BlendTree tree)
            foreach (var child in tree.children)
                foreach (var c in ClipsOf(child.motion)) yield return c;
    }
}

public static partial class OCEcho
{
    internal const string TricksPage = "Tricks";
    static int EasyTopCount(IEnumerable<int> clones) => clones.Sum(i => CanSwap(i) ? 2 : 1) + 1;
    internal static bool TricksOnTop => Cfg.Tricks && EasyTopCount(Enumerable.Range(0, Cfg.Ids.Length)) < 8;

    internal static int TrickBits(EchoConfig cfg) => (cfg.Speeds ? 2 : 0) + (cfg.Vanish ? 1 : 0) + (cfg.Hop ? 1 : 0);

    static VRCExpressionParameters.Parameter TrickParam(string name, VRCExpressionParameters.ValueType type, bool synced) =>
        new VRCExpressionParameters.Parameter { name = name, valueType = type, networkSynced = synced, saved = false, defaultValue = 0f };

    static IEnumerable<VRCExpressionParameters.Parameter> TrickParams(EchoClone[] clones)
    {
        if (Cfg.Pocket) foreach (var c in clones) yield return TrickParam(c.Param(Away), VRCExpressionParameters.ValueType.Bool, false);
        if (Cfg.Speeds)
        {
            yield return TrickParam(SpeedMenu, VRCExpressionParameters.ValueType.Int, false);
            yield return TrickParam(SpeedA, VRCExpressionParameters.ValueType.Bool, true);
            yield return TrickParam(SpeedB, VRCExpressionParameters.ValueType.Bool, true);
        }
        if (Cfg.Vanish)
        {
            yield return TrickParam(VanishMenu, VRCExpressionParameters.ValueType.Bool, false);
            yield return TrickParam(Vanish, VRCExpressionParameters.ValueType.Bool, true);
        }
        if (Cfg.Hop)
        {
            yield return TrickParam(HopMenu, VRCExpressionParameters.ValueType.Int, false);
            yield return TrickParam(Stay, VRCExpressionParameters.ValueType.Bool, true);
        }
    }

    static void AddTricksPage(VRCExpressionsMenu submenu, VRCExpressionParameters expression, string folder, EchoClone[] clones)
    {
        VRCExpressionsMenu Page(string file)
        {
            var page = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            page.Parameters = expression;
            AssetDatabase.CreateAsset(page, folder + "/" + file + ".asset");
            return page;
        }
        VRCExpressionsMenu.Control Toggle(string name, string parameter, float value, Texture2D icon = null) => new VRCExpressionsMenu.Control
        {
            name = name, type = VRCExpressionsMenu.Control.ControlType.Toggle, value = value, icon = icon,
            parameter = new VRCExpressionsMenu.Control.Parameter { name = parameter }
        };
        void Sub(VRCExpressionsMenu on, string name, VRCExpressionsMenu page)
        {
            on.controls.Add(new VRCExpressionsMenu.Control { name = name, type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = page });
            EditorUtility.SetDirty(page);
        }
        var tricks = Page("Clones tricks");
        if (Cfg.Pocket)
        {
            var pocket = Page("Clones pocket");
            foreach (var c in clones)
                pocket.controls.Add(Toggle("Pocket " + c.Id, c.Param(Away), 1f, DigitIcon(folder, "Pocket" + c.Id,
                    (c.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), new Color(0.45f, 0.45f, 0.5f))));
            Sub(tricks, "Pocket", pocket);
        }
        if (Cfg.Hop)
        {
            tricks.controls.Add(Toggle("Hop", HopMenu, HopOn));
            tricks.controls.Add(Toggle("Reveal", HopMenu, HopReveal));
        }
        if (Cfg.Vanish) tricks.controls.Add(Toggle("Vanish", VanishMenu, 1f));
        if (Cfg.Speeds)
        {
            var speed = Page("Clones speed");
            for (int i = 1; i < Speeds.Length; i++) speed.controls.Add(Toggle(Speeds[i].name, SpeedMenu, i));
            Sub(tricks, "Speed", speed);
        }
        Sub(submenu, TricksPage, tricks);
    }

    internal const string SpeedMenu = "OCEcho/SpeedMenu", SpeedA = "OCEcho/SpeedA", SpeedB = "OCEcho/SpeedB", SpeedNow = "OCEcho/SpeedNow";
    internal static readonly (string name, float speed)[] Speeds = { ("Normal", 1f), ("Freeze", 0f), ("Half speed", 0.5f), ("Backwards", -1f) };

    static void AddSpeedLayers(AnimatorController controller)
    {
        controller.AddParameter(new AnimatorControllerParameter { name = SpeedMenu, type = AnimatorControllerParameterType.Int });
        controller.AddParameter(SpeedA, AnimatorControllerParameterType.Bool);
        controller.AddParameter(SpeedB, AnimatorControllerParameterType.Bool);
        controller.AddParameter(new AnimatorControllerParameter { name = SpeedNow, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
        var menu = AddLayer(controller, "OCEcho Speed Menu");
        var choices = Speeds.Select(s => State(menu, s.name, null)).ToArray();
        menu.defaultState = choices[0];
        for (int i = 0; i < choices.Length; i++) Drive(choices[i], true, (SpeedA, (i & 1) != 0), (SpeedB, (i & 2) != 0));
        foreach (var from in choices)
            for (int i = 0; i < choices.Length; i++)
                if (from != choices[i]) TransitionInt(from, choices[i], (SpeedMenu, AnimatorConditionMode.Equals, i));
        var layer = AddLayer(controller, "OCEcho Speed");
        var speeds = Speeds.Select(s => State(layer, s.name, null)).ToArray();
        layer.defaultState = speeds[0];
        for (int i = 0; i < speeds.Length; i++)
        {
            var driver = speeds[i].AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            driver.localOnly = false;
            driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
                { new VRC_AvatarParameterDriver.Parameter { name = SpeedNow, value = Speeds[i].speed, type = VRC_AvatarParameterDriver.ChangeType.Set } };
        }
        foreach (var from in speeds)
            for (int i = 0; i < speeds.Length; i++)
                if (from != speeds[i]) Transition(from, speeds[i], false, (SpeedA, (i & 1) != 0), (SpeedB, (i & 2) != 0));
    }

    internal const string VanishMenu = "OCEcho/VanishMenu", Vanish = "OCEcho/Vanish";
    internal const float VanishSeconds = 8f;

    static void AddVanishLayer(Transform root, AnimatorController controller, string folder, EchoClone[] clones)
    {
        controller.AddParameter(VanishMenu, AnimatorControllerParameterType.Bool);
        controller.AddParameter(Vanish, AnimatorControllerParameterType.Bool);
        var layer = AddLayer(controller, "OCEcho Vanish");
        var off = State(layer, "Off", null);
        var on = State(layer, "On", Wait(root, clones[0], folder, "Vanish_On", VanishSeconds));
        var end = State(layer, "End", Wait(root, clones[0], folder, "Vanish_End", PrimeSeconds));
        layer.defaultState = off;
        Drive(off, true, (Vanish, false));
        Drive(on, true, (Vanish, true));
        Drive(end, true, (Vanish, false), (VanishMenu, false));
        foreach (var c in clones)
        {
            var ask = new List<(string, AnimatorConditionMode, float)> { (Local, AnimatorConditionMode.If, 0f), (VanishMenu, AnimatorConditionMode.If, 0f),
                (c.Param("Play"), AnimatorConditionMode.If, 0f), (c.Param("Captured"), AnimatorConditionMode.If, 0f), (c.Param("Rec"), AnimatorConditionMode.IfNot, 0f) };
            if (Cfg.Swap) ask.Add((SwapMenu, AnimatorConditionMode.Equals, 0f));
            TransitionInt(off, on, ask.ToArray());
        }
        Transition(off, end, false, (Local, true), (VanishMenu, true));
        Transition(on, end, false, (VanishMenu, false));
        if (Cfg.Swap) TransitionInt(on, end, (SwapMenu, AnimatorConditionMode.NotEqual, 0f));
        Transition(on, end, true);
        Transition(end, off, true);
    }

    static void AddVanishStates(AnimatorController fx, AnimatorStateMachine machine, AnimatorState shown, AnimatorState restore, AnimationClip gone)
    {
        foreach (string id in Cfg.Ids)
        {
            string play = "OCEcho/" + id + "Play", rec = "OCEcho/" + id + "Rec", latch = CompiledName(fx, "OCEcho/" + id + "Captured", id);
            var state = machine.AddState("Vanish" + id); state.writeDefaultValues = false; state.motion = gone;
            var needs = new List<(string, AnimatorConditionMode on, AnimatorConditionMode off)> { (Vanish, AnimatorConditionMode.If, AnimatorConditionMode.IfNot),
                (play, AnimatorConditionMode.If, AnimatorConditionMode.IfNot), (latch, AnimatorConditionMode.If, AnimatorConditionMode.IfNot),
                (rec, AnimatorConditionMode.IfNot, AnimatorConditionMode.If) };
            if (Cfg.Swap) needs.Add((Swap, AnimatorConditionMode.Equals, AnimatorConditionMode.NotEqual));
            var go = shown.AddTransition(state); go.hasExitTime = false; go.duration = 0f;
            foreach (var (name, on, _) in needs) go.AddCondition(on, 0f, name);
            foreach (var (name, _, off) in needs)
            {
                var back = state.AddTransition(restore); back.hasExitTime = false; back.duration = 0f;
                back.AddCondition(off, 0f, name);
            }
        }
    }

    static string CompiledName(AnimatorController fx, string name, string id)
    {
        if (fx.parameters.Any(x => x.name == name)) return name;
        var renamed = fx.parameters.Where(x => x.name.EndsWith("_" + name, StringComparison.Ordinal)).ToArray();
        if (renamed.Length != 1)
            throw Failed($"parameter {name}: {renamed.Length} compiled matches [" + string.Join(", ", fx.parameters.Where(x => x.name.Contains(id)).Select(x => x.name)) + "]");
        return renamed[0].name;
    }

    internal const string Away = "Away";

    static AnimationClip Wait(Transform root, EchoClone clone, string folder, string name, float seconds, AnimationClip with = null)
    {
        var clip = NewClip(name);
        if (with) foreach (var b in AnimationUtility.GetCurveBindings(with)) AnimationUtility.SetEditorCurve(clip, b, AnimationUtility.GetEditorCurve(with, b));
        SetActive(root, clip, clone.PuppetAnchor, true, seconds);
        return SaveClip(folder, clip);
    }

    static void AddHiding(Transform root, EchoClone clone, string folder, AnimatorStateMachine command, AnimatorState idle, AnimatorState playing,
        AnimatorStateMachine view, AnimatorState captured, AnimatorState[] replays, AnimatorState clear, AnimationClip hudOff)
    {
        string menu = clone.Param("Menu"), rec = clone.Param("Rec"), play = clone.Param("Play"), latch = clone.Param("Captured"), away = clone.Param(Away);
        var going = State(command, "Pocketing", Wait(root, clone, folder, clone.Id + "_Pocketing", SyncSeconds, hudOff));
        var kept = State(command, "Pocketed", hudOff);
        Drive(going, true, (rec, true), (play, true));
        if (Cfg.Pocket) Drive(idle, true, (away, false));
        float n = clone.Index + 1;
        var ask = new List<(string, AnimatorConditionMode, float)> { (Local, AnimatorConditionMode.If, 0f), (menu, AnimatorConditionMode.If, 0f) };
        string hide = clone.Param(Hide);
        var reasons = (Cfg.Pocket ? new[] { away } : new string[0]).Concat(Cfg.Hop ? new[] { hide } : new string[0]).ToArray();
        if (CanSwap(clone.Index)) ask.AddRange(new[] { (Swap, AnimatorConditionMode.NotEqual, n), (SwapMenu, AnimatorConditionMode.NotEqual, n) });
        foreach (string reason in reasons) TransitionInt(playing, going, ask.Append((reason, AnimatorConditionMode.If, 0f)).ToArray());
        Transition(going, kept, true);
        Transition(kept, playing, false, new[] { (Local, true), (menu, true) }.Concat(reasons.Select(r => (r, false))).ToArray());
        if (CanSwap(clone.Index))
        {
            var refuse = State(command, "NoSwap", Wait(root, clone, folder, clone.Id + "_NoSwap", PrimeSeconds, hudOff));
            SetInts(refuse, 0f, Swap, SwapMenu);
            TransitionInt(kept, refuse, (SwapMenu, AnimatorConditionMode.Equals, n));
            Transition(refuse, kept, true);
            Transition(refuse, idle, false, (menu, false));
        }
        foreach (var state in new[] { going, kept })
        {
            Transition(state, idle, false, (menu, false));
            Transition(state, idle, false, (Local, false));
        }

        foreach (var t in captured.transitions.Where(t => replays.Contains(t.destinationState))) t.AddCondition(AnimatorConditionMode.IfNot, 0f, rec);
        var pocket = State(view, "Pocket", SaveClip(folder, ViewClip(root, clone, "Pocket", false, false)));
        var here = Cfg.Hop ? State(view, "HiddenHere", SaveClip(folder, ViewClip(root, clone, "HiddenHere", true, false))) : null;
        foreach (var from in replays.Append(captured))
        {
            if (here) Transition(from, here, false, (rec, true), (play, true), (latch, true), (Stay, true));
            Transition(from, pocket, false, here ? new[] { (rec, true), (play, true), (latch, true), (Stay, false) } : new[] { (rec, true), (play, true), (latch, true) });
        }
        foreach (var hidden in new[] { pocket, here }.Where(x => x))
        {
            foreach (var replay in replays)
                if (replays.Length == 1) Transition(hidden, replay, false, (rec, false), (play, true));
                else Transition(hidden, replay, false, (rec, false), (play, true), (Smooth, replay == replays[1]));
            Transition(hidden, clear, false, (Local, true), (menu, false));
            Transition(hidden, clear, false, (play, false));
        }
    }

    internal const string HopMenu = "OCEcho/HopMenu", Stay = "OCEcho/Stay", Hide = "Hide", HopPick = "OCEcho/HopPick", HopLast = "OCEcho/HopLast";
    internal const int HopOn = 1, HopReveal = 2;
    internal const float HopSeconds = 4f, RevealStep = 0.6f;

    static void AddHopLayer(Transform root, AnimatorController controller, string folder, EchoClone[] clones)
    {
        foreach (string name in new[] { HopMenu, HopPick, HopLast }) controller.AddParameter(new AnimatorControllerParameter { name = name, type = AnimatorControllerParameterType.Int });
        controller.AddParameter(Stay, AnimatorControllerParameterType.Bool);
        foreach (var c in clones) controller.AddParameter(c.Param(Hide), AnimatorControllerParameterType.Bool);
        var layer = AddLayer(controller, "OCEcho Hop");
        AnimatorState Timed(string name, float seconds) => State(layer, name, Wait(root, clones[0], folder, "Hop_" + name, seconds));
        (string, bool)[] HideAll(Func<EchoClone, bool> hide) => clones.Select(c => (c.Param(Hide), hide(c))).ToArray();
        void Leave(AnimatorState from, AnimatorState to)
        {
            TransitionInt(from, to, (HopMenu, AnimatorConditionMode.Equals, 0f));
            if (Cfg.Swap) TransitionInt(from, to, (SwapMenu, AnimatorConditionMode.NotEqual, 0f));
            if (Cfg.Vanish) TransitionInt(from, to, (VanishMenu, AnimatorConditionMode.If, 0f));
        }

        var off = State(layer, "Off", null);
        layer.defaultState = off;
        Drive(off, true, HideAll(_ => false).Append((Stay, false)).ToArray());
        var begin = Timed("Begin", SyncSeconds);
        Drive(begin, true, (Stay, true));
        SetInts(begin, 0f, HopLast);
        TransitionInt(off, begin, (Local, AnimatorConditionMode.If, 0f), (HopMenu, AnimatorConditionMode.NotEqual, 0f));
        var end = Timed("End", 2.5f);
        Drive(end, true, HideAll(_ => false));
        SetInts(end, 0f, HopMenu);
        Leave(begin, end);
        Transition(end, off, true);

        var picks = new[] { Timed("PickA", PrimeSeconds), Timed("PickB", PrimeSeconds) };
        foreach (var pick in picks)
        {
            var driver = pick.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            driver.localOnly = true;
            driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
                { new VRC_AvatarParameterDriver.Parameter { name = HopPick, type = VRC_AvatarParameterDriver.ChangeType.Random, valueMin = 1f, valueMax = clones.Length } };
            Leave(pick, end);
        }
        foreach (var c in clones)
        {
            float n = c.Index + 1;
            var show = Timed("Show" + c.Id, HopSeconds);
            Drive(show, true, HideAll(x => x != c));
            SetInts(show, n, HopLast);
            foreach (var pick in picks)
            {
                var ok = new List<(string, AnimatorConditionMode, float)> { (HopPick, AnimatorConditionMode.Equals, n), (HopLast, AnimatorConditionMode.NotEqual, n), (c.Param("Play"), AnimatorConditionMode.If, 0f) };
                if (Cfg.Pocket) ok.Add((c.Param(Away), AnimatorConditionMode.IfNot, 0f));
                TransitionInt(pick, show, ok.ToArray());
            }
            Leave(show, end);
            Transition(show, picks[0], true);
        }
        Transition(picks[0], picks[1], true);
        Transition(picks[1], picks[0], true);

        var hideAll = Timed("RevealStart", 2f);
        Drive(hideAll, true, HideAll(_ => true));
        Leave(hideAll, end);
        var last = hideAll;
        foreach (var c in clones)
        {
            var step = Timed("Reveal" + c.Id, RevealStep);
            Drive(step, true, (c.Param(Hide), false));
            Leave(step, end);
            Transition(last, step, true);
            last = step;
        }
        Transition(last, end, true);

        var reveal = begin.AddTransition(hideAll);
        reveal.hasExitTime = true; reveal.exitTime = 1f; reveal.hasFixedDuration = true; reveal.duration = 0f;
        reveal.AddCondition(AnimatorConditionMode.Equals, HopReveal, HopMenu);
        Transition(begin, picks[0], true);
    }

    static void NotWhileHidden(AnimatorState from, string id) => from.transitions.Last().AddCondition(AnimatorConditionMode.IfNot, 0f, "OCEcho/" + id + "Rec");

    internal static void ValidateTricks(AnimatorController fx, VRCExpressionParameters.Parameter[] parameters, VRCExpressionsMenu[] pages)
    {
        var page = pages.SelectMany(p => p.controls).Where(c => c.name == TricksPage && c.subMenu).Select(c => c.subMenu).ToArray();
        if (page.Length != 1) throw Failed("missing compiled Tricks page: open Tools > Echo Easy and press Update clones");
        bool Has(string name, VRCExpressionParameters.ValueType type, bool synced) => parameters.Any(p => p.name == name && p.valueType == type && p.networkSynced == synced && p.defaultValue == 0f)
            && fx.parameters.Any(p => p.name == name);
        VRCExpressionsMenu Sub(string name) => page[0].controls.Where(c => c.name == name && c.subMenu).Select(c => c.subMenu).FirstOrDefault();
        AnimatorState[] StatesIn(string layer) => fx.layers.Where(l => l.name.EndsWith(layer, StringComparison.Ordinal)).SelectMany(l => l.stateMachine.states).Select(s => s.state).ToArray();
        if (Cfg.Pocket)
        {
            var pocket = Sub("Pocket");
            if (!pocket || pocket.controls.Count != Cfg.Ids.Length || Cfg.Ids.Any(id => !Has("OCEcho/" + id + Away, VRCExpressionParameters.ValueType.Bool, false)
                || !pocket.controls.Any(c => c.parameter?.name == "OCEcho/" + id + Away)))
                throw Failed("missing compiled Pocket page or a Pocket button");
        }
        if (Cfg.Speeds)
        {
            var speed = Sub("Speed");
            if (!speed || speed.controls.Count != Speeds.Length - 1 || !Has(SpeedMenu, VRCExpressionParameters.ValueType.Int, false)
                || !Has(SpeedA, VRCExpressionParameters.ValueType.Bool, true) || !Has(SpeedB, VRCExpressionParameters.ValueType.Bool, true))
                throw Failed("missing compiled Speed page or its values");
            var written = StatesIn("OCEcho Speed").SelectMany(s => s.behaviours.OfType<VRCAvatarParameterDriver>()).SelectMany(d => d.parameters).Select(p => p.name).Distinct().ToArray();
            foreach (string id in Cfg.Ids.Where(id => !IsStill(id)))
                foreach (var s in StatesIn("OCEcho " + id + " Capture").Where(s => s.name == "Play" || s.name == "PlaySmooth"))
                    if (written.Length != 1 || !s.speedParameterActive || s.speedParameter != written[0]
                        || !fx.parameters.Any(p => p.name == written[0] && p.type == AnimatorControllerParameterType.Float && p.defaultFloat == 1f))
                        throw Failed($"clone {id} does not follow the speed buttons ({s.name} reads '{s.speedParameter}', written: {string.Join(", ", written)})");
        }
        if (Cfg.Hop && (page[0].controls.Count(c => c.parameter?.name == HopMenu) != 2 || !Has(HopMenu, VRCExpressionParameters.ValueType.Int, false)
            || !Has(Stay, VRCExpressionParameters.ValueType.Bool, true) || StatesIn("OCEcho Hop").Count(s => s.name.StartsWith("Show", StringComparison.Ordinal)) != Cfg.Ids.Length
            || Cfg.Ids.Any(id => !StatesIn("OCEcho " + id + " Capture").Any(s => s.name == "HiddenHere"))))
            throw Failed("missing compiled Hop buttons, values or layers");
        if (Cfg.Vanish)
        {
            if (!page[0].controls.Any(c => c.parameter?.name == VanishMenu) || !Has(VanishMenu, VRCExpressionParameters.ValueType.Bool, false) || !Has(Vanish, VRCExpressionParameters.ValueType.Bool, true))
                throw Failed("missing compiled Vanish button or its values");
            if (StatesIn("OCEcho Swap Body").Count(s => s.name.StartsWith("Vanish", StringComparison.Ordinal)) != Cfg.Ids.Length || !StatesIn("OCEcho Vanish").Any(s => s.name == "On"))
                throw Failed("missing compiled Vanish layers");
        }
        if (Cfg.CanHide)
            foreach (string id in Cfg.Ids)
                if (!StatesIn("OCEcho " + id + " Capture").Any(s => s.name == "Pocket") || !StatesIn("OCEcho " + id + " Wearer").Any(s => s.name == "Pocketed"))
                    throw Failed("clone " + id + " cannot be hidden: its animator states are missing");
    }
}
