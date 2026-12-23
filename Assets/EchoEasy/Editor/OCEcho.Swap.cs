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

    internal static string MirrorSwap(GameObject avatar)
    {
        Configure(ConfigFor(avatar));
        if (!Cfg.Swap) return null;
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
        var livePuppet = FindAnchor(root, LiveId).Find(Prefix(LiveId) + "PuppetAnchor/Puppet");

        var driven = new HashSet<(string, Type, string)>();
        var drivenBySwap = new HashSet<(string, Type, string)>();
        foreach (var layer in fx.layers)
            foreach (var clip in ClipsOf(layer.stateMachine))
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    driven.Add((b.path, b.type, b.propertyName));
                    if (layer.name.EndsWith("OCEcho Swap", StringComparison.Ordinal)) drivenBySwap.Add((b.path, b.type, b.propertyName));
                }
        if (drivenBySwap.Count == 0) throw Failed("the OCEcho Swap layer is missing from the compiled FX");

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
            foreach (var (mode, threshold, param) in new[] { (AnimatorConditionMode.NotEqual, (float)n, Swap), (AnimatorConditionMode.IfNot, 0f, play), (AnimatorConditionMode.IfNot, 0f, latch) })
            {
                var back = hidden.AddTransition(restore); back.hasExitTime = false; back.duration = 0f;
                back.AddCondition(mode, threshold, param);
            }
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
