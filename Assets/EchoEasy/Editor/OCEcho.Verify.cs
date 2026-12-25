using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.SDKBase.Editor.BuildPipeline;

public static partial class OCEcho
{
    internal static void WriteEvidence(string path, string text)
    {
        BackupIfPresent(path);
        File.WriteAllText(path, text);
    }

    internal static void BackupIfPresent(string path)
    {
        if (File.Exists(path))
        {
            string backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            string copy = backup;
            for (int version = 2; File.Exists(copy); version++) copy = backup + "-" + version;
            File.Copy(path, copy);
        }
    }

    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    static void VerifyPuppet(Transform puppet, int skinCount, int physBoneCount)
    {
        var skins = puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var physics = puppet.GetComponentsInChildren<VRCPhysBone>(true);
        if (skins.Length != skinCount || physics.Length != physBoneCount)
            throw Failed("puppet render or physics component count differs from the source selection");
        foreach (var skin in skins)
        {
            if (!skin.sharedMesh || (skin.rootBone && !skin.rootBone.IsChildOf(puppet))
                || skin.bones.Any(b => b && !b.IsChildOf(puppet)))
                throw Failed("mesh skin references leave the puppet: " + skin.name);
        }
        foreach (var chain in physics)
        {
            if ((chain.rootTransform && !chain.rootTransform.IsChildOf(puppet)) ||
                (chain.ignoreTransforms != null && chain.ignoreTransforms.Any(t => !t || !t.IsChildOf(puppet))) ||
                (chain.colliders != null && chain.colliders.Count != 0) || !string.IsNullOrEmpty(chain.parameter))
                throw Failed("puppet PhysBone references or parameter were not isolated: " + chain.name);
        }
    }

    static void VerifyRecordClip(Transform root, EchoClone clone, AnimationClip clip)
    {
        if (Cfg.Kind == EchoKind.Still)
        {
            foreach (var capture in clone.Capture.Cast<VRCConstraintBase>().Concat(clone.Snapshot))
            {
                var binding = Property(root, capture, nameof(VRCConstraintBase.IsActive));
                if (!HoldsValue(AnimationUtility.GetEditorCurve(clip, binding), 1f))
                    throw Failed("a still clone must copy the wearer during the whole record clip: " + binding.path);
            }
            return;
        }
        for (int slot = 0; slot < Slots; slot++)
        for (int bone = 0; bone < clone.Capture.GetLength(1); bone++)
        {
            var (start, stop) = CaptureWindow(slot);
            var binding = Property(root, clone.Capture[slot, bone], nameof(VRCConstraintBase.IsActive));
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            if (curve == null || curve.keys.Zip(curve.keys.Skip(1), (a, b) => a.time < b.time).Any(ok => !ok)
                || curve.Evaluate(start) != 1f || curve.Evaluate(stop - 0.001f) != 1f
                || (start > 0f && curve.Evaluate(start - 0.001f) != 0f) || curve.Evaluate(stop) != 0f
                || curve.Evaluate(TakeSeconds) != 0f || curve.Evaluate(TakeSeconds + PrimeSeconds) != 0f)
                throw Failed("capture window or tail is invalid on " + binding.path);
        }
        var (from, first) = CaptureWindow(0);
        foreach (var held in clone.Snapshot)
        {
            var binding = Property(root, held, nameof(VRCConstraintBase.IsActive));
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            if (curve == null || curve.Evaluate(from) != 1f || curve.Evaluate(first - 0.001f) != 1f || curve.Evaluate(first) != 0f
                || curve.Evaluate(TakeSeconds) != 0f)
                throw Failed("hand snapshot window is invalid on " + binding.path);
        }
    }

