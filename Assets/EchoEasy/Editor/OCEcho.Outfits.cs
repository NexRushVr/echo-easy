using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

public static partial class OCEcho
{
    internal const string OutfitTag = "[OCEchoOutfits]", OutfitToggleTag = "[OCEchoOutfitToggles]";

    sealed class OutfitScan
    {
        public Transform Puppet, PuppetArmature;
        public List<(SkinnedMeshRenderer puppet, SkinnedMeshRenderer wearer)> Unlinked = new List<(SkinnedMeshRenderer, SkinnedMeshRenderer)>();
        public List<(SkinnedMeshRenderer puppet, string why)> Unmatched = new List<(SkinnedMeshRenderer, string)>();
    }

    static List<OutfitScan> ScanOutfits(Transform root)
    {
        var scans = new List<OutfitScan>();
        if (Cfg.ForeignBody) return scans;
        var animator = root.GetComponent<Animator>();
        var hips = animator ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        if (!hips) return scans;
        var armature = hips; while (armature.parent && armature.parent != root) armature = armature.parent;
        if (armature.parent != root) return scans;
        string armaturePath = PathOf(root, armature);
        var anchors = PuppetIds.Select(id => FindAnchor(root, id)).Where(a => a).ToArray();
        var wearerSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(s => !anchors.Any(a => s.transform.IsChildOf(a))).ToArray();
        var wearerByPath = wearerSkins.GroupBy(s => PathOf(root, s.transform)).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
        foreach (string id in PuppetIds)
        {
            var anchor = FindAnchor(root, id);
            var puppet = anchor ? anchor.Find(Prefix(id) + "PuppetAnchor/Puppet") : null;
            if (!puppet) throw Failed("puppet missing for clone " + id);
            var scan = new OutfitScan { Puppet = puppet, PuppetArmature = puppet.Find(armaturePath) };
            scans.Add(scan);
            if (!scan.PuppetArmature) continue;
            foreach (var skin in puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!skin.sharedMesh) continue;
                if (skin.bones.All(b => !b || b.IsChildOf(scan.PuppetArmature))) continue;
                string path = PathOf(puppet, skin.transform);
                if (!wearerByPath.TryGetValue(path, out var wearer))
                {
                    var same = wearerSkins.Where(w => w.name == skin.name && w.sharedMesh && skin.sharedMesh
                        && w.sharedMesh.vertexCount == skin.sharedMesh.vertexCount
                        && !puppet.Find(PathOf(root, w.transform))).ToArray();
                    if (same.Length != 1) { scan.Unmatched.Add((skin, path + (same.Length == 0 ? " (no wearer mesh at that path)" : " (several wearer meshes could be it)"))); continue; }
                    wearer = same[0];
                }
                if (Mirrors(root, puppet, skin, wearer)) continue;
                scan.Unlinked.Add((skin, wearer));
            }
        }
        return scans;
    }

    static bool Mirrors(Transform root, Transform puppet, SkinnedMeshRenderer skin, SkinnedMeshRenderer wearer)
    {
        if (skin.bones.Length != wearer.bones.Length) return false;
        for (int i = 0; i < skin.bones.Length; i++)
        {
            var w = wearer.bones[i];
            if (!w) { if (skin.bones[i]) return false; continue; }
            if (!w.IsChildOf(root) || skin.bones[i] != FindIn(puppet, root, w)) return false;
        }
        return true;
    }

    static Transform FindIn(Transform puppet, Transform root, Transform wearer)
    {
        if (wearer == root) return puppet;
        var parent = FindIn(puppet, root, wearer.parent);
        return parent ? parent.Find(wearer.name) : null;
    }

    static Transform CopyInto(Transform puppet, Transform root, Transform wearer, ref int created)
    {
        if (wearer == root) return puppet;
        var parent = CopyInto(puppet, root, wearer.parent, ref created);
        var existing = parent.Find(wearer.name);
        if (existing) return existing;
        var copy = Child(parent, wearer.name);
        copy.localPosition = wearer.localPosition;
        copy.localRotation = wearer.localRotation;
        copy.localScale = wearer.localScale;
        copy.gameObject.layer = wearer.gameObject.layer;
        copy.gameObject.SetActive(wearer.gameObject.activeSelf);
        created++;
        return copy;
    }

    internal static string LinkOutfits(GameObject avatar)
    {
        Configure(ConfigFor(avatar));
        var root = avatar.transform;
        if (Cfg.ForeignBody) return $"{OutfitTag} {Cfg.Label}: clone body {Cfg.BodyRoot} - its clothes are copied as they are in the scene";
        int linked = 0, created = 0, removed = 0;
        var notes = new List<string>();
        foreach (var scan in ScanOutfits(root))
        {
            var stale = new HashSet<Transform>();
            foreach (var (skin, wearer) in scan.Unlinked)
            {
                if (!wearer.sharedMesh || wearer.bones.Any(b => b && !b.IsChildOf(root)) || (wearer.rootBone && !wearer.rootBone.IsChildOf(root)))
                {
                    scan.Unmatched.Add((skin, PathOf(scan.Puppet, skin.transform) + " (the wearer's mesh has no mesh or bones outside the avatar)"));
                    continue;
                }
                foreach (var b in skin.bones) if (b) stale.Add(b);
                if (skin.rootBone) stale.Add(skin.rootBone);
                var materials = skin.sharedMaterials;
                skin.sharedMesh = wearer.sharedMesh;
                skin.bones = wearer.bones.Select(b => b ? CopyInto(scan.Puppet, root, b, ref created) : null).ToArray();
                skin.rootBone = wearer.rootBone ? CopyInto(scan.Puppet, root, wearer.rootBone, ref created) : null;
                skin.localBounds = wearer.localBounds;
                skin.sharedMaterials = materials.Length == wearer.sharedMaterials.Length ? materials : wearer.sharedMaterials;
                for (int i = 0; i < wearer.sharedMesh.blendShapeCount; i++) skin.SetBlendShapeWeight(i, wearer.GetBlendShapeWeight(i));
                linked++;
            }
            foreach (var (skin, why) in scan.Unmatched)
            {
                if (!skin.sharedMesh) continue;
                skin.sharedMesh = null;
                skin.sharedMaterials = new Material[0];
                notes.Add(why);
            }
            removed += RemoveUnusedBones(scan.Puppet, stale);
        }
        string line = $"{OutfitTag} {Cfg.Label}: {linked} clone clothes meshes moved onto the clone body ({created} merged bones copied,"
            + $" {removed} unused clothes bones removed)";
        return notes.Count == 0 ? line : line + "; left off the clones (their bones could not be matched): " + string.Join("; ", notes.Distinct());
    }

    static int RemoveUnusedBones(Transform puppet, HashSet<Transform> candidates)
    {
        var used = new HashSet<Transform>();
        foreach (var skin in puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            foreach (var b in skin.bones) if (b) used.Add(b);
            if (skin.rootBone) used.Add(skin.rootBone);
            if (skin.probeAnchor) used.Add(skin.probeAnchor);
        }
        foreach (var chain in puppet.GetComponentsInChildren<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>(true))
        {
            if (chain.rootTransform) used.Add(chain.rootTransform);
            if (chain.ignoreTransforms != null) foreach (var t in chain.ignoreTransforms) if (t) used.Add(t);
        }
        foreach (var constraint in puppet.GetComponentsInChildren<VRC.Dynamics.VRCConstraintBase>(true))
        {
            if (constraint.TargetTransform) used.Add(constraint.TargetTransform);
            for (int i = 0; i < constraint.Sources.Count; i++) if (constraint.Sources[i].SourceTransform) used.Add(constraint.Sources[i].SourceTransform);
        }
        bool Free(Transform t) => t.GetComponentsInChildren<Transform>(true).All(x => !used.Contains(x)
            && x.GetComponents<Component>().All(c => c is Transform));
        int removed = 0;
        foreach (var bone in candidates)
        {
            if (!bone || used.Contains(bone) || !bone.IsChildOf(puppet) || bone == puppet || !Free(bone)) continue;
            var top = bone;
            while (top.parent && top.parent != puppet && Free(top.parent)) top = top.parent;
            removed += top.GetComponentsInChildren<Transform>(true).Length;
            UnityEngine.Object.DestroyImmediate(top.gameObject);
        }
        return removed;
    }

    static bool IsPlugMesh(SkinnedMeshRenderer r, Transform armature, Transform[] plugs) =>
        plugs.Any(p => r.transform == p || r.transform.IsChildOf(p))
        || r.bones.Any(b => b && plugs.Any(p => p == b || b.IsChildOf(p) || (p.IsChildOf(b) && !b.IsChildOf(armature))));

    internal static string MirrorOutfitToggles(GameObject avatar)
    {
        Configure(ConfigFor(avatar));
        var root = avatar.transform;
        if (!Cfg.EveryOutfit) return $"{OutfitToggleTag} {Cfg.Label}: clones keep the outfit they were added with (every outfit is off)";
        if (Cfg.ForeignBody) return $"{OutfitToggleTag} {Cfg.Label}: clone body {Cfg.BodyRoot ?? Cfg.BodyName} does not switch outfits with you";
        var descriptor = avatar.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
        var fx = descriptor ? descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX).animatorController
            as UnityEditor.Animations.AnimatorController : null;
        if (!fx) throw Failed("compiled FX controller is missing");
        if (!IsTemp(AssetDatabase.GetAssetPath(fx))) throw Failed("FX controller is a project asset (" + AssetDatabase.GetAssetPath(fx) + "), refusing to edit it");
        string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(fx)).Replace('\\', '/');
        var puppets = PuppetIds.Select(id => FindAnchor(root, id)).Select((a, i) => a ? a.Find(Prefix(PuppetIds.ElementAt(i)) + "PuppetAnchor/Puppet") : null).ToArray();
        if (puppets.Any(p => !p)) throw Failed("a puppet is missing");
        var anchors = PuppetIds.Select(id => FindAnchor(root, id)).ToArray();
        var echoRoots = EchoObjects(root).ToArray();
        var inRig = new Dictionary<Transform, bool>();
        bool InRig(Transform t)
        {
            if (!inRig.TryGetValue(t, out bool r)) inRig[t] = r = anchors.Any(a => a && t.IsChildOf(a)) || echoRoots.Any(e => t.IsChildOf(e));
            return r;
        }
        var taken = new HashSet<string>(fx.animationClips.Where(c => c).SelectMany(AnimationUtility.GetCurveBindings)
            .Where(b => b.type == typeof(GameObject) && b.propertyName == "m_IsActive").Select(b => b.path));
        var map = new Dictionary<string, List<string>>();
        int rendererToggles = 0;
        List<string> CopiesOf(string path)
        {
            if (map.TryGetValue(path, out var list)) return list;
            list = new List<string>();
            var wearer = string.IsNullOrEmpty(path) ? null : root.Find(path);
            if (wearer && !InRig(wearer))
                foreach (var puppet in puppets)
                {
                    var copy = FindIn(puppet, root, wearer);
                    if (copy && !taken.Contains(PathOf(root, copy)) && !copy.GetComponent<VRC.Dynamics.VRCConstraintBase>()) list.Add(PathOf(root, copy));
                }
            return map[path] = list;
        }
        var done = new Dictionary<Motion, Motion>();
        var edited = new HashSet<UnityEngine.Object>();
        int clipsChanged = 0, curvesAdded = 0, copied = 0;
        Motion Process(Motion motion)
        {
            if (!motion) return motion;
            if (done.TryGetValue(motion, out var result)) return result;
            result = motion;
            if (motion is AnimationClip clip)
            {
                var all = AnimationUtility.GetCurveBindings(clip);
                rendererToggles += all.Count(b => b.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(b.type) && !InRig(root.Find(b.path) ?? root));
                var bindings = all.Where(b => b.type == typeof(GameObject) && b.propertyName == "m_IsActive" && CopiesOf(b.path).Count > 0).ToArray();
                if (bindings.Length > 0)
                {
                    var target = Writable(clip, folder, ref copied);
                    var newBindings = new List<EditorCurveBinding>();
                    var newCurves = new List<AnimationCurve>();
                    foreach (var binding in bindings)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, binding);
                        foreach (string copyPath in CopiesOf(binding.path))
                        {
                            newBindings.Add(EditorCurveBinding.FloatCurve(copyPath, typeof(GameObject), "m_IsActive"));
                            newCurves.Add(curve);
                        }
                    }
                    AnimationUtility.SetEditorCurves(target, newBindings.ToArray(), newCurves.ToArray());
                    edited.Add(target);
                    clipsChanged++;
                    curvesAdded += newBindings.Count;
                    result = target;
                }
            }
            else if (motion is UnityEditor.Animations.BlendTree tree)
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
                    var target = (UnityEditor.Animations.BlendTree)Writable(tree, folder, ref copied);
                    target.children = children;
                    edited.Add(target);
                    result = target;
                }
            }
            done[motion] = result;
            return result;
        }
        void Walk(UnityEditor.Animations.AnimatorStateMachine machine)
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
        EditorUtility.SetDirty(fx);
        foreach (var asset in edited) { EditorUtility.SetDirty(asset); AssetDatabase.SaveAssetIfDirty(asset); }
        AssetDatabase.SaveAssetIfDirty(fx);

        var switched = new HashSet<string>(fx.animationClips.Where(c => c).SelectMany(AnimationUtility.GetCurveBindings)
            .Where(b => b.type == typeof(GameObject) && b.propertyName == "m_IsActive").Select(b => b.path));
        int dropped = 0;
        foreach (var puppet in puppets)
            foreach (var skin in puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                bool off = false, canSwitch = false;
                for (var t = skin.transform; t && t != puppet; t = t.parent)
                {
                    off |= !t.gameObject.activeSelf;
                    canSwitch |= switched.Contains(PathOf(root, t));
                }
                if (!off || canSwitch || !skin.sharedMesh) continue;
                skin.sharedMesh = null;
                skin.sharedMaterials = new Material[0];
                dropped++;
            }
        return $"{OutfitToggleTag} {Cfg.Label}: clones switch outfits with you - {curvesAdded} object toggle curves mirrored in {clipsChanged} clips"
            + $" ({copied} copied first), {dropped} clone meshes that nothing switches on left out"
            + (rendererToggles > 0 ? $"; {rendererToggles} renderer on/off curves not mirrored (clones show and hide with their own)" : "");
    }

    internal static string[] OutfitsLeftBehind(Transform root) =>
        ScanOutfits(root).SelectMany(s => s.Unlinked.Select(u => PathOf(root, u.puppet.transform))).ToArray();
}

public sealed class OCEchoOutfitToggleBuild : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99650;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        if (OCEcho.ConfigFor(avatarGameObject) == null) return true;
        try
        {
            Debug.Log(OCEcho.MirrorOutfitToggles(avatarGameObject));
            return true;
        }
        catch (Exception ex)
        {
            return OCEcho.BuildFailed(ex);
        }
    }
}

public sealed class OCEchoOutfitBuild : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99450;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        if (OCEcho.ConfigFor(avatarGameObject) == null) return true;
        string output = Environment.GetEnvironmentVariable("OC_ECHO_BUILD_OUT");
        try
        {
            string line = OCEcho.LinkOutfits(avatarGameObject);
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-outfits.txt"), line + "\n");
            Debug.Log(line);
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-outfits.txt"), ex.ToString());
            return OCEcho.BuildFailed(ex);
        }
    }
}
