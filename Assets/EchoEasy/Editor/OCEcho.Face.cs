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
        var puppetFace = new Dictionary<(string id, string face), string>();
        var puppets = new List<Transform>();
        var stillFaces = new HashSet<string>();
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
                        if (Cfg.FromTool) { stillFaces.Add(facePath); continue; }
                        throw Failed($"puppet {id} face mesh {facePath} is not the same source mesh as the wearer's");
                    }
                    smr.sharedMesh = face.sharedMesh;
                }
                TakeWeights(smr, face);
                if (!map.TryGetValue(facePath, out var list)) map[facePath] = list = new List<string>();
                list.Add(PathOf(root, copy));
                puppetFace[(id, facePath)] = PathOf(root, copy);
            }
        }

        if (stillFaces.Count > 0)
            Debug.LogWarning($"[OCEcho] {Cfg.Label}: the clones' face does not move: another tool changed your face mesh during the build and the clones' copy no longer matches it ({string.Join(", ", stillFaces)})");

        string stillNote = null;
        var stillIds = Cfg.Kind == EchoKind.Still ? PuppetIds.Where(id => id != LiveId).ToArray() : new string[0];
        bool hasVisemes = descriptor.lipSync == VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShape && descriptor.VisemeSkinnedMesh
            && descriptor.VisemeSkinnedMesh.sharedMesh && map.ContainsKey(PathOf(root, descriptor.VisemeSkinnedMesh.transform))
            && descriptor.VisemeBlendShapes != null && descriptor.VisemeBlendShapes.Length > 0;
        if (stillIds.Length > 0)
        {
            var movesWithFace = Cfg.EveryOutfit ? ShapesOnlyWithFace(fx, map.Keys) : new HashSet<(string, string)>();
            stillNote = AddStillFaces(fx, folder, stillIds, map, (id, face) => puppetFace.TryGetValue((id, face), out var p) ? p : null, hasVisemes,
                (id, b) =>
                {
                    if (!movesWithFace.Contains((b.path, b.propertyName))) return null;
                    var other = root.Find(b.path);
                    var copy = other ? FindIn(puppets[Array.IndexOf(PuppetIds.ToArray(), id)], root, other) : null;
                    return copy && copy.GetComponent<SkinnedMeshRenderer>() ? PathOf(root, copy) : null;
                });
            var stillPaths = new HashSet<string>(stillIds.SelectMany(id => map.Keys.Select(face => puppetFace.TryGetValue((id, face), out var p) ? p : null)).Where(p => p != null));
            foreach (var key in map.Keys.ToArray())
            {
                map[key] = map[key].Where(p => !stillPaths.Contains(p)).ToList();
                if (map[key].Count == 0) map.Remove(key);
            }
        }

        faceFile = null;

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
        SaveCopies();

        string visemeNote = "none";
        var face0 = descriptor.VisemeSkinnedMesh;
        if (hasVisemes)
        {
            var names = descriptor.VisemeBlendShapes;
            var shapes = names.Where(n => !string.IsNullOrEmpty(n) && face0.sharedMesh.GetBlendShapeIndex(n) >= 0).Distinct().ToArray();
            EnsureParameter(fx, "Viseme", AnimatorControllerParameterType.Int);
            bool gate = fx.parameters.Any(p => p.name == "VisemesEnable" && p.type == AnimatorControllerParameterType.Bool);
            bool AsFloat(string name) => fx.parameters.Any(p => p.name == name && p.type == AnimatorControllerParameterType.Float);
            void VisemeLayer(string layerName, List<string> paths, string viseme, string enable)
            {
                var machine = AddFaceLayer(fx, layerName);
                var off = machine.AddState("Off");
                off.writeDefaultValues = false;
                off.motion = SaveFaceClip(folder, VisemeClip("EchoViseme_Off", paths, shapes, null));
                machine.defaultState = off;
                for (int i = 0; i < names.Length && i < 15; i++)
                {
                    var state = machine.AddState("V" + i.ToString("D2"));
                    state.writeDefaultValues = false;
                    state.motion = SaveFaceClip(folder, VisemeClip("EchoViseme_" + i, paths, shapes, names[i]));
                    var t = machine.AddAnyStateTransition(state);
                    t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.06f; t.canTransitionToSelf = false;
                    if (AsFloat(viseme)) { t.AddCondition(AnimatorConditionMode.Greater, i - 0.5f, viseme); t.AddCondition(AnimatorConditionMode.Less, i + 0.5f, viseme); }
                    else t.AddCondition(AnimatorConditionMode.Equals, i, viseme);
                    if (gate) t.AddCondition(AnimatorConditionMode.If, 0f, enable);
                }
                if (gate)
                {
                    var t = machine.AddAnyStateTransition(off);
                    t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.06f; t.canTransitionToSelf = false;
                    t.AddCondition(AnimatorConditionMode.IfNot, 0f, enable);
                }
            }
            string facePath0 = PathOf(root, face0.transform);
            var notes = new List<string>();
            if (map.TryGetValue(facePath0, out var visemePaths))
            {
                VisemeLayer("OCEcho Face Visemes", visemePaths, "Viseme", "VisemesEnable");
                notes.Add($"{names.Length} visemes / {shapes.Length} shapes x {visemePaths.Count} puppets" + (gate ? " (gated by VisemesEnable)" : ""));
            }
            int frozen = 0;
            foreach (string id in stillIds)
                if (puppetFace.TryGetValue((id, facePath0), out var stillPath) && fx.parameters.Any(p => p.name == StillParam(id, "Viseme")))
                {
                    VisemeLayer("OCEcho Face Visemes " + id, new List<string> { stillPath }, StillParam(id, "Viseme"), StillParam(id, "VisemesEnable"));
                    frozen++;
                }
            if (frozen > 0) notes.Add($"{frozen} still clones hold theirs");
            if (notes.Count > 0) visemeNote = string.Join("; ", notes);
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
            openState.motion = SaveFaceClip(folder, open);
            var blinkState = machine.AddState("Blink");
            blinkState.writeDefaultValues = false;
            blinkState.motion = SaveFaceClip(folder, blink);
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

        if (faceFile) { EditorUtility.SetDirty(faceFile); AssetDatabase.SaveAssetIfDirty(faceFile); faceFile = null; }
        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();
        return $"[OCEchoFace] {Cfg.Label}: mirrored {curvesAdded} face curves into {clipsChanged} clips ({copied} copied from project assets)"
            + $" for {puppets.Count - stillIds.Length} puppets on {string.Join(", ", map.Keys)}; visemes: {visemeNote}; blink: {blinkNote}"
            + (stillNote != null ? "; " + stillNote : "");
    }

    static bool IsTemp(string path) =>
        string.IsNullOrEmpty(path) || path.StartsWith("Packages/com.vrcfury.temp/", StringComparison.Ordinal)
        || path.StartsWith("Packages/nadena.dev.ndmf/__Generated/", StringComparison.Ordinal);

    static T Writable<T>(T asset, string folder, ref int copied) where T : UnityEngine.Object
    {
        string current = AssetDatabase.GetAssetPath(asset);
        if (IsTemp(current)) { if (!string.IsNullOrEmpty(current)) editedInPlace.Add(asset); return asset; }
        var copy = asset is BlendTree tree ? (T)(UnityEngine.Object)TreeCopy(tree) : UnityEngine.Object.Instantiate(asset);
        copy.name = asset.name;
        unsavedCopies.Add((copy, folder + "/EchoFace_" + Sanitize(asset.name) + ".asset"));
        copied++;
        return copy;
    }

    static BlendTree TreeCopy(BlendTree tree)
    {
        var copy = new BlendTree();
        EditorUtility.CopySerialized(tree, copy);
        return copy;
    }

    static readonly List<(UnityEngine.Object copy, string path)> unsavedCopies = new List<(UnityEngine.Object, string)>();
    static readonly HashSet<UnityEngine.Object> editedInPlace = new HashSet<UnityEngine.Object>();

    static void SaveCopies()
    {
        if (unsavedCopies.Count > 0)
            SaveNow(editedInPlace.OfType<AnimationClip>().Where(c => c && AssetDatabase.IsMainAsset(c)));
        editedInPlace.Clear();
        foreach (var (copy, path) in unsavedCopies)
            if (copy) AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath(path));
        unsavedCopies.Clear();
    }

    static void SaveNow(IEnumerable<UnityEngine.Object> assets)
    {
        var list = assets.Where(a => a).ToArray();
        foreach (var asset in list) EditorUtility.SetDirty(asset);
        AssetDatabase.StartAssetEditing();
        try { foreach (var asset in list) AssetDatabase.SaveAssetIfDirty(asset); }
        finally { AssetDatabase.StopAssetEditing(); }
    }

    static string Sanitize(string name)
    {
        string safe = new string(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());
        if (safe.Length <= 64) return safe;
        uint hash = 2166136261;
        foreach (char c in name) hash = (hash ^ c) * 16777619;
        return safe.Substring(0, 55) + "_" + hash.ToString("x8");
    }

    static AnimationClip faceFile;
    static AnimationClip SaveFaceClip(string folder, AnimationClip clip)
    {
        if (!faceFile)
        {
            faceFile = new AnimationClip { name = "EchoFaceClips" };
            AssetDatabase.CreateAsset(faceFile, AssetDatabase.GenerateUniqueAssetPath(folder + "/EchoFaceClips.asset"));
        }
        AssetDatabase.AddObjectToAsset(clip, faceFile);
        return clip;
    }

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