    static void VerifyPlayClip(Transform root, EchoClone clone, AnimationClip clip, StringBuilder report)
    {
        if (!clip.isLooping || Mathf.Abs(clip.length - PlaySeconds) > 0.0001f)
            throw Failed("play clip must loop at " + PlaySeconds + " seconds");
        foreach (var target in clone.Relay.Cast<VRCConstraintBase>().Concat(clone.Output))
        {
            int sources = target.Sources.Count;
            string path = PathOf(root, target.transform);
            if (sources < 1 || sources > 16 || root.Find(path) != target.transform)
                throw Failed("invalid playback source count or ambiguous animation path " + path);
            var curves = Enumerable.Range(0, sources)
                .Select(i => AnimationUtility.GetEditorCurve(clip, Property(root, target, WeightName(i)))).ToArray();
            foreach (var curve in curves)
            {
                if (curve == null) throw Failed("missing weight curve for " + path);
                var keys = curve.keys;
                for (int i = 0; i < keys.Length; i++)
                {
                    var key = keys[i];
                    if (!Finite(key.time) || !Finite(key.value) || !Finite(key.inTangent) || !Finite(key.outTangent)
                        || key.value < 0f || key.value > 1f || (i > 0 && key.time <= keys[i - 1].time))
                        throw Failed("invalid weight key at " + path);
                }
            }
            foreach (float time in curves.SelectMany(c => c.keys).Select(k => k.time).Distinct())
            {
                float sum = curves.Sum(c => c.Evaluate(time));
                if (!Finite(sum) || Mathf.Abs(sum - 1f) > 0.0002f)
                    throw Failed($"weights sum to {sum} on {path} at {time}");
            }
        }
        if (AnimationUtility.GetCurveBindings(clip).Any(b => b.path.Contains(Prefix(clone.Id) + "Slots/")))
            throw Failed("play clip writes capture slots");
        report.AppendLine($"OCECHO_CURVES {clone.Id} record=verified play=finite/increasing/normalized/sourced");
    }

