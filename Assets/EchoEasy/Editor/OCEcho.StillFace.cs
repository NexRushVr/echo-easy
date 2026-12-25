using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

public static partial class OCEcho
{
    internal const string StillFaceLayerTag = " Still Face: ";
    internal static bool IsStillFaceLayer(string layerName) => layerName != null && layerName.Contains(StillFaceLayerTag);
    internal static string StillParam(string id, string name) => "OCEcho/" + id + "Still/" + name;

    static readonly Dictionary<string, int> MirroredInts = new Dictionary<string, int>
        { { "Viseme", 14 }, { "GestureLeft", 7 }, { "GestureRight", 7 }, { "TrackingType", 6 }, { "VRMode", 1 } };
    static readonly HashSet<string> MirroredBools = new HashSet<string> { "Grounded", "Seated", "AFK", "MuteSelf", "InStation", "Earmuffs", "ScaleModified" };
    static readonly HashSet<string> LiveBuiltins = new HashSet<string>
    {
        "IsLocal", "IsOnFriendsList", "PreviewMode", "IsAnimatorEnabled", "UserEyeTracking", "UserFaceTracking", "AvatarVersion", "GestureLeftWeight", "GestureRightWeight", "AngularY",
        "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude", "Upright", "Voice", "ScaleFactor", "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent"
    };
    internal static bool IsBuiltinParameter(string name) =>
        name != null && (MirroredInts.ContainsKey(name) || MirroredBools.Contains(name) || LiveBuiltins.Contains(name));
    internal static string MirrorParam(string name) => "OCEcho/Live/" + name;

    internal static string[] BuiltinCopySources(AnimatorController fx) => fx.layers
        .Where(l => l.stateMachine && l.name.Contains("OCEcho")).SelectMany(l => StatesOf(l.stateMachine))
        .SelectMany(s => s.behaviours.OfType<VRCAvatarParameterDriver>()).SelectMany(d => d.parameters)
        .Where(p => p.type == VRC_AvatarParameterDriver.ChangeType.Copy && IsBuiltinParameter(p.source))
        .Select(p => p.source).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();

    sealed class StillFaceCopy
    {
        public string Id, Folder;
        public Dictionary<string, string> Paths;
        public Func<EditorCurveBinding, string> WithFace;
        public HashSet<string> Used = new HashSet<string>();
        public HashSet<string> Animated = new HashSet<string>();
        public HashSet<string> Live = new HashSet<string>();
        public Dictionary<Motion, Motion> Motions = new Dictionary<Motion, Motion>();
        public AnimationClip File;
        public int Copied, Moving;
    }

