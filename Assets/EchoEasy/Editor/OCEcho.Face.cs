using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;

public static partial class OCEcho
{
    const float BlinkPeriod = 4.3f, BlinkLength = 0.16f;

    internal static string MirrorFace(GameObject avatar)
    {
        Configure(ConfigFor(avatar));
        var root = avatar.transform;
        var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
        if (!descriptor) throw Failed("no avatar descriptor");
        var fxLayer = descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
        var fx = fxLayer.animatorController as AnimatorController;
        if (!fx) throw Failed("compiled FX controller is missing");
        string fxPath = AssetDatabase.GetAssetPath(fx);
        if (!IsTemp(fxPath)) throw Failed("FX controller is a project asset (" + fxPath + "), refusing to edit it");
        string folder = Path.GetDirectoryName(fxPath).Replace('\\', '/');
        if (Cfg.ForeignBody) return $"[OCEchoFace] {Cfg.Label}: clone body {Cfg.BodyRoot} keeps its own still face (eyes recorded)";

        var faceMeshes = new List<SkinnedMeshRenderer>();
        if (descriptor.VisemeSkinnedMesh) faceMeshes.Add(descriptor.VisemeSkinnedMesh);
        var lids = descriptor.customEyeLookSettings.eyelidsSkinnedMesh;
        if (lids && !faceMeshes.Contains(lids)) faceMeshes.Add(lids);
        if (faceMeshes.Count == 0)
        {
            if (Cfg.FromTool) return $"[OCEchoFace] {Cfg.Label}: no face mesh on the avatar descriptor (lip sync / eyelids); clones keep a still face";
            throw Failed("no face mesh on the descriptor");
        }
        var map = new Dictionary<string, List<string>>();
        var puppets = new List<Transform>();
        foreach (string id in PuppetIds)
        {
            var anchor = FindAnchor(root, id);
            var puppet = anchor ? anchor.Find(Prefix(id) + "PuppetAnchor/Puppet") : null;
            if (!puppet) throw Failed("puppet missing for clone " + id);
            puppets.Add(puppet);
            foreach (var face in faceMeshes)
            {
                string facePath = PathOf(root, face.transform);
                var copy = puppet.Find(facePath);
                var smr = copy ? copy.GetComponent<SkinnedMeshRenderer>() : null;
                if (!smr || !smr.sharedMesh || !face.sharedMesh)
                {
                    if (Cfg.FromTool) continue;
                    throw Failed("puppet " + id + " has no copy of face mesh " + facePath);
                }
                if (smr.sharedMesh != face.sharedMesh)
                {
                    if (smr.sharedMesh.vertexCount != face.sharedMesh.vertexCount || smr.bones.Length != face.bones.Length
                        || smr.sharedMesh.bindposes.Length != face.sharedMesh.bindposes.Length)
                    {
                        if (Cfg.FromTool) continue;
                        throw Failed($"puppet {id} face mesh {facePath} is not the same source mesh as the wearer's");
                    }
                    smr.sharedMesh = face.sharedMesh;
                }
                if (!map.TryGetValue(facePath, out var list)) map[facePath] = list = new List<string>();
                list.Add(PathOf(root, copy));
            }
        }

        var done = new Dictionary<Motion, Motion>();
        int clipsChanged = 0, curvesAdded = 0, copied = 0;
        Motion Process(Motion motion)
        {
            if (!motion) return motion;
            if (done.TryGetValue(motion, out var result)) return result;
            result = motion;
            if (motion is AnimationClip clip)
            {
                var bindings = AnimationUtility.GetCurveBindings(clip)
                    .Where(b => b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)
                        && map.ContainsKey(b.path)).ToArray();
                if (bindings.Length > 0)
                {
                    var target = Writable(clip, folder, ref copied);
                    var newBindings = new List<EditorCurveBinding>();
                    var newCurves = new List<AnimationCurve>();
                    foreach (var binding in bindings)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, binding);
                        foreach (string puppetPath in map[binding.path])
                        {
                            newBindings.Add(EditorCurveBinding.FloatCurve(puppetPath, typeof(SkinnedMeshRenderer), binding.propertyName));
                            newCurves.Add(curve);
                        }
                    }
                    AnimationUtility.SetEditorCurves(target, newBindings.ToArray(), newCurves.ToArray());
                    clipsChanged++;
                    curvesAdded += newBindings.Count;
                    result = target;
                }
            }
            else if (motion is BlendTree tree)
            {
                var children = tree.children;
                bool changed = false;
                for (int i = 0; i < children.Length; i++)
                {
                    var next = Process(children[i].motion);
                    if (next != children[i].motion) { children[i].motion = next; changed = true; }
                }
                if (changed)
                {
                    var target = (BlendTree)Writable(tree, folder, ref copied);
                    target.children = children;
                    result = target;
                }
            }
            done[motion] = result;
            return result;
        }
        void Walk(AnimatorStateMachine machine)
        {
            foreach (var child in machine.states)
            {
                var next = Process(child.state.motion);
                if (next != child.state.motion) child.state.motion = next;
            }
            foreach (var sub in machine.stateMachines) Walk(sub.stateMachine);
        }
        foreach (var layer in fx.layers)
            if (!layer.name.StartsWith("OCEcho", StringComparison.Ordinal)) Walk(layer.stateMachine);

        string visemeNote = "none";
        var face0 = descriptor.VisemeSkinnedMesh;
        if (descriptor.lipSync == VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape && face0
            && map.TryGetValue(PathOf(root, face0.transform), out var visemePaths) && descriptor.VisemeBlendShapes != null && descriptor.VisemeBlendShapes.Length > 0)
        {
            var names = descriptor.VisemeBlendShapes;
            var shapes = names.Where(n => !string.IsNullOrEmpty(n) && face0.sharedMesh.GetBlendShapeIndex(n) >= 0).Distinct().ToArray();
            var paths = visemePaths;
            EnsureParameter(fx, "Viseme", AnimatorControllerParameterType.Int);
            bool gate = fx.parameters.Any(p => p.name == "VisemesEnable");
            var machine = AddFaceLayer(fx, "OCEcho Face Visemes");
            var off = machine.AddState("Off");
            off.writeDefaultValues = false;
            off.motion = SaveTemp(folder, VisemeClip("EchoViseme_Off", paths, shapes, null));
            machine.defaultState = off;
            for (int i = 0; i < names.Length && i < 15; i++)
            {
                var state = machine.AddState("V" + i.ToString("D2"));
                state.writeDefaultValues = false;
                state.motion = SaveTemp(folder, VisemeClip("EchoViseme_" + i, paths, shapes, names[i]));
                var t = machine.AddAnyStateTransition(state);
                t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.06f; t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.Equals, i, "Viseme");
                if (gate) t.AddCondition(AnimatorConditionMode.If, 0f, "VisemesEnable");
            }
            if (gate)
            {
                var t = machine.AddAnyStateTransition(off);
                t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.06f; t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.IfNot, 0f, "VisemesEnable");
            }
            visemeNote = $"{names.Length} visemes / {shapes.Length} shapes x {paths.Count} puppets" + (gate ? " (gated by VisemesEnable)" : "");
        }

        string blinkNote = "none";
        var eye = descriptor.customEyeLookSettings;
        if (eye.eyelidType == VRCAvatarDescriptor.EyelidType.Blendshapes && eye.eyelidsSkinnedMesh
            && map.TryGetValue(PathOf(root, eye.eyelidsSkinnedMesh.transform), out var lidPaths)
            && eye.eyelidsBlendshapes != null && eye.eyelidsBlendshapes.Length > 0 && eye.eyelidsBlendshapes[0] >= 0)
        {
            string shape = "blendShape." + eye.eyelidsSkinnedMesh.sharedMesh.GetBlendShapeName(eye.eyelidsBlendshapes[0]);
            var paths = lidPaths;
            bool gate = fx.parameters.Any(p => p.name == "EyeTrackingActive" && p.type == AnimatorControllerParameterType.Bool);
            var machine = AddFaceLayer(fx, "OCEcho Face Blink");
            var open = new AnimationClip { name = "EchoBlink_Open", frameRate = FrameRate };
            var blink = new AnimationClip { name = "EchoBlink_Loop", frameRate = FrameRate };
            for (int i = 0; i < paths.Count; i++)
            {
                var binding = EditorCurveBinding.FloatCurve(paths[i], typeof(SkinnedMeshRenderer), shape);
                AnimationUtility.SetEditorCurve(open, binding, AnimationCurve.Constant(0f, PrimeSeconds, 0f));
                float at = (0.43f * i * BlinkPeriod / Math.Max(1, paths.Count) + 0.61f * i) % (BlinkPeriod - BlinkLength);
                AnimationUtility.SetEditorCurve(blink, binding, new AnimationCurve(
                    new Keyframe(0f, 0f), new Keyframe(at, 0f), new Keyframe(at + BlinkLength * 0.4f, 100f),
                    new Keyframe(at + BlinkLength, 0f), new Keyframe(BlinkPeriod, 0f)));
            }
            var settings = AnimationUtility.GetAnimationClipSettings(blink);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(blink, settings);
            var openState = machine.AddState("Open");
            openState.writeDefaultValues = false;
            openState.motion = SaveTemp(folder, open);
            var blinkState = machine.AddState("Blink");
            blinkState.writeDefaultValues = false;
            blinkState.motion = SaveTemp(folder, blink);
            machine.defaultState = gate ? openState : blinkState;
            if (gate)
            {
                var on = openState.AddTransition(blinkState);
                on.hasExitTime = false; on.duration = 0f;
                on.AddCondition(AnimatorConditionMode.IfNot, 0f, "EyeTrackingActive");
                var offT = blinkState.AddTransition(openState);
                offT.hasExitTime = false; offT.duration = 0f;
                offT.AddCondition(AnimatorConditionMode.If, 0f, "EyeTrackingActive");
            }
            blinkNote = $"{shape} x {paths.Count} puppets" + (gate ? " (off while EyeTrackingActive)" : "");
        }

        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();
        return $"[OCEchoFace] {Cfg.Label}: mirrored {curvesAdded} face curves into {clipsChanged} clips ({copied} copied from project assets)"
            + $" for {puppets.Count} puppets on {string.Join(", ", map.Keys)}; visemes: {visemeNote}; blink: {blinkNote}";
    }

    static bool IsTemp(string path) =>
        string.IsNullOrEmpty(path) || path.StartsWith("Packages/com.vrcfury.temp/", StringComparison.Ordinal)
        || path.StartsWith("Packages/nadena.dev.ndmf/__Generated/", StringComparison.Ordinal);

    static T Writable<T>(T asset, string folder, ref int copied) where T : UnityEngine.Object
    {
        if (IsTemp(AssetDatabase.GetAssetPath(asset))) return asset;
        var copy = UnityEngine.Object.Instantiate(asset);
        copy.name = asset.name;
        AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath(folder + "/EchoFace_" + Sanitize(asset.name) + ".asset"));
        copied++;
        return copy;
    }

    static string Sanitize(string name) => new string(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());

    static AnimationClip SaveTemp(string folder, AnimationClip clip)
    {
        AssetDatabase.CreateAsset(clip, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + Sanitize(clip.name) + ".anim"));
        return clip;
    }

    static AnimationClip VisemeClip(string name, List<string> paths, string[] shapes, string active)
    {
        var clip = new AnimationClip { name = name, frameRate = FrameRate };
        foreach (string path in paths)
        foreach (string shape in shapes)
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), "blendShape." + shape),
                AnimationCurve.Constant(0f, PrimeSeconds, shape == active ? 100f : 0f));
        return clip;
    }

    static void EnsureParameter(AnimatorController fx, string name, AnimatorControllerParameterType type)
    {
        if (!fx.parameters.Any(p => p.name == name)) fx.AddParameter(name, type);
    }

    static AnimatorStateMachine AddFaceLayer(AnimatorController fx, string name)
    {
        var machine = new AnimatorStateMachine { name = name, hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(machine, fx);
        fx.AddLayer(new AnimatorControllerLayer { name = name, defaultWeight = 1f, stateMachine = machine });
        return machine;
    }
}

public sealed class OCEchoFaceBuild : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99500;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        if (OCEcho.ConfigFor(avatarGameObject) == null) return true;
        string output = Environment.GetEnvironmentVariable("OC_ECHO_BUILD_OUT");
        try
        {
            string line = OCEcho.MirrorFace(avatarGameObject);
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-face.txt"), line + "\n");
            Debug.Log(line);
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-face.txt"), ex.ToString());
            return OCEcho.BuildFailed(ex);
        }
    }
}