    internal const string PortalsTag = "[OCEchoPortals]";
    internal const string LimitTag = "[OCEchoLimit]";
    static string portalAdvice;
    static string WithPortalAdvice(string reason) => portalAdvice == null ? reason : reason + ". " + portalAdvice;
    internal static string ValidateCompiled(GameObject root)
    {
        Configure(ConfigFor(root));
        portalAdvice = null;
        var cloneInPortal = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => InPortalRig(t, root.transform)
            && System.Text.RegularExpressions.Regex.IsMatch(t.name, "^Echo(Live|[0-9][0-9])_Anchor$"));
        if (cloneInPortal)
        {
            string advice = "Echo Portals 0.2.11 or older copied part of a clone into a portal (" + PathOf(root.transform, cloneInPortal)
                + "). Update Echo Portals to 0.2.12 or newer and upload again; you do not have to set anything up again";
            portalAdvice = advice;
            Debug.LogWarning(PortalsTag + " " + advice + ".");
        }
        int count = CountConstraints(root);
        if (count > ConstraintLimit) throw Failed(WithPortalAdvice($"compiled avatar has {count} constraints, limit {ConstraintLimit}"));
        int physBones = root.GetComponentsInChildren<VRCPhysBone>(true).Length, contacts = root.GetComponentsInChildren<ContactBase>(true).Length;
        if (physBones > PhysBoneCap || contacts > SdkContactCap)
            Debug.LogWarning($"{LimitTag} over VRChat's limits: {physBones} PhysBones of {PhysBoneCap}, {contacts} contacts of {SdkContactCap}. Use fewer clones, or take some off your avatar.");
        if (root.GetComponentsInChildren<VRC.Core.PipelineManager>(true).Length != 1)
            throw Failed("compiled avatar must have one pipeline manager");
        var behind = OutfitsLeftBehind(root.transform);
        if (behind.Length > 0 && (Cfg.StopOnLeftOff || !Cfg.FromTool))
            throw Failed("clone clothes would stay behind in their rest pose instead of moving with the clone" + (Cfg.FromTool ? ", and 'Stop the upload if a clone can't wear something' is on" : "")
                + ": " + string.Join(", ", behind.Take(5)));
        if (behind.Length > 0)
            Debug.LogWarning($"{OutfitCheckTag} {Cfg.Label}: {LeftOffNote} (they would stay behind in their rest pose): " + string.Join(", ", LeaveOffLeftBehind(root.transform)));
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        if (!descriptor || !descriptor.expressionParameters || !descriptor.expressionsMenu)
            throw Failed("VRCFury did not merge the Echo expressions");
        var parameters = descriptor.expressionParameters.parameters;
        int cost = descriptor.expressionParameters.CalcTotalCost();
        if (cost > VRCExpressionParameters.MAX_PARAMETER_COST)
            throw Failed($"the avatar's menu needs {cost} synced bits, VRChat allows {VRCExpressionParameters.MAX_PARAMETER_COST}. Take some synced parameters off your avatar or use fewer clones, then press Update clones");
        var menu = FindClonesPage(descriptor.expressionsMenu);
        var fx = descriptor.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX)
            .animatorController as AnimatorController;
        if (!fx) throw Failed("compiled FX controller is missing");
        var builtinCopies = BuiltinCopySources(fx);
        if (builtinCopies.Length > 0) throw Failed("Echo copies VRChat built-in parameters, which VRChat ignores as copy sources: " + string.Join(", ", builtinCopies));
        if (!Cfg.FromTool) CheckProjectBuild(root, parameters, fx);
        var pages = new[] { menu }.Concat(menu.controls.Where(c => (c.name == "More" || c.name == EasySettings) && c.subMenu).Select(c => c.subMenu)).ToArray();
        if (pages.Any(p => p.controls.Count > 8)) throw Failed("compiled Clones page exceeds eight controls");
        if (Cfg.FromTool && !Cfg.Sps && pages.SelectMany(p => p.controls).Any(c => c.name == "Clone SPS"))
            throw Failed("the clones were added with SPS, but it cannot be built for them now (the SPS pieces are gone from your avatar, or VRCFury changed): open Tools > Echo Easy and press Update clones");
        if (pages.SelectMany(p => p.controls).Any(c => c.parameter?.name == "OCEcho/StopAll"))
            throw Failed("Stop all must sit on the Clear all page, not on a Clones page");
        if (Cfg.Ids.Length > 2)
        {
            var clear = pages.SelectMany(p => p.controls).Where(c => c.name == "Clear all" && c.subMenu).Select(c => c.subMenu).ToArray();
            if (clear.Length != 1 || clear[0].controls.Count != 1 || clear[0].controls[0].parameter?.name != "OCEcho/StopAll")
                throw Failed("missing compiled Clear all page with the single Stop all button");
        }
        if (Cfg.SmoothToggle && !parameters.Any(p => p.name == Smooth && p.defaultValue == 1f && (p.networkSynced == !Cfg.LocalOnly || Compressed(parameters))))
            throw Failed("missing compiled Smooth toggle parameter (synced, default on)");
        {
            string Describe(string name) => string.Join("; ", parameters.Where(p => p.name == name)
                .Select(p => $"synced={p.networkSynced} saved={p.saved} default={p.defaultValue} type={p.valueType}"));
            bool LocalInt(string name, float value) => parameters.Any(p => p.name == name && p.defaultValue == value && !p.networkSynced
                && p.saved && p.valueType == VRCExpressionParameters.ValueType.Int);
            VRCExpressionsMenu Page(string name) => pages.SelectMany(p => p.controls)
                .Where(c => c.name == name && c.type == VRCExpressionsMenu.Control.ControlType.SubMenu && c.subMenu)
                .Select(c => c.subMenu).FirstOrDefault();
            var indicator = Page("Indicator");
            var countdown = Page("Countdown");
            bool indicatorOk = indicator && indicator.controls.Count == 3 && indicator.controls.All(c => c.parameter?.name == HudPlace)
                && new[] { HudOff, HudPalm, HudFront }.All(v => indicator.controls.Any(c => c.value == v));
            bool countdownOk = Cfg.Kind == EchoKind.Shadow || countdown && countdown.controls.Count == CountdownChoices.Length
                && countdown.controls.All(c => c.parameter?.name == Countdown)
                && CountdownChoices.All(v => countdown.controls.Any(c => c.value == v));
            var gates = fx.animationClips.SelectMany(c => AnimationUtility.GetCurveBindings(c))
                .Where(b => b.propertyName == "m_IsActive" && b.path.Substring(b.path.LastIndexOf('/') + 1).StartsWith(HudGatePrefix, StringComparison.Ordinal))
                .Select(b => b.path.Substring(b.path.LastIndexOf('/') + 1)).Distinct().ToArray();
            var wearers = fx.layers.Where(l => l.name.Contains("OCEcho ") && l.name.EndsWith(" Wearer", StringComparison.Ordinal)).ToArray();
            int readyStates = Cfg.Kind == EchoKind.Shadow ? 0 : CountdownChoices.Count(c => c > 0);
            bool wearerOk = wearers.Length == Cfg.Ids.Length && wearers.All(l =>
                l.stateMachine.states.Count(st => st.state.name.StartsWith("Ready", StringComparison.Ordinal)) == readyStates);
            if (!LocalInt(HudPlace, HudPalm) || !LocalInt(Countdown, ReadySeconds) || !indicatorOk || !countdownOk
                || !gates.Contains(FrontGateName) || gates.Length < 2 || !wearerOk)
                throw Failed($"Indicator/Countdown check: indicator param [{Describe(HudPlace)}] page ok={indicatorOk}; countdown param"
                    + $" [{Describe(Countdown)}] page ok={countdownOk}; gates [{string.Join("; ", gates)}]; wearer layers {wearers.Length}"
                    + $" ready ok={wearerOk}; Clones page controls [{string.Join(", ", pages.SelectMany(p => p.controls).Select(c => c.name))}]");
            bool chop = descriptor.GetComponentsInChildren<VRC.SDK3.Avatars.Components.VRCHeadChop>(true)
                .SelectMany(h => h.targetBones).Any(t => t.transform && t.transform.name == FrontGateName && t.scaleFactor == 1f);
            if (!chop) throw Failed("the In front HUD gate has no VRCHeadChop entry (it would be invisible in first person)");
        }
        if (Cfg.Sps)
        {
            var sps = pages.SelectMany(p => p.controls).Where(c => c.name == "Clone SPS" && c.subMenu).Select(c => c.subMenu).ToArray();
            if (sps.Length != 1 || sps[0].controls.Count != SpsSwitches.Length * Cfg.Ids.Length)
                throw Failed("the clones' SPS menu was made for other SPS pieces than your avatar has now: open Tools > Echo Easy, press Update clones and upload again"
                    + $" (missing compiled Clone SPS page with {SpsSwitches.Length} toggle(s) per clone)");
            foreach (string id in Cfg.Ids)
            foreach (string suffix in SpsSwitches)
            {
                string name = "OCEcho/" + id + suffix;
                if (!parameters.Any(p => p.name == name && (p.networkSynced || Compressed(parameters)) && p.saved && p.defaultValue == (Cfg.SpsDefaultOn ? 1f : 0f))
                    || !sps[0].controls.Any(c => c.parameter?.name == name && c.type == VRCExpressionsMenu.Control.ControlType.Toggle))
                    throw Failed("invalid compiled Clone SPS toggle " + name);
            }
        }
        if (Cfg.LocalOnly)
        {
            var rig = root.transform.Find(RigName);
            if (!rig || rig.gameObject.activeSelf) throw Failed("local-only rig must exist and start inactive");
            if (parameters.Any(p => p.name != null && p.name.StartsWith("OCEcho/", StringComparison.Ordinal) && p.networkSynced))
                throw Failed("local-only Echo carries a synced OCEcho parameter");
        }
        foreach (string id in Cfg.Ids)
        {
            string prefix = "OCEcho/" + id;
            foreach (string suffix in new[] { "Menu", "Rec", "Play" })
            {
                string name = prefix + suffix;
                var matching = parameters.Where(p => p.name == name).ToArray();
                if (matching.Length != 1 || matching[0].networkSynced != (!Cfg.LocalOnly && suffix != "Menu") || matching[0].saved
                    || matching[0].defaultValue != 0f || matching[0].valueType != VRCExpressionParameters.ValueType.Bool
                    || !fx.parameters.Any(p => p.name == name && p.type == AnimatorControllerParameterType.Bool && !p.defaultBool))
                    throw Failed("invalid compiled Echo Bool " + name);
            }
            if (!pages.SelectMany(p => p.controls).Any(c => c.name == (Cfg.EasyMenu ? PlaceLabel : "Clone ") + id && c.icon && c.value == 1f
                && c.type == VRCExpressionsMenu.Control.ControlType.Toggle && c.parameter?.name == prefix + "Menu"))
                throw Failed("missing compiled Clone " + id + " toggle/icon");
            ForClone(id, () => ValidateCompiledClips(root.transform, fx, id));
            ValidateMotion(root.transform, fx, id);
            ValidateBubble(root.transform, fx, id);
        }
        if (Cfg.EasyMenu)
        {
            var expected = Cfg.Ids.SelectMany((id, i) => CanSwap(i) ? new[] { PlaceLabel + id, "Swap " + id } : new[] { PlaceLabel + id })
                .Concat(TricksOnTop ? new[] { TricksPage } : new string[0]).Concat(new[] { EasySettings });
            if (!menu.controls.Select(c => c.name).SequenceEqual(expected))
                throw Failed("Easy top page is [" + string.Join(", ", menu.controls.Select(c => c.name)) + "], expected [" + string.Join(", ", expected) + "]");
        }
        ValidateHeads(root.transform, fx, parameters);
        if (Cfg.Swap) ValidateSwap(root.transform, fx, parameters, menu);
        if (Cfg.Tricks) ValidateTricks(fx, parameters, pages);
        int bits = parameters.Where(p => p.name != null && p.name.StartsWith("OCEcho/", StringComparison.Ordinal) && p.networkSynced).Count();
        return $"[OCEcho] BUILD VALIDATED {Cfg.Label} clones={Cfg.Ids.Length} constraints={count} syncedBits={bits} parameterCost={descriptor.expressionParameters.CalcTotalCost()} menu={(string.IsNullOrEmpty(Cfg.MenuPath) ? "" : Cfg.MenuPath + "/")}Clones";
    }

    static bool Compressed(VRCExpressionParameters.Parameter[] parameters) =>
        parameters.Any(p => p.name != null && p.networkSynced && p.name.IndexOf("SyncData", StringComparison.Ordinal) >= 0);

    static void ValidateSwap(Transform root, AnimatorController fx, VRCExpressionParameters.Parameter[] parameters, VRCExpressionsMenu menu)
    {
        if (!parameters.Any(p => p.name == Swap && p.networkSynced && !p.saved && p.defaultValue == 0f && p.valueType == VRCExpressionParameters.ValueType.Int))
            throw Failed("missing compiled swap parameter (synced Int, default 0)");
        if (!parameters.Any(p => p.name == SwapMenu && !p.networkSynced && !p.saved && p.defaultValue == 0f && p.valueType == VRCExpressionParameters.ValueType.Int))
            throw Failed("the swap button was made by an older Echo Easy: open Tools > Echo Easy and press Update clones");
        var menuLayer = fx.layers.FirstOrDefault(l => l.name.EndsWith("OCEcho Swap Menu", StringComparison.Ordinal));
        if (menuLayer == null || menuLayer.stateMachine.states.Count(s => s.state.behaviours.OfType<VRCAvatarParameterDriver>().Any(d => d.localOnly
            && d.parameters.Any(x => x.name == Swap))) != 1 + Cfg.Ids.Where((_, i) => CanSwap(i)).Count())
            throw Failed("the swap menu layer does not write the synced swap parameter");
        foreach (var (id, i) in Cfg.Ids.Select((id, i) => (id, i)).Where(x => CanSwap(x.i)))
            if (!menu.controls.Any(c => c.name == "Swap " + id && c.parameter?.name == SwapMenu && c.value == i + 1 && c.type == VRCExpressionsMenu.Control.ControlType.Toggle))
                throw Failed("missing compiled Swap " + id + " toggle");
        var liveAnchor = FindAnchor(root, LiveId);
        var live = liveAnchor ? liveAnchor.GetComponent<VRC.SDK3.Dynamics.Constraint.Components.VRCParentConstraint>() : null;
        var swapIds = Cfg.Ids.Where((_, i) => CanSwap(i)).ToArray();
        if (!live || live.Sources.Count != swapIds.Length) throw Failed("live anchor missing or without one source per swappable clone");
        var puppet = liveAnchor.Find(Prefix(LiveId) + "PuppetAnchor/Puppet");
        int liveBones = puppet ? puppet.GetComponentsInChildren<VRCConstraintBase>(true).Count(c => c.SolveInLocalSpace && c.Sources.Count == 1
            && c.Sources[0].SourceTransform && !c.Sources[0].SourceTransform.IsChildOf(liveAnchor)) : 0;
        if (liveBones < 15) throw Failed("live body has only " + liveBones + " live bone constraints");
        foreach (string id in Cfg.Ids)
        {
            var anchor = FindAnchor(root, id).GetComponent<VRCConstraintBase>();
            bool swaps = swapIds.Contains(id);
            if (swaps && (anchor.Sources.Count != 2 || anchor.Sources[1].SourceTransform != liveAnchor)) throw Failed("clone " + id + " anchor lacks the live-anchor source");
            if (!swaps && anchor.Sources.Count != 1) throw Failed("clone " + id + " cannot swap but its anchor has " + anchor.Sources.Count + " sources");
        }
        var swapLayer = fx.layers.FirstOrDefault(l => l.name.EndsWith("OCEcho Swap", StringComparison.Ordinal));
        var bodyLayer = fx.layers.FirstOrDefault(l => l.name.EndsWith("OCEcho Swap Body", StringComparison.Ordinal));
        if (swapLayer == null || bodyLayer == null) throw Failed("missing compiled OCEcho Swap / Swap Body layer");
        var names = swapLayer.stateMachine.states.Select(s => s.state.name).ToArray();
        foreach (string id in swapIds)
            foreach (string st in new[] { "In" + id + "A", "In" + id + "B", "Swapped" + id, "Out" + id + "A", "Out" + id + "B", "Stop" + id + "A" })
                if (!names.Contains(st)) throw Failed("swap layer lacks state " + st);
        if (bodyLayer.stateMachine.states.Count(s => !Cfg.Vanish || !s.state.name.StartsWith("Vanish", StringComparison.Ordinal)) != 2 + swapIds.Length) throw Failed("swap body layer state count (Shown, Restore, one Hidden per swap clone)");
        var hidden = new System.Collections.Generic.Dictionary<EditorCurveBinding, float>();
        foreach (var state in bodyLayer.stateMachine.states.Select(s => s.state).Where(s => s.name.StartsWith("Hidden", StringComparison.Ordinal)))
            foreach (var clip in ClipsOf(state.motion))
                foreach (var b in AnimationUtility.GetCurveBindings(clip)) hidden[b] = AnimationUtility.GetEditorCurve(clip, b).keys[0].value;
        if (hidden.Count == 0) throw Failed("the swap body layer hides nothing");
        foreach (var later in fx.layers.SkipWhile(l => l.name != bodyLayer.name).Skip(1).Where(l => !l.name.Contains("OCEcho")))
            foreach (var b in ClipsOf(later.stateMachine).SelectMany(AnimationUtility.GetCurveBindings).Distinct().Where(hidden.ContainsKey).ToArray())
                foreach (var state in AllStates(later.stateMachine))
                {
                    var clips = ClipsOf(state.motion).ToArray();
                    var curves = clips.Select(c => AnimationUtility.GetEditorCurve(c, b)).ToArray();
                    bool rests = state.writeDefaultValues && (clips.Length == 0 || curves.Any(c => c == null))
                        && !(AnimationUtility.GetFloatValue(root.gameObject, b, out float rest) && rest == hidden[b]);
                    if (rests || curves.Any(c => c != null && !HoldsValue(c, hidden[b])))
                        throw Failed(WithPortalAdvice($"the layer '{later.name}' comes after the swap body layer and animates {b.path} ({b.propertyName}): it would override the hide while you are swapped"));
                }
    }

    static System.Collections.Generic.IEnumerable<AnimatorState> AllStates(AnimatorStateMachine machine) =>
        machine.states.Select(s => s.state).Concat(machine.stateMachines.SelectMany(s => AllStates(s.stateMachine)));

    static VRCExpressionsMenu FindClonesPage(VRCExpressionsMenu top)
    {
        string first = "OCEcho/" + Cfg.Ids[0] + "Menu";
        bool IsClones(VRCExpressionsMenu m) => m && m.controls.Any(c => c.parameter?.name == first);
        var seen = new System.Collections.Generic.HashSet<VRCExpressionsMenu>();
        VRCExpressionsMenu Walk(VRCExpressionsMenu m, string name)
        {
            if (!m || !seen.Add(m)) return null;
            if (name == "Clones" && IsClones(m)) return m;
            foreach (var c in m.controls.Where(c => c.type == VRCExpressionsMenu.Control.ControlType.SubMenu && c.subMenu))
            {
                var hit = Walk(c.subMenu, c.name);
                if (hit) return hit;
            }
            return null;
        }
        var page = Walk(top, "");
        if (!page) throw Failed("missing compiled Clones page (menu path '" + Cfg.MenuPath + "')");
        if (page.controls.Count > 8) throw Failed("compiled Clones page exceeds eight controls");
        return page;
    }

    static VRCExpressionsMenu FindSubmenu(VRCExpressionsMenu menu, string name)
    {
        if (menu.controls.Count > 8) throw Failed("compiled menu page exceeds eight controls: " + menu.name);
        var control = menu.controls.FirstOrDefault(c => c.name == name && c.type == VRCExpressionsMenu.Control.ControlType.SubMenu);
        if (control == null || !control.subMenu)
            throw Failed("missing compiled submenu " + name + " in '" + menu.name + "' (has: "
                + string.Join(" | ", menu.controls.Select(c => c.name + ":" + c.type + (c.subMenu ? "[" + string.Join(",", c.subMenu.controls.Select(x => x.name)) + "]" : ""))) + ")");
        if (control.subMenu.controls.Count > 8) throw Failed("compiled submenu exceeds eight controls: " + name);
        return control.subMenu;
    }

    static bool IsSpsCopyPath(string path) => path.Contains("/BakedSpsSocket") || path.Contains("/BakedSpsPlug") || path.Contains(" Armature/");

    static bool HoldsValue(AnimationCurve curve, float value) => curve != null && curve.length > 0 && curve.keys.All(k => k.value == value);

    static void ValidateStillClips(Transform root, AnimatorState[] states, Transform anchor, string id)
    {
        string prefix = Prefix(id);
        var puppet = anchor ? anchor.Find(prefix + "PuppetAnchor/Puppet") : null;
        if (!puppet) throw Failed("compiled still clone has no puppet " + id);
        if (anchor.Find(prefix + "Slots") || anchor.Find(prefix + "Relays")) throw Failed("compiled still clone has slot/relay objects " + id);
        var ofToys = new System.Collections.Generic.HashSet<string>(toyConstraints.Where(t => t).Select(t => PathOf(root, t)));
        bool Foreign(string path) => IsSpsCopyPath(path) || ofToys.Contains(path);
        var capture = puppet.GetComponentsInChildren<VRCConstraintBase>(true).Where(c => !c.IsActive && !Foreign(PathOf(root, c.transform))).ToArray();
        if (capture.Length == 0) throw Failed("compiled still clone has no captures at rest " + id);
        var hips = anchor.Find(prefix + "StillHips");
        if (hips && !hips.GetComponent<VRCConstraintBase>()) throw Failed("compiled still clone lost its hips capture " + id);
        if (hips) capture = capture.Concat(hips.GetComponents<VRCConstraintBase>().Where(c => !c.IsActive)).ToArray();
        else if (Cfg.Ghost || Cfg.Sized) throw Failed("compiled still clone has no hips capture " + id);
        string capturePath = PathOf(root, puppet) + "/", hipsPath = hips ? PathOf(root, hips) : null;
        int complete = 0;
        foreach (var state in states)
        {
            if (!(state.motion is AnimationClip clip)) continue;
            var bindings = AnimationUtility.GetCurveBindings(clip);
            var captureBindings = bindings.Where(b => (b.path == hipsPath || b.path.StartsWith(capturePath, StringComparison.Ordinal)) && !Foreign(b.path)
                && b.propertyName == nameof(VRCConstraintBase.IsActive)).ToArray();
            if (bindings.Any(b => b.path.Contains(prefix + "Relays/")))
                throw Failed("compiled still clone writes relay weights in " + clip.name);
            if (captureBindings.Length == 0) continue;
            if (captureBindings.Length != capture.Length) throw Failed($"compiled still capture bindings {captureBindings.Length} != {capture.Length} in {clip.name}");
            if (state.writeDefaultValues) throw Failed("VRCFury compiled an Echo capture state with Write Defaults on: " + state.name);
            bool record = clip.length >= TakeSeconds;
            if (record) complete++;
            var wrong = captureBindings.Where(b => !HoldsValue(AnimationUtility.GetEditorCurve(clip, b), record ? 1f : 0f)).ToArray();
            if (wrong.Length == 0) continue;
            if (!record) throw Failed($"compiled still capture is not off for the whole of {clip.name}: {wrong[0].path}");
            Debug.LogWarning($"[Echo Easy] Still clone {id} was added with an older Echo Easy: a very slow frame can make it miss your pose. "
                + "Press Update clones (Tools > Echo Easy) and upload again to fix that.");
        }
        if (complete != 1) throw Failed($"expected one compiled still record clip for {id}, found {complete}");
    }

    static void ValidateCompiledClips(Transform root, AnimatorController fx, string id)
    {
        var states = fx.layers.SelectMany(l => l.stateMachine.states).Select(s => s.state).ToArray();
        string prefix = Prefix(id);
        var anchor = FindAnchor(root, id);
        if (Cfg.Kind == EchoKind.Still) { ValidateStillClips(root, states, anchor, id); return; }
        if (Cfg.Kind == EchoKind.Shadow) { ValidateShadow(root, states, anchor, id); return; }
        var slots = anchor ? anchor.Find(prefix + "Slots") : null;
        if (!slots) throw Failed("compiled capture slot root is missing " + id);
        var capture = slots.GetComponentsInChildren<VRCConstraintBase>(true);
        if (capture.Length == 0 || capture.Length % Slots != 0 || capture.Any(c => c.IsActive))
            throw Failed("compiled capture slots are incomplete or active at rest for " + id);
        string capturePath = PathOf(root, slots) + "/";
        int completeCaptureClips = 0, playClips = 0;
        foreach (var state in states)
        {
            if (!(state.motion is AnimationClip clip)) continue;
            var bindings = AnimationUtility.GetCurveBindings(clip);
            var slotBindings = bindings.Where(b => b.path.StartsWith(capturePath, StringComparison.Ordinal)).ToArray();
            if (slotBindings.Length > 0)
            {
                if (slotBindings.Length != capture.Length || slotBindings.Any(b => b.propertyName != nameof(VRCConstraintBase.IsActive)
                    || !root.Find(b.path) || !root.Find(b.path).GetComponent(b.type)))
                    throw Failed("compiled slot binding is missing or unexpected in " + clip.name);
                if (clip.length >= TakeSeconds) completeCaptureClips++;
            }
            string anchorPath = PathOf(root, anchor);
            string relayPath = anchorPath + "/" + prefix + "Relays/";
            bool writesWeights = bindings.Any(b => b.path.StartsWith(relayPath, StringComparison.Ordinal)
                && b.propertyName.StartsWith(WeightPrefix, StringComparison.Ordinal));
            bool touchesAnchor = bindings.Any(b => b.path == anchorPath && b.propertyName == nameof(VRCConstraintBase.FreezeToWorld));
            if ((writesWeights || touchesAnchor || slotBindings.Length > 0) && state.writeDefaultValues)
                throw Failed("VRCFury compiled an Echo capture state with Write Defaults on: " + state.name);
            if (!writesWeights) continue;
            var badBinding = bindings.Where(b => b.propertyName.StartsWith(WeightPrefix, StringComparison.Ordinal) && !IsSpsCopyPath(b.path))
                .FirstOrDefault(b => !root.Find(b.path) || !root.Find(b.path).GetComponent(b.type));
            if (badBinding.path != null && portalAdvice != null && badBinding.path.StartsWith("Portal/", StringComparison.Ordinal) && clip.isLooping && Mathf.Abs(clip.length - PlaySeconds) <= 0.001f)
                throw Failed(portalAdvice + $" (clone {id}, clip '{clip.name}', no target for {badBinding.path})");
            if (!clip.isLooping || Mathf.Abs(clip.length - PlaySeconds) > 0.001f || badBinding.path != null)
                throw Failed("compiled playback bindings or loop are invalid for " + id + $" (state '{state.name}', clip '{clip.name}', looping={clip.isLooping},"
                    + $" length={clip.length} vs {PlaySeconds}, missing binding='{badBinding.path}' {badBinding.type?.Name} {badBinding.propertyName})");
            playClips++;
        }
        if (completeCaptureClips != 1 || playClips != (Cfg.SmoothToggle ? 2 : 1))
            throw Failed($"expected one compiled record and play clip for {id}, found {completeCaptureClips} and {playClips}");
    }
}

public sealed class OCEchoBuildValidation : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => int.MaxValue - 20;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        if (OCEcho.ConfigFor(avatarGameObject) == null) { EchoUploadLog.PassedPlain(avatarGameObject); return true; }
        string output = Environment.GetEnvironmentVariable("OC_ECHO_BUILD_OUT");
        try
        {
            string line = OCEcho.ValidateCompiled(avatarGameObject);
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-build.txt"), line + "\n");
            Debug.Log(line);
            EchoUploadLog.Passed(avatarGameObject);
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-build.txt"), ex.ToString());
            return OCEcho.BuildFailed(ex);
        }
    }
}