    internal static string AddStillFaces(AnimatorController fx, string folder, IEnumerable<string> ids, Dictionary<string, List<string>> faceMap,
        Func<string, string, string> puppetPathOf, bool visemes, Func<string, EditorCurveBinding, string> withFace = null)
    {
        var sourceLayers = fx.layers.Where(l => l.stateMachine && !l.name.StartsWith("OCEcho", StringComparison.Ordinal) && !IsStillFaceLayer(l.name)).ToArray();
        var faded = new HashSet<int>(fx.GetBehaviours<VRCAnimatorLayerControl>()
            .Where(b => b.playable == VRC_AnimatorLayerControl.BlendableLayer.FX).Select(b => b.layer));
        var fadedNames = new HashSet<string>();
        int layersAdded = 0, synced = 0, paramCount = 0, moving = 0;
        var notes = new List<string>();
        var mirrored = new SortedSet<string>(StringComparer.Ordinal);
        var live = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            var copy = new StillFaceCopy { Id = id, Folder = folder, Paths = new Dictionary<string, string>(), WithFace = b => withFace?.Invoke(id, b) };
            foreach (string wearerPath in faceMap.Keys)
            {
                string mine = puppetPathOf(id, wearerPath);
                if (mine != null) copy.Paths[wearerPath] = mine;
            }
            if (copy.Paths.Count == 0) continue;
            var chosen = new HashSet<AnimatorControllerLayer>(sourceLayers.Where(l => l.syncedLayerIndex < 0 && MovesFace(l.stateMachine, copy)));
            synced += sourceLayers.Count(l => l.syncedLayerIndex >= 0 && MovesFace(l.stateMachine, copy));
            for (bool grew = true; grew;)
            {
                var reads = new HashSet<string>(chosen.SelectMany(l => ReadParams(l.stateMachine)));
                var more = sourceLayers.Where(l => l.syncedLayerIndex < 0 && !chosen.Contains(l) && AnimatedParams(l.stateMachine).Any(reads.Contains)).ToArray();
                foreach (var l in more) chosen.Add(l);
                grew = more.Length > 0;
            }
            var added = new List<AnimatorControllerLayer>();
            foreach (var layer in sourceLayers)
            {
                if (!chosen.Contains(layer)) continue;
                if (faded.Contains(Array.IndexOf(fx.layers.Select(l => l.name).ToArray(), layer.name))) fadedNames.Add(layer.name);
                var machine = new AnimatorStateMachine { name = layer.stateMachine.name, hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(machine, fx);
                var states = new Dictionary<AnimatorState, AnimatorState>();
                var machines = new Dictionary<AnimatorStateMachine, AnimatorStateMachine>();
                CopyStates(layer.stateMachine, machine, copy, states, machines);
                CopyTransitions(layer.stateMachine, copy, states, machines);
                added.Add(new AnimatorControllerLayer
                {
                    name = "OCEcho " + id + StillFaceLayerTag + layer.name, defaultWeight = layer.defaultWeight, stateMachine = machine,
                    blendingMode = layer.blendingMode, avatarMask = layer.avatarMask, iKPass = layer.iKPass
                });
            }
            if (copy.File) { EditorUtility.SetDirty(copy.File); AssetDatabase.SaveAssetIfDirty(copy.File); }
            if (visemes) { copy.Used.Add("Viseme"); if (fx.parameters.Any(p => p.name == "VisemesEnable")) copy.Used.Add("VisemesEnable"); }
            var all = fx.parameters.ToList();
            foreach (string name in copy.Used)
            {
                var source = all.FirstOrDefault(p => p.name == name);
                if (source == null) { source = new AnimatorControllerParameter { name = name, type = BuiltinType(name) }; all.Add(source); }
                if (MirroredInts.ContainsKey(name) || MirroredBools.Contains(name)) mirrored.Add(name);
                string frozen = StillParam(id, name);
                if (all.Any(p => p.name == frozen)) continue;
                all.Add(new AnimatorControllerParameter
                {
                    name = frozen, type = source.type, defaultBool = source.defaultBool, defaultFloat = source.defaultFloat, defaultInt = source.defaultInt
                });
            }
            fx.parameters = all.ToArray();
            fx.layers = fx.layers.Concat(added).ToArray();
            AddSnapshotDrivers(fx, id, copy.Used.Where(n => !copy.Animated.Contains(n)));
            layersAdded += added.Count;
            paramCount += copy.Used.Count;
            moving = Math.Max(moving, copy.Moving);
            live.UnionWith(copy.Live);
            notes.Add($"{id}: {added.Count} layers / {copy.Used.Count} frozen values, {copy.Animated.Count} computed");
        }
        foreach (string name in mirrored) AddMirrorLayer(fx, name);
        return $"still clones hold their face: {layersAdded} face layers copied, {paramCount} frozen values ({string.Join(", ", notes)})"
            + $"; {mirrored.Count} VRChat inputs mirrored" + (mirrored.Count > 0 ? " (" + string.Join(", ", mirrored) + ")" : "")
            + $"; {live.Count} left live" + (live.Count > 0 ? " (" + string.Join(", ", live) + ")" : "")
            + (synced > 0 ? $"; {synced} synced layers not copied" : "") + $"; {moving} animated face curves"
            + $"; {fadedNames.Count} copied layers the avatar fades" + (fadedNames.Count > 0 ? " (" + string.Join(", ", fadedNames) + ")" : "");
    }

    static void AddSnapshotDrivers(AnimatorController fx, string id, IEnumerable<string> names)
    {
        var capture = fx.layers.FirstOrDefault(l => l.name.EndsWith("OCEcho " + id + " Capture", StringComparison.Ordinal));
        if (capture == null) throw Failed("compiled capture layer missing for still clone " + id);
        var list = names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        foreach (string stateName in new[] { "Freeze", "Record", "Captured" })
        {
            var state = capture.stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == stateName);
            if (!state) throw Failed($"capture layer of still clone {id} has no {stateName} state");
            if (list.Length == 0) continue;
            var driver = state.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            driver.localOnly = false;
            driver.parameters = list.Select(n => new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Copy, name = StillParam(id, n),
                source = MirroredInts.ContainsKey(n) || MirroredBools.Contains(n) ? MirrorParam(n) : n
            }).ToList();
        }
    }

    static AnimatorControllerParameterType BuiltinType(string name) =>
        MirroredInts.ContainsKey(name) || name == "AvatarVersion" ? AnimatorControllerParameterType.Int
        : MirroredBools.Contains(name) || name == "IsLocal" || name == "IsOnFriendsList" || name == "PreviewMode" || name == "IsAnimatorEnabled" || name == "UserEyeTracking" || name == "UserFaceTracking"
            ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Float;

    static void AddMirrorLayer(AnimatorController fx, string name)
    {
        string layerName = "OCEcho Still Input: " + name, target = MirrorParam(name);
        if (fx.layers.Any(l => l.name == layerName)) return;
        var source = fx.parameters.First(p => p.name == name);
        bool isBool = MirroredBools.Contains(name) || source.type == AnimatorControllerParameterType.Bool;
        if (!fx.parameters.Any(p => p.name == target))
            fx.AddParameter(new AnimatorControllerParameter { name = target, type = isBool ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Int });
        var machine = new AnimatorStateMachine { name = layerName, hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(machine, fx);
        int highest = isBool ? 1 : MirroredInts[name];
        for (int value = 0; value <= highest; value++)
        {
            var state = machine.AddState(name + " " + value, new Vector3(300, 60 * value));
            state.writeDefaultValues = false;
            var driver = state.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            driver.localOnly = false;
            driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>
                { new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = target, value = value } };
            var enter = machine.AddAnyStateTransition(state);
            enter.hasExitTime = false; enter.duration = 0; enter.canTransitionToSelf = false;
            if (source.type == AnimatorControllerParameterType.Bool) enter.AddCondition(value == 1 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, name);
            else if (source.type == AnimatorControllerParameterType.Int) enter.AddCondition(AnimatorConditionMode.Equals, value, name);
            else { enter.AddCondition(AnimatorConditionMode.Greater, value - 0.5f, name); enter.AddCondition(AnimatorConditionMode.Less, value + 0.5f, name); }
            if (value == 0) machine.defaultState = state;
        }
        fx.AddLayer(new AnimatorControllerLayer { name = layerName, defaultWeight = 1f, stateMachine = machine });
    }

    static bool MovesFace(AnimatorStateMachine machine, StillFaceCopy copy) => machine
        && (machine.states.Any(s => s.state && MovesFace(s.state.motion, copy)) || machine.stateMachines.Any(s => MovesFace(s.stateMachine, copy)));

    static IEnumerable<AnimatorState> StatesOf(AnimatorStateMachine m) =>
        m.states.Select(s => s.state).Where(s => s).Concat(m.stateMachines.Where(s => s.stateMachine).SelectMany(s => StatesOf(s.stateMachine)));

    static IEnumerable<EditorCurveBinding> ParamBindings(AnimationClip clip) =>
        AnimationUtility.GetCurveBindings(clip).Where(b => b.type == typeof(Animator) && b.path == "");

    static HashSet<string> AnimatedParams(AnimatorStateMachine machine) =>
        new HashSet<string>(StatesOf(machine).SelectMany(s => ClipsOf(s.motion)).Distinct().SelectMany(ParamBindings).Select(b => b.propertyName));

    static IEnumerable<string> ReadParams(AnimatorStateMachine machine)
    {
        IEnumerable<string> Tree(Motion motion) => motion is BlendTree t
            ? (t.blendType == BlendTreeType.Direct ? t.children.Select(c => c.directBlendParameter)
                : t.blendType == BlendTreeType.Simple1D ? new[] { t.blendParameter } : new[] { t.blendParameter, t.blendParameterY })
                .Concat(t.children.SelectMany(c => Tree(c.motion)))
            : Enumerable.Empty<string>();
        IEnumerable<AnimatorStateMachine> Machines(AnimatorStateMachine m) => new[] { m }.Concat(m.stateMachines.Where(s => s.stateMachine).SelectMany(s => Machines(s.stateMachine)));
        foreach (var state in StatesOf(machine))
        {
            foreach (string n in Tree(state.motion)) yield return n;
            foreach (var t in state.transitions) foreach (var c in t.conditions) yield return c.parameter;
            if (state.speedParameterActive) yield return state.speedParameter;
            if (state.cycleOffsetParameterActive) yield return state.cycleOffsetParameter;
            if (state.mirrorParameterActive) yield return state.mirrorParameter;
            if (state.timeParameterActive) yield return state.timeParameter;
        }
        foreach (var m in Machines(machine))
        {
            foreach (var t in m.anyStateTransitions) foreach (var c in t.conditions) yield return c.parameter;
            foreach (var t in m.entryTransitions) foreach (var c in t.conditions) yield return c.parameter;
            foreach (var sub in m.stateMachines.Where(s => s.stateMachine)) foreach (var t in m.GetStateMachineTransitions(sub.stateMachine)) foreach (var c in t.conditions) yield return c.parameter;
        }
    }

    static bool Relevant(Motion motion, StillFaceCopy copy)
    {
        if (motion is AnimationClip clip) return FaceBindings(clip, copy).Any() || ParamBindings(clip).Any();
        if (motion is BlendTree tree) return tree.children.Any(c => Relevant(c.motion, copy));
        return false;
    }

    static bool MovesFace(Motion motion, StillFaceCopy copy)
    {
        if (motion is AnimationClip clip) return FaceBindings(clip, copy).Any();
        if (motion is BlendTree tree) return tree.children.Any(c => MovesFace(c.motion, copy));
        return false;
    }

    static IEnumerable<EditorCurveBinding> FaceBindings(AnimationClip clip, StillFaceCopy copy) =>
        AnimationUtility.GetCurveBindings(clip).Where(b => b.type == typeof(SkinnedMeshRenderer)
            && b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal) && copy.Paths.ContainsKey(b.path));

    static string Frozen(StillFaceCopy copy, string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        if (LiveBuiltins.Contains(name)) { copy.Live.Add(name); return name; }
        copy.Used.Add(name);
        return StillParam(copy.Id, name);
    }

    static void Keep(Motion motion, StillFaceCopy copy)
    {
        if (!copy.File)
        {
            copy.File = new AnimationClip { name = "EchoStill" + copy.Id };
            AssetDatabase.CreateAsset(copy.File, AssetDatabase.GenerateUniqueAssetPath(copy.Folder + "/" + Sanitize(copy.File.name) + ".asset"));
        }
        AssetDatabase.AddObjectToAsset(motion, copy.File);
    }

    static Motion CopyMotion(Motion motion, StillFaceCopy copy)
    {
        if (!motion) return motion;
        if (copy.Motions.TryGetValue(motion, out var done)) return done;
        Motion result;
        if (motion is AnimationClip clip)
        {
            var target = new AnimationClip { name = "EchoStill" + copy.Id + "_" + clip.name, frameRate = clip.frameRate };
            var face = FaceBindings(clip, copy).ToArray();
            if (face.Length > 0)
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    if (copy.WithFace(b) is string mine)
                        AnimationUtility.SetEditorCurve(target, EditorCurveBinding.FloatCurve(mine, typeof(SkinnedMeshRenderer), b.propertyName), AnimationUtility.GetEditorCurve(clip, b));
            foreach (var b in face)
            {
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve.keys.Select(k => k.value).Distinct().Count() > 1) copy.Moving++;
                AnimationUtility.SetEditorCurve(target, EditorCurveBinding.FloatCurve(copy.Paths[b.path], typeof(SkinnedMeshRenderer), b.propertyName), curve);
            }
            foreach (var b in ParamBindings(clip))
            {
                copy.Used.Add(b.propertyName); copy.Animated.Add(b.propertyName);
                AnimationUtility.SetEditorCurve(target, EditorCurveBinding.FloatCurve("", typeof(Animator), StillParam(copy.Id, b.propertyName)), AnimationUtility.GetEditorCurve(clip, b));
            }
            AnimationUtility.SetAnimationClipSettings(target, AnimationUtility.GetAnimationClipSettings(clip));
            Keep(target, copy);
            result = target;
        }
        else if (motion is BlendTree tree)
        {
            var target = new BlendTree
            {
                name = tree.name, blendType = tree.blendType, useAutomaticThresholds = false,
                minThreshold = tree.minThreshold, maxThreshold = tree.maxThreshold,
                blendParameter = tree.blendType == BlendTreeType.Direct ? tree.blendParameter : Frozen(copy, tree.blendParameter),
                blendParameterY = tree.blendType == BlendTreeType.Simple1D || tree.blendType == BlendTreeType.Direct ? tree.blendParameterY : Frozen(copy, tree.blendParameterY)
            };
            var children = new List<ChildMotion>();
            foreach (var child in tree.children)
            {
                if (tree.blendType == BlendTreeType.Direct && !Relevant(child.motion, copy)) continue;
                var c = child;
                c.motion = CopyMotion(child.motion, copy);
                if (tree.blendType == BlendTreeType.Direct) c.directBlendParameter = Frozen(copy, child.directBlendParameter);
                children.Add(c);
            }
            target.children = children.ToArray();
            Keep(target, copy);
            result = target;
        }
        else result = motion;
        copy.Motions[motion] = result;
        copy.Copied++;
        return result;
    }

    static void CopyStates(AnimatorStateMachine from, AnimatorStateMachine to, StillFaceCopy copy,
        Dictionary<AnimatorState, AnimatorState> states, Dictionary<AnimatorStateMachine, AnimatorStateMachine> machines)
    {
        machines[from] = to;
        to.anyStatePosition = from.anyStatePosition; to.entryPosition = from.entryPosition; to.exitPosition = from.exitPosition;
        foreach (var child in from.states)
        {
            var s = child.state;
            if (!s) continue;
            var t = to.AddState(s.name, child.position);
            t.motion = CopyMotion(s.motion, copy);
            t.writeDefaultValues = s.writeDefaultValues;
            t.speed = s.speed; t.cycleOffset = s.cycleOffset; t.mirror = s.mirror; t.iKOnFeet = s.iKOnFeet; t.tag = s.tag;
            t.speedParameterActive = s.speedParameterActive; t.speedParameter = s.speedParameterActive ? Frozen(copy, s.speedParameter) : s.speedParameter;
            t.cycleOffsetParameterActive = s.cycleOffsetParameterActive; t.cycleOffsetParameter = s.cycleOffsetParameterActive ? Frozen(copy, s.cycleOffsetParameter) : s.cycleOffsetParameter;
            t.mirrorParameterActive = s.mirrorParameterActive; t.mirrorParameter = s.mirrorParameterActive ? Frozen(copy, s.mirrorParameter) : s.mirrorParameter;
            t.timeParameterActive = s.timeParameterActive; t.timeParameter = s.timeParameterActive ? Frozen(copy, s.timeParameter) : s.timeParameter;
            states[s] = t;
        }
        foreach (var sub in from.stateMachines)
        {
            if (!sub.stateMachine) continue;
            var t = to.AddStateMachine(sub.stateMachine.name, sub.position);
            CopyStates(sub.stateMachine, t, copy, states, machines);
        }
        if (from.defaultState && states.TryGetValue(from.defaultState, out var def)) to.defaultState = def;
    }

    static void CopyTransitions(AnimatorStateMachine from, StillFaceCopy copy,
        Dictionary<AnimatorState, AnimatorState> states, Dictionary<AnimatorStateMachine, AnimatorStateMachine> machines)
    {
        var to = machines[from];
        foreach (var child in from.states)
        {
            if (!child.state) continue;
            var src = states[child.state];
            foreach (var tr in child.state.transitions)
            {
                var target = Target(tr, states, machines, out var m, out bool exit);
                var t = target ? src.AddTransition(target) : m ? src.AddTransition(m) : exit ? src.AddExitTransition() : null;
                if (t != null) CopyTransition(tr, t, copy);
            }
        }
        foreach (var tr in from.anyStateTransitions)
        {
            var target = Target(tr, states, machines, out var m, out _);
            var t = target ? to.AddAnyStateTransition(target) : m ? to.AddAnyStateTransition(m) : null;
            if (t != null) CopyTransition(tr, t, copy);
        }
        foreach (var tr in from.entryTransitions)
        {
            var target = Target(tr, states, machines, out var m, out _);
            var t = target ? to.AddEntryTransition(target) : m ? to.AddEntryTransition(m) : null;
            if (t != null) CopyConditions(tr, t, copy);
        }
        foreach (var sub in from.stateMachines)
        {
            if (!sub.stateMachine) continue;
            foreach (var tr in from.GetStateMachineTransitions(sub.stateMachine))
            {
                var target = Target(tr, states, machines, out var m, out bool exit);
                var t = exit ? to.AddStateMachineExitTransition(machines[sub.stateMachine])
                    : target ? to.AddStateMachineTransition(machines[sub.stateMachine], target)
                    : m ? to.AddStateMachineTransition(machines[sub.stateMachine], m) : null;
                if (t != null) CopyConditions(tr, t, copy);
            }
            CopyTransitions(sub.stateMachine, copy, states, machines);
        }
    }

    static void CopyConditions(AnimatorTransitionBase from, AnimatorTransitionBase to, StillFaceCopy copy)
    {
        to.mute = from.mute; to.solo = from.solo;
        foreach (var c in from.conditions) to.AddCondition(c.mode, c.threshold, Frozen(copy, c.parameter));
    }

    static AnimatorState Target(AnimatorTransitionBase tr, Dictionary<AnimatorState, AnimatorState> states,
        Dictionary<AnimatorStateMachine, AnimatorStateMachine> machines, out AnimatorStateMachine machine, out bool exit)
    {
        exit = tr.isExit;
        machine = tr.destinationStateMachine && machines.TryGetValue(tr.destinationStateMachine, out var m) ? m : null;
        return tr.destinationState && states.TryGetValue(tr.destinationState, out var s) ? s : null;
    }

    static void CopyTransition(AnimatorStateTransition from, AnimatorStateTransition to, StillFaceCopy copy)
    {
        to.hasExitTime = from.hasExitTime; to.exitTime = from.exitTime; to.hasFixedDuration = from.hasFixedDuration; to.duration = from.duration;
        to.offset = from.offset; to.interruptionSource = from.interruptionSource; to.orderedInterruption = from.orderedInterruption;
        to.canTransitionToSelf = from.canTransitionToSelf;
        CopyConditions(from, to, copy);
    }
}
