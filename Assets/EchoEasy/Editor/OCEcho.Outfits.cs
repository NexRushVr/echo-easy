using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;

public static partial class OCEcho
{
    internal const string OutfitTag = "[OCEchoOutfits]", OutfitToggleTag = "[OCEchoOutfitToggles]";

    sealed class OutfitScan
    {
        public Transform Puppet, PuppetArmature;
        public List<(SkinnedMeshRenderer puppet, SkinnedMeshRenderer wearer)> Unlinked = new List<(SkinnedMeshRenderer, SkinnedMeshRenderer)>();
        public List<(SkinnedMeshRenderer puppet, string why)> Unmatched = new List<(SkinnedMeshRenderer, string)>();
        public HashSet<SkinnedMeshRenderer> Rebuilt = new HashSet<SkinnedMeshRenderer>();
        public List<(SkinnedMeshRenderer puppet, SkinnedMeshRenderer wearer)> Moved = new List<(SkinnedMeshRenderer, SkinnedMeshRenderer)>();
    }

    static readonly Dictionary<SkinnedMeshRenderer, SkinnedMeshRenderer> wearerSkinOf = new Dictionary<SkinnedMeshRenderer, SkinnedMeshRenderer>();

    static readonly HashSet<Transform> hiddenAtStart = new HashSet<Transform>();

    internal static void RememberOutfits(GameObject avatar)
    {
        wearerSkinOf.Clear(); sceneLooks.Clear(); cloneBoneOf.Clear(); merges.Clear(); refusedMerges.Clear(); offInScene.Clear(); hiddenAtStart.Clear();
        var config = ConfigFor(avatar);
        if (config == null) return;
        Configure(config);
        hiddenAtStart.UnionWith(Cfg.HideObjects.Where(h => h).SelectMany(h => h.GetComponentsInChildren<Transform>(true)));
        if (Cfg.ForeignBody) return;
        var root = avatar.transform;
        foreach (string id in PuppetIds)
        {
            var anchor = FindAnchor(root, id);
            var puppet = anchor ? anchor.Find(Prefix(id) + "PuppetAnchor/Puppet") : null;
            if (!puppet) continue;
            cloneBoneOf[puppet] = CopiesByWearer(puppet, root);
            foreach (var skin in puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var wearer = FindIn(root, puppet, skin.transform);
                var wearerSkin = wearer ? wearer.GetComponent<SkinnedMeshRenderer>() : null;
                if (wearerSkin && InPortalRig(wearer, root)) { skin.sharedMesh = null; skin.sharedMaterials = new Material[0]; continue; }
                if (wearerSkin && (KeptOutOfUpload(wearer, root) || Cfg.HideObjects.Any(h => h && wearer.IsChildOf(h.transform))))
                {
                    if (!HasTwin(wearer, root) && FindIn(puppet, root, wearer) == skin.transform) { skin.sharedMesh = null; skin.sharedMaterials = new Material[0]; }
                    continue;
                }
                if (wearerSkin && FindIn(puppet, root, wearer) == skin.transform) { wearerSkinOf[skin] = wearerSkin; sceneLooks[skin] = CompareLook(skin, wearerSkin); if (!wearerSkin.enabled && !skin.gameObject.activeSelf && wearer.gameObject.activeSelf) offInScene.Add(skin); }
            }
        }
        RememberMerges(root);
    }

    static HashSet<SkinnedMeshRenderer> SwitchedRenderers(GameObject root)
    {
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        var clips = !descriptor ? new AnimationClip[0] : descriptor.baseAnimationLayers.Where(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX && l.animatorController)
            .SelectMany(l => l.animatorController.animationClips).Where(c => c).Distinct().ToArray();
        return new HashSet<SkinnedMeshRenderer>(clips.SelectMany(AnimationUtility.GetCurveBindings).Where(b => b.type == typeof(SkinnedMeshRenderer) && b.propertyName == "m_Enabled")
            .Select(b => b.path).Distinct().Select(p => root.transform.Find(p)).Where(t => t && t.gameObject.activeSelf && t.childCount == 0)
            .Select(t => t.GetComponent<SkinnedMeshRenderer>()).Where(r => r && !r.enabled && r.GetComponents<Component>().All(c => c is Transform || c == r)));
    }

    static readonly HashSet<SkinnedMeshRenderer> offInScene = new HashSet<SkinnedMeshRenderer>();

    internal static bool InPortalRig(Transform t, Transform root)
    {
        while (t && t.parent && t.parent != root) t = t.parent;
        return t && t.parent == root && t.name == "Portal" && (t.Find("PortalA") || t.Find("PortalB"));
    }

    sealed class MergeNote
    {
        public Transform Puppet;
        public SkinnedMeshRenderer Target;
        public bool Refused;
        public MeshRenderer[] KeptOff;
        public List<(SkinnedMeshRenderer source, SkinnedMeshRenderer copy)> Parts = new List<(SkinnedMeshRenderer, SkinnedMeshRenderer)>();
    }
    static readonly List<MergeNote> merges = new List<MergeNote>();
    static readonly HashSet<SkinnedMeshRenderer> refusedMerges = new HashSet<SkinnedMeshRenderer>();

    static void RememberMerges(Transform root)
    {
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        var faces = !descriptor ? new SkinnedMeshRenderer[0] : new[] { descriptor.VisemeSkinnedMesh, descriptor.customEyeLookSettings.eyelidsSkinnedMesh };
        foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!component || component.GetType().FullName != "Anatawa12.AvatarOptimizer.MergeSkinnedMesh") continue;
            var target = component.GetComponent<SkinnedMeshRenderer>();
            SkinnedMeshRenderer[] sources; MeshRenderer[] plain;
            try { sources = Merged<SkinnedMeshRenderer>(component, "renderersSet").Where(s => s != target).ToArray(); plain = Merged<MeshRenderer>(component, "staticRenderersSet"); }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Echo Easy] could not read what '{component.name}' (AAO Merge Skinned Mesh) merges, so the clones keep their own meshes there: {ex.GetBaseException().Message}");
                continue;
            }
            if (!target || sources.Length == 0 || sources.Any(s => faces.Contains(s))) continue;
            bool Hidden(Component c) => Cfg.HideObjects.Any(h => h && c.transform.IsChildOf(h.transform));
            var keptOff = plain.Where(p => Hidden(p) || (!Cfg.EveryOutfit && !(p.enabled && p.gameObject.activeInHierarchy))).ToArray();
            foreach (var puppet in cloneBoneOf.Keys)
                merges.Add(new MergeNote
                {
                    Puppet = puppet, Target = target, Refused = Hidden(target), KeptOff = keptOff,
                    Parts = sources.Select(s => (s, wearerSkinOf.FirstOrDefault(w => w.Value == s && w.Key && w.Key.transform.IsChildOf(puppet)).Key)).ToList()
                });
        }
        if (!Cfg.EveryOutfit)
            merges.RemoveAll(m => m.Parts.Any(p => p.copy && sceneLooks[p.copy].SameMesh && Enumerable.Range(0, p.source.sharedMesh ? p.source.sharedMesh.blendShapeCount : 0)
                .Any(i => Mathf.Abs(p.copy.GetBlendShapeWeight(i) - p.source.GetBlendShapeWeight(i)) > 0.01f)));
    }

    static T[] Merged<T>(MonoBehaviour component, string field) where T : Component
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var set = component.GetType().GetField(field, any)?.GetValue(component) ?? throw new MissingFieldException(field);
        var list = set.GetType().GetMethod("GetAsList", any, null, Type.EmptyTypes, null) ?? throw new MissingMethodException("GetAsList");
        return ((IEnumerable<T>)list.Invoke(set, null)).Where(r => r).ToArray();
    }

    static int TakeMerged(Transform root, Dictionary<string, string> newPaths, ref int created, ref int removed)
    {
        int taken = 0;
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        var fx = merges.Count == 0 || !descriptor ? null : descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
        var curves = !fx ? new EditorCurveBinding[0] : fx.animationClips.Where(c => c).Distinct().SelectMany(AnimationUtility.GetCurveBindings).Distinct().ToArray();
        foreach (var note in merges)
        {
            var target = note.Target;
            var gone = note.Parts.Where(p => !p.source).ToArray();
            if (!target || !target.sharedMesh || !note.Puppet || gone.Length == 0) continue;
            var old = wearerSkinOf.FirstOrDefault(w => w.Value == target && w.Key && w.Key.transform.IsChildOf(note.Puppet)).Key;
            if (note.Refused || note.KeptOff.Any(p => !p) || gone.Any(p => !p.copy))
            {
                refusedMerges.Add(target);
                if (old) { old.sharedMesh = null; old.sharedMaterials = new Material[0]; }
                continue;
            }
            if (gone.Any(p => !p.copy.sharedMesh || !sceneLooks.TryGetValue(p.copy, out var look) || !look.SameMesh || look.OwnSlots.Count > 0)) continue;
            if (target.sharedMaterials.Any(m => IsSpsMaterial(m) || IsTpsMaterial(m))) continue;
            string targetPath = PathOf(root, target.transform);
            var place = FindIn(note.Puppet, root, target.transform);
            if ((!target.enabled || curves.Any(b => b.path == targetPath && b.propertyName == "m_Enabled" && b.type == typeof(SkinnedMeshRenderer)))
                && ((place && place.childCount > 0) || !target.gameObject.activeSelf || HasTwin(target.transform, root)
                    || curves.Any(b => b.path == targetPath && b.type == typeof(GameObject) && b.propertyName == "m_IsActive"))) continue;
            if (target.bones.Any(b => b && !b.IsChildOf(root)) || (target.rootBone && !target.rootBone.IsChildOf(root))) continue;
            var armature = note.Puppet.Find(ArmatureNameOf(root));
            var known = cloneBoneOf[note.Puppet];
            Transform Own(Transform b) => known.TryGetValue(b, out var own) && own && armature && own.IsChildOf(armature) ? own : null;
            if (target.bones.Any(b => b && !Own(b) && UnderNewConstraint(b, t => Own(t)))) continue;
            bool Unclear(Transform b)
            {
                for (; b && b != root && b.parent && !Own(b); b = b.parent)
                    foreach (Transform other in b.parent) if (other != b && other.name == b.name) return true;
                return false;
            }
            if (target.bones.Any(Unclear) || Unclear(target.rootBone)) continue;
            int made = created;
            Transform Bone(Transform b)
            {
                if (!b) return null;
                if (b == root) return note.Puppet;
                var own = Own(b);
                if (own) return own;
                var parent = Bone(b.parent);
                return ChildNamed(parent, b.name) ?? CopyUnder(parent, note.Puppet, b, ref made);
            }
            var stale = new HashSet<Transform>();
            foreach (var (_, copy) in gone)
            {
                foreach (var b in copy.bones) if (b) stale.Add(b);
                if (copy.rootBone) stale.Add(copy.rootBone);
                stale.Add(copy.transform);
            }
            string before = PathOf(root, gone[0].copy.transform);
            if (old) { wearerSkinOf.Remove(old); sceneLooks.Remove(old); UnityEngine.Object.DestroyImmediate(old); }
            var host = MoveSkin(note.Puppet, root, gone[0].copy, target, ref made);
            if (!host) continue;
            newPaths[before] = PathOf(root, host.transform);
            host.sharedMesh = target.sharedMesh;
            host.bones = target.bones.Select(Bone).ToArray();
            host.rootBone = Bone(target.rootBone);
            host.localBounds = target.localBounds;
            host.sharedMaterials = target.sharedMaterials;
            for (int i = 0; i < target.sharedMesh.blendShapeCount; i++) host.SetBlendShapeWeight(i, target.GetBlendShapeWeight(i));
            sceneLooks[host] = CompareLook(host, target);
            if (target.enabled || curves.Any(b => b.path == targetPath && b.propertyName == "m_Enabled" && b.type == typeof(SkinnedMeshRenderer))) offInScene.Remove(host);
            else offInScene.Add(host);
            foreach (var (_, copy) in gone.Skip(1)) { copy.sharedMesh = null; copy.sharedMaterials = new Material[0]; wearerSkinOf.Remove(copy); }
            created = made;
            removed += RemoveUnusedBones(note.Puppet, stale);
            taken++;
        }
        merges.Clear();
        return taken;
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
                bool boneless = !skin.bones.Any(b => b);
                string path = PathOf(puppet, skin.transform);
                if (!wearerSkinOf.TryGetValue(skin, out var wearer) || !wearer || !wearer.sharedMesh || !wearer.transform.IsChildOf(root))
                    wearerByPath.TryGetValue(path, out wearer);
                if (wearer && PathOf(root, wearer.transform) != path) scan.Moved.Add((skin, wearer));
                if (boneless) continue;
                if (skin.bones.All(b => !b || b.IsChildOf(scan.PuppetArmature)))
                {
                    if (wearer && PathOf(root, wearer.transform) == path && RebuiltInBuild(root, puppet, skin, wearer)) { scan.Unlinked.Add((skin, wearer)); scan.Rebuilt.Add(skin); }
                    continue;
                }
                if (!wearer)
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

    static bool RebuiltInBuild(Transform root, Transform puppet, SkinnedMeshRenderer skin, SkinnedMeshRenderer wearer)
    {
        if (!sceneLooks.TryGetValue(skin, out var look) || !look.SameMesh || !wearer.sharedMesh || refusedMerges.Contains(wearer)) return false;
        if (wearer.sharedMaterials.Any(m => IsSpsMaterial(m) || IsTpsMaterial(m))) return false;
        Transform[] mine = skin.bones, yours = wearer.bones;
        if (yours.Any(b => b && !b.IsChildOf(root)) || (wearer.rootBone && !wearer.rootBone.IsChildOf(root))) return false;
        if (!cloneBoneOf.TryGetValue(puppet, out var known)) return false;
        if (yours.Any(b => b && !known.ContainsKey(b) && UnderNewConstraint(b, t => known.ContainsKey(t)))) return false;
        return skin.sharedMesh.vertexCount != wearer.sharedMesh.vertexCount || mine.Length != yours.Length || yours.Any(b => b && !known.ContainsKey(b));
    }

    static readonly Dictionary<Transform, Dictionary<Transform, Transform>> cloneBoneOf = new Dictionary<Transform, Dictionary<Transform, Transform>>();

    static Dictionary<Transform, Transform> CopiesByWearer(Transform puppet, Transform root)
    {
        var found = new Dictionary<Transform, Transform> { { root, puppet } };
        void Walk(Transform copy, Transform wearer)
        {
            foreach (Transform child in copy)
            {
                var source = ChildNamed(wearer, child.name);
                if (!source || found.ContainsKey(source)) continue;
                found[source] = child;
                Walk(child, source);
            }
        }
        Walk(puppet, root);
        return found;
    }

    static Transform CloneBone(Transform puppet, Transform wearer, ref int created)
    {
        if (cloneBoneOf[puppet].TryGetValue(wearer, out var own) && own) return own;
        var parent = CloneBone(puppet, wearer.parent, ref created);
        return ChildNamed(parent, wearer.name) ?? CopyUnder(parent, puppet, wearer, ref created);
    }

    internal static bool KeptOutOfUpload(Transform t, Transform root)
    {
        for (; t && t != root; t = t.parent)
            if (t.CompareTag("EditorOnly") || t.GetComponents<MonoBehaviour>().Any(DeletesItself)) return true;
        return false;
    }

    static bool HasTwin(Transform t, Transform root)
    {
        for (; t && t != root && t.parent; t = t.parent)
            foreach (Transform other in t.parent) if (other != t && other.name == t.name) return true;
        return false;
    }

    static bool DeletesItself(MonoBehaviour component)
    {
        if (!component || component.GetType().FullName != "VF.Model.VRCFury") return false;
        bool Is(SerializedProperty p) => p != null && p.propertyType == SerializedPropertyType.ManagedReference
            && p.managedReferenceFullTypename.EndsWith("VF.Model.Feature.DeleteDuringUpload", StringComparison.Ordinal);
        using (var so = new SerializedObject(component))
        {
            if (Is(so.FindProperty("content"))) return true;
            var old = so.FindProperty("config.features");
            return old != null && old.isArray && Enumerable.Range(0, old.arraySize).Any(i => Is(old.GetArrayElementAtIndex(i)));
        }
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
        return parent ? ChildNamed(parent, wearer.name) : null;
    }

    static Transform ChildNamed(Transform parent, string name)
    {
        foreach (Transform child in parent) if (child.name == name) return child;
        return null;
    }

    static Transform CopyInto(Transform puppet, Transform root, Transform wearer, ref int created)
    {
        if (wearer == root) return puppet;
        var parent = CopyInto(puppet, root, wearer.parent, ref created);
        return ChildNamed(parent, wearer.name) ?? CopyUnder(parent, puppet, wearer, ref created);
    }

    static Transform CopyUnder(Transform parent, Transform puppet, Transform wearer, ref int created)
    {
        var copy = Child(parent, wearer.name);
        copy.localPosition = wearer.localPosition;
        copy.localRotation = wearer.localRotation;
        copy.localScale = wearer.localScale;
        copy.gameObject.layer = wearer.gameObject.layer;
        copy.gameObject.SetActive(wearer.gameObject.activeSelf);
        created++;
        if (!addedBones.TryGetValue(wearer, out var copies)) addedBones[wearer] = copies = new List<Transform>();
        copies.Add(copy);
        if (ignoredByPhysBones.Contains(wearer))
            foreach (var chain in puppet.GetComponentsInChildren<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>(true))
            {
                var top = RootOf(chain);
                if (copy == top || !copy.IsChildOf(top)) continue;
                if (chain.ignoreTransforms == null) chain.ignoreTransforms = new List<Transform>();
                if (!chain.ignoreTransforms.Any(t => t && copy.IsChildOf(t))) chain.ignoreTransforms.Add(copy);
            }
        return copy;
    }

    static readonly Dictionary<Transform, List<Transform>> addedBones = new Dictionary<Transform, List<Transform>>();
    static readonly HashSet<Transform> ignoredByPhysBones = new HashSet<Transform>();

    static readonly HashSet<Transform> movedPlugs = new HashSet<Transform>();
    static readonly HashSet<SkinnedMeshRenderer> movedPlugSkins = new HashSet<SkinnedMeshRenderer>();
    static bool OfMovedPlug(Transform wearer) => movedPlugs.Any(top => top && wearer.IsChildOf(top));

    static readonly HashSet<SkinnedMeshRenderer> placedSkins = new HashSet<SkinnedMeshRenderer>();

    static readonly HashSet<SkinnedMeshRenderer> spsSkins = new HashSet<SkinnedMeshRenderer>();
    static readonly List<(GameObject copy, string key, string[] group, bool live)> versionRests = new List<(GameObject, string, string[], bool)>();
    static readonly HashSet<SkinnedMeshRenderer> liveVersions = new HashSet<SkinnedMeshRenderer>();
    static void RestVersions(Transform root)
    {
        bool RestsOn(string key)
        {
            var t = root.Find(key.Substring(0, key.Length - 2));
            var r = t && key.EndsWith("|r", StringComparison.Ordinal) ? t.GetComponent<Renderer>() : null;
            return t && t.gameObject.activeSelf && (!r || r.enabled);
        }
        foreach (var (copy, key, group, live) in versionRests.Where(v => v.copy))
        {
            bool any = group.Any(RestsOn);
            if (key.EndsWith("|o", StringComparison.Ordinal) && (live || any)) continue;
            copy.SetActive(RestsOn(key) || !live && !any && key == group[0]);
        }
    }

    static HashSet<SkinnedMeshRenderer> MovedPlugSkins(IEnumerable<SkinnedMeshRenderer> wearers, Transform[] plugs)
    {
        var found = new HashSet<SkinnedMeshRenderer>();
        var all = wearers.Distinct().ToArray();
        foreach (var plug in plugs.Where(p => p.parent && OfMovedPlug(p.parent)))
        {
            var holder = plug.parent;
            var own = all.Where(w => w.transform.IsChildOf(holder) || w.bones.Any(b => b && b.IsChildOf(holder))).ToArray();
            found.UnionWith(own.Length > 0 ? own : all.Where(w => w.bones.Any(b => b && OfMovedPlug(b) && plug.IsChildOf(b))));
        }
        return found;
    }

    static bool UnderNewConstraint(Transform puppet, Transform root, Transform wearer) =>
        UnderNewConstraint(wearer, t => t == root || FindIn(puppet, root, t));

    static bool UnderNewConstraint(Transform wearer, Func<Transform, bool> onClone)
    {
        bool Drives(Transform source, Transform t) => source && source != t && source != t.parent;
        for (var t = wearer; t && !onClone(t); t = t.parent)
        {
            foreach (var c in t.GetComponents<VRC.Dynamics.VRCConstraintBase>())
                for (int i = 0; i < c.Sources.Count; i++)
                    if (Drives(c.Sources[i].SourceTransform, t)) return true;
            foreach (var c in t.GetComponents<UnityEngine.Animations.IConstraint>())
                for (int i = 0; i < c.sourceCount; i++)
                    if (Drives(c.GetSource(i).sourceTransform, t)) return true;
        }
        return false;
    }

    internal static string LinkOutfits(GameObject avatar)
    {
        Configure(ConfigFor(avatar));
        var root = avatar.transform;
        if (Cfg.ForeignBody) return $"{OutfitTag} {Cfg.Label}: clone body {Cfg.BodyRoot} - its clothes are copied as they are in the scene";
        int linked = 0, rebuilt = 0, created = 0, removed = 0, moved = 0;
        var notes = new List<string>();
        var newPaths = new Dictionary<string, string>();
        var plugs = Cfg.Sps ? root.GetComponentsInChildren<Transform>(true).Where(t => IsPlugBake(t) && !InEchoObject(root, t)
            && !Cfg.SpsSkip.Select(SpsPieceName).Contains(BakedPieceName(t))).ToArray() : new Transform[0];
        addedBones.Clear(); ignoredByPhysBones.Clear(); movedPlugs.Clear(); movedPlugSkins.Clear(); placedSkins.Clear(); spsSkins.Clear(); versionRests.Clear(); liveVersions.Clear();
        foreach (var chain in root.GetComponentsInChildren<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>(true))
            if (chain.ignoreTransforms != null) foreach (var t in chain.ignoreTransforms) if (t) ignoredByPhysBones.Add(t);
        int merged = TakeMerged(root, newPaths, ref created, ref removed);
        var scans = ScanOutfits(root);
        if (scans.Count > 0)
            foreach (var plug in plugs)
            {
                Transform top = null;
                for (var t = plug.parent; t && t != root && !FindIn(scans[0].Puppet, root, t); t = t.parent) top = t;
                if (top) movedPlugs.Add(top);
            }
        movedPlugSkins.UnionWith(MovedPlugSkins(scans.SelectMany(s => s.Moved).Select(m => m.wearer), plugs));
        foreach (var scan in scans)
        {
            var stale = new HashSet<Transform>();
            foreach (var (skin, wearer) in scan.Moved)
            {
                if (!movedPlugSkins.Contains(wearer) && scan.PuppetArmature && skin.transform.IsChildOf(scan.PuppetArmature) && UnderNewConstraint(scan.Puppet, root, wearer.transform)) continue;
                stale.Add(skin.transform);
                int index = scan.Unlinked.FindIndex(u => u.puppet == skin);
                if (movedPlugSkins.Contains(wearer))
                {
                    foreach (var b in skin.bones) if (b) stale.Add(b);
                    skin.sharedMesh = null; skin.sharedMaterials = new Material[0];
                    if (index >= 0) scan.Unlinked.RemoveAt(index);
                    continue;
                }
                string before = PathOf(root, skin.transform);
                var host = MoveSkin(scan.Puppet, root, skin, wearer, ref created);
                if (!host) continue;
                newPaths[before] = PathOf(root, host.transform);
                placedSkins.Add(wearer);
                if (index >= 0) scan.Unlinked[index] = (host, wearer);
                moved++;
            }
            foreach (var (skin, wearer) in scan.Unlinked)
            {
                if (!wearer.sharedMesh || wearer.bones.Any(b => b && !b.IsChildOf(root)) || (wearer.rootBone && !wearer.rootBone.IsChildOf(root)))
                {
                    scan.Unmatched.Add((skin, PathOf(scan.Puppet, skin.transform) + " (the wearer's mesh has no mesh or bones outside the avatar)"));
                    continue;
                }
                bool sameBody = scan.Rebuilt.Contains(skin);
                var own = skin.bones;
                Transform Bone(Transform b) => !b ? null : sameBody ? CloneBone(scan.Puppet, b, ref created) : CopyInto(scan.Puppet, root, b, ref created);
                var weights = sameBody && !Cfg.EveryOutfit ? sceneLooks[skin].Weights : null;
                if (!sameBody)
                {
                    foreach (var b in own) if (b) stale.Add(b);
                    if (skin.rootBone) stale.Add(skin.rootBone);
                }
                var materials = skin.sharedMaterials;
                skin.sharedMesh = wearer.sharedMesh;
                skin.bones = wearer.bones.Select(Bone).ToArray();
                skin.rootBone = Bone(wearer.rootBone);
                skin.localBounds = wearer.localBounds;
                skin.sharedMaterials = materials.Length == wearer.sharedMaterials.Length ? materials : wearer.sharedMaterials;
                if (materials.Length != wearer.sharedMaterials.Length && sceneLooks.TryGetValue(skin, out var look)) look.OwnSlots.Clear();
                for (int i = 0; i < wearer.sharedMesh.blendShapeCount; i++) skin.SetBlendShapeWeight(i, wearer.GetBlendShapeWeight(i));
                if (weights != null) foreach (var (name, weight) in weights) { int i = skin.sharedMesh.GetBlendShapeIndex(name); if (i >= 0) skin.SetBlendShapeWeight(i, weight); }
                if (sameBody) rebuilt++; else linked++;
            }
            foreach (var (skin, why) in scan.Unmatched)
            {
                if (!skin.sharedMesh) continue;
                bool off = offInScene.Remove(skin) || (!skin.gameObject.activeSelf && !wearerSkinOf.ContainsKey(skin));
                skin.sharedMesh = null;
                skin.sharedMaterials = new Material[0];
                if (!off) notes.Add(why);
            }
            removed += RemoveUnusedBones(scan.Puppet, stale);
        }
        if (newPaths.Count > 0) MoveSkinCurves(avatar, newPaths);
        string line = $"{OutfitTag} {Cfg.Label}: {linked} clone clothes meshes moved onto the clone body ({created} merged bones copied,"
            + $" {removed} unused clothes bones removed)"
            + (moved > 0 ? $", {moved} clone meshes moved to where the build put yours" : "")
            + (rebuilt > 0 ? $", {rebuilt} clone meshes changed like yours in the build" : "")
            + (merged > 0 ? $", {merged} merged meshes taken over" : "");
        if (notes.Count == 0) return line;
        string what = string.Join("; ", notes.Distinct());
        if (Cfg.StopOnLeftOff) throw Failed("the clones cannot wear these (their bones could not be matched), and 'Stop the upload if a clone can't wear something' is on: " + what);
        return line + "; " + LeftOffNote + " (their bones could not be matched): " + what;
    }

    static SkinnedMeshRenderer MoveSkin(Transform puppet, Transform root, SkinnedMeshRenderer skin, SkinnedMeshRenderer wearer, ref int created)
    {
        bool shown = skin.gameObject.activeSelf;
        for (var t = skin.transform.parent; t && t != puppet; t = t.parent) shown &= t.gameObject.activeSelf;
        var place = CopyInto(puppet, root, wearer.transform, ref created);
        if (place.GetComponent<SkinnedMeshRenderer>()) return null;
        var host = place.gameObject.AddComponent<SkinnedMeshRenderer>();
        EditorUtility.CopySerialized(skin, host);
        if (skin.rootBone == skin.transform) host.rootBone = place;
        if (!Cfg.EveryOutfit)
        {
            for (var t = place.parent; t && t != puppet && !t.GetComponent<VRC.Dynamics.VRCConstraintBase>(); t = t.parent) if (shown) t.gameObject.SetActive(true);
            place.gameObject.SetActive(shown);
        }
        wearerSkinOf.Remove(skin);
        wearerSkinOf[host] = wearer;
        if (offInScene.Remove(skin)) offInScene.Add(host);
        if (sceneLooks.TryGetValue(skin, out var look)) { sceneLooks.Remove(skin); sceneLooks[host] = look; }
        UnityEngine.Object.DestroyImmediate(skin);
        return host;
    }

    static void MoveSkinCurves(GameObject avatar, Dictionary<string, string> newPaths)
    {
        var descriptor = avatar.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
        var fx = descriptor ? descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.FX).animatorController
            as UnityEditor.Animations.AnimatorController : null;
        if (!fx) throw Failed("compiled FX controller is missing");
        string fxPath = AssetDatabase.GetAssetPath(fx);
        if (!IsTemp(fxPath)) throw Failed("FX controller is a project asset (" + fxPath + "), refusing to edit it");
        string folder = Path.GetDirectoryName(fxPath).Replace('\\', '/');
        var done = new Dictionary<Motion, Motion>();
        var edited = new HashSet<UnityEngine.Object>();
        int copied = 0;
        bool Ours(EditorCurveBinding b) => typeof(Renderer).IsAssignableFrom(b.type) && newPaths.ContainsKey(b.path);
        Motion Process(Motion motion)
        {
            if (!motion) return motion;
            if (done.TryGetValue(motion, out var result)) return result;
            result = motion;
            if (motion is AnimationClip clip)
            {
                var floats = AnimationUtility.GetCurveBindings(clip).Where(Ours).ToArray();
                var refs = AnimationUtility.GetObjectReferenceCurveBindings(clip).Where(Ours).ToArray();
                if (floats.Length + refs.Length > 0)
                {
                    var target = Writable(clip, folder, ref copied);
                    var curves = floats.Select(b => AnimationUtility.GetEditorCurve(clip, b)).ToArray();
                    EditorCurveBinding To(EditorCurveBinding b) { b.path = newPaths[b.path]; return b; }
                    AnimationUtility.SetEditorCurves(target, floats.Concat(floats.Select(To)).ToArray(), floats.Select(_ => (AnimationCurve)null).Concat(curves).ToArray());
                    foreach (var b in refs)
                    {
                        var keys = AnimationUtility.GetObjectReferenceCurve(target, b);
                        AnimationUtility.SetObjectReferenceCurve(target, b, null);
                        AnimationUtility.SetObjectReferenceCurve(target, To(b), keys);
                    }
                    edited.Add(target);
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
        foreach (var layer in fx.layers) Walk(layer.stateMachine);
        SaveCopies();
        EditorUtility.SetDirty(fx);
        SaveNow(edited.Append(fx));
    }

    static int TakeRestingStates(Transform puppet, Transform root, HashSet<string> echoDriven, Func<Transform, bool> inRig)
    {
        int changed = 0;
        var armature = puppet.Find(ArmatureNameOf(root));
        bool HoldsRecordedBones(Transform t) => (!armature || t.IsChildOf(armature) || armature.IsChildOf(t)) && t.GetComponentInChildren<VRC.Dynamics.VRCConstraintBase>(true);
        void Walk(Transform copy, Transform wearer)
        {
            foreach (Transform child in copy)
            {
                var source = ChildNamed(wearer, child.name);
                if (!source || inRig(source) || ChildNamed(copy, child.name) != child) continue;
                if (child.gameObject.activeSelf != source.gameObject.activeSelf && !echoDriven.Contains(PathOf(root, child)) && !HoldsRecordedBones(child))
                { child.gameObject.SetActive(source.gameObject.activeSelf); changed++; }
                Walk(child, source);
            }
        }
        Walk(puppet, root);
        return changed;
    }

    const float WalkRoom = 50f;
    internal static string KeepInSight(GameObject avatar)
    {
        var root = avatar.transform;
        var animator = avatar.GetComponent<Animator>();
        var wearerHips = animator ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        string armature = ArmatureNameOf(root);
        int widened = 0;
        foreach (string id in PuppetIds.Where(id => id == LiveId || Cfg.Kind == EchoKind.Loop))
        {
            var anchor = FindAnchor(root, id);
            var puppet = anchor ? anchor.Find(Prefix(id) + "PuppetAnchor/Puppet") : null;
            if (!puppet) continue;
            var hips = puppet.GetComponentsInChildren<VRC.Dynamics.VRCConstraintBase>(true)
                .Where(c => c.Sources.Count == 1 && c.Sources[0].SourceTransform && c.Sources[0].SourceTransform.name == BodyFramePrefix + HumanBodyBones.Hips)
                .Select(c => c.TargetTransform ? c.TargetTransform : c.transform).ToList();
            var ghostHips = wearerHips ? puppet.Find(PuppetRelPath(PathOf(root, wearerHips), armature)) : null;
            if (ghostHips) hips.Add(ghostHips);
            foreach (var skin in puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!skin.sharedMesh) continue;
                var from = skin.rootBone ? skin.rootBone : skin.transform;
                if (hips.Any(h => from.IsChildOf(h)) || !skin.bones.Any(b => b && hips.Any(h => b.IsChildOf(h))) || from.name == "FrameA" || skin.sharedMaterials.Any(m => m && (m.HasProperty("_PortalHide") || IsTpsMaterial(m)))) continue;
                var scale = from.lossyScale;
                float room = 2f * WalkRoom * Mathf.Abs(puppet.lossyScale.x);
                var more = new Vector3(room / Mathf.Abs(scale.x), room / Mathf.Abs(scale.y), room / Mathf.Abs(scale.z));
                if (!(more.x + more.y + more.z < 1e9f)) continue;
                var box = skin.localBounds;
                box.Expand(more);
                skin.localBounds = box;
                widened++;
            }
        }
        return $"[OCEchoSight] {Cfg.Label}: {widened} clone meshes got a box that covers {WalkRoom:0} m of walking (their root bone stays where the clone was placed)";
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
        var scaledCopies = new Dictionary<string, List<string>>();
        List<string> ScaledCopiesOf(string path)
        {
            if (scaledCopies.TryGetValue(path, out var list)) return list;
            list = new List<string>();
            var wearer = addedBones.Count == 0 || string.IsNullOrEmpty(path) ? null : root.Find(path);
            if (wearer && addedBones.TryGetValue(wearer, out var copies)) list.AddRange(copies.Where(c => c).Select(c => PathOf(root, c)));
            return scaledCopies[path] = list;
        }
        var clips = fx.animationClips.Where(c => c).Distinct().ToArray();
        var looks = LookPairs(root, puppets, InRig);
        string looksNote = TakeLooks(root, looks.Values.SelectMany(l => l));
        var lookPaths = new HashSet<string>(looks.Values.SelectMany(l => l).Select(p => p.CopyPath));
        HashSet<(string, string)> LooksIn(IEnumerable<EditorCurveBinding> bindings) =>
            new HashSet<(string, string)>(bindings.Where(b => lookPaths.Contains(b.path)).Select(b => (b.path, b.propertyName)));
        var echoLooks = LooksIn(fx.layers.Where(l => l.name.Contains("OCEcho")).SelectMany(l => ClipsOf(l.stateMachine)).Where(c => c).Distinct()
            .SelectMany(c => AnimationUtility.GetCurveBindings(c).Concat(AnimationUtility.GetObjectReferenceCurveBindings(c))));
        IEnumerable<LookPair> LooksOf(EditorCurveBinding b, HashSet<(string, string)> inClip) => b.type == typeof(SkinnedMeshRenderer) && looks.TryGetValue(b.path, out var list)
            ? list.Where(p => !echoLooks.Contains((p.CopyPath, b.propertyName)) && !inClip.Contains((p.CopyPath, b.propertyName))) : Enumerable.Empty<LookPair>();
        var rendererCopies = new Dictionary<string, List<string>>();
        List<string> RendererCopiesOf(EditorCurveBinding b)
        {
            if (b.propertyName != "m_Enabled" || b.type != typeof(SkinnedMeshRenderer) || !looks.TryGetValue(b.path, out var list)) return null;
            if (rendererCopies.TryGetValue(b.path, out var copies)) return copies;
            bool Fits(LookPair p) => !taken.Contains(b.path) && p.Wearer.gameObject.activeSelf && !taken.Contains(p.CopyPath) && !spsSkins.Contains(p.Copy) && !HasTwin(p.Wearer.transform, root) && p.Copy.transform.childCount == 0
                && p.Copy.GetComponents<Component>().All(c => c is Transform || c is SkinnedMeshRenderer);
            return rendererCopies[b.path] = list.All(Fits) ? list.Select(p => p.CopyPath).ToList() : new List<string>();
        }
        var done = new Dictionary<Motion, Motion>();
        var edited = new HashSet<UnityEngine.Object>();
        int clipsChanged = 0, curvesAdded = 0, looksAdded = 0, copied = 0;
        Motion Process(Motion motion)
        {
            if (!motion) return motion;
            if (done.TryGetValue(motion, out var result)) return result;
            result = motion;
            if (motion is AnimationClip clip)
            {
                var all = AnimationUtility.GetCurveBindings(clip);
                var switches = all.Where(b => RendererCopiesOf(b)?.Count > 0).ToArray();
                rendererToggles += all.Count(b => RendererCopiesOf(b)?.Count == 0);
                var bindings = all.Where(b => b.type == typeof(GameObject) && b.propertyName == "m_IsActive" && CopiesOf(b.path).Count > 0).ToArray();
                var scales = all.Where(b => b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalScale", StringComparison.Ordinal))
                    .SelectMany(b => ScaledCopiesOf(b.path).Where(p => !all.Any(x => x.path == p && x.propertyName == b.propertyName)).Select(p => (b, p))).ToArray();
                var allSwaps = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                var inClip = LooksIn(all.Concat(allSwaps));
                var shown = all.SelectMany(b => LooksOf(b, inClip).Where(p => MirrorsLook(p, b.propertyName)).Select(p => (b, p.CopyPath))).ToArray();
                var swaps = new List<(EditorCurveBinding to, ObjectReferenceKeyframe[] keys)>();
                foreach (var b in allSwaps)
                {
                    var copies = LooksOf(b, inClip).ToArray();
                    if (copies.Length == 0) continue;
                    var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                    foreach (var p in copies.Where(p => MirrorsSlot(p, b.propertyName, keys))) swaps.Add((EditorCurveBinding.PPtrCurve(p.CopyPath, b.type, b.propertyName), keys));
                }
                if (bindings.Length + shown.Length + swaps.Count + scales.Length + switches.Length > 0)
                {
                    var target = Writable(clip, folder, ref copied);
                    var newBindings = new List<EditorCurveBinding>();
                    var newCurves = new List<AnimationCurve>();
                    foreach (var group in shown.GroupBy(s => s.b))
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, group.Key);
                        foreach (var (b, copyPath) in group) { var to = b; to.path = copyPath; newBindings.Add(to); newCurves.Add(curve); }
                    }
                    foreach (var (b, copyPath) in scales) { newBindings.Add(EditorCurveBinding.FloatCurve(copyPath, b.type, b.propertyName)); newCurves.Add(AnimationUtility.GetEditorCurve(clip, b)); }
                    looksAdded += shown.Length + swaps.Count + scales.Length;
                    foreach (var binding in bindings)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, binding);
                        foreach (string copyPath in CopiesOf(binding.path))
                        {
                            newBindings.Add(EditorCurveBinding.FloatCurve(copyPath, typeof(GameObject), "m_IsActive"));
                            newCurves.Add(curve);
                        }
                    }
                    foreach (var b in switches)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        foreach (string copyPath in RendererCopiesOf(b)) { newBindings.Add(EditorCurveBinding.FloatCurve(copyPath, typeof(GameObject), "m_IsActive")); newCurves.Add(curve); }
                    }
                    if (newBindings.Count > 0) AnimationUtility.SetEditorCurves(target, newBindings.ToArray(), newCurves.ToArray());
                    if (swaps.Count > 0) AnimationUtility.SetObjectReferenceCurves(target, swaps.Select(s => s.to).ToArray(), swaps.Select(s => s.keys).ToArray());
                    edited.Add(target);
                    clipsChanged++;
                    curvesAdded += newBindings.Count - shown.Length - scales.Length;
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
        SaveCopies();
        EditorUtility.SetDirty(fx);
        SaveNow(edited.Append(fx));

        var echoDriven = new HashSet<string>(fx.layers.Where(l => l.name.Contains("OCEcho")).SelectMany(l => ClipsOf(l.stateMachine)).Where(c => c).Distinct()
            .SelectMany(c => AnimationUtility.GetCurveBindings(c).Where(b => b.type == typeof(GameObject) && b.propertyName == "m_IsActive"
                && AnimationUtility.GetEditorCurve(c, b).keys.Any(k => k.value < 0.5f))).Select(b => b.path));
        int rested = puppets.Sum(p => TakeRestingStates(p, root, echoDriven, InRig));
        RestVersions(root);
        foreach (var pair in looks)
            foreach (var p in pair.Value)
            {
                bool wasOff = offInScene.Remove(p.Copy);
                if (spsSkins.Contains(p.Copy)) continue;
                bool switchable = rendererCopies.TryGetValue(pair.Key, out var copies) && copies.Count > 0;
                if (switchable) p.Copy.gameObject.SetActive(p.Wearer.enabled && p.Wearer.gameObject.activeSelf);
                else if (wasOff && !p.Wearer.enabled) { p.Copy.sharedMesh = null; p.Copy.sharedMaterials = new Material[0]; }
            }
        foreach (var copy in offInScene.Where(c => c && c.sharedMesh && !spsSkins.Contains(c))) { copy.sharedMesh = null; copy.sharedMaterials = new Material[0]; }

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
        return $"{OutfitToggleTag} {Cfg.Label}: clones switch outfits with you - {curvesAdded} object toggle curves and {looksAdded} blendshape/material curves"
            + $" mirrored in {clipsChanged} clips ({copied} copied first), {looksNote}, {rested} clone objects set to your resting state, {dropped} clone meshes that nothing switches on left out"
            + (rendererToggles > 0 ? $"; {rendererToggles} renderer on/off curves not mirrored (that object has a toggle of its own or holds more than the mesh)" : "");
    }

    internal static string[] OutfitsLeftBehind(Transform root) =>
        ScanOutfits(root).SelectMany(s => s.Unlinked.Where(u => !s.Rebuilt.Contains(u.puppet)).Select(u => PathOf(s.Puppet, u.puppet.transform))).Distinct().ToArray();

    internal const string LeftOffNote = "left off the clones";
    internal const string OutfitCheckTag = "[OCEchoOutfitCheck]";

    internal static string LeftOffWarning(string line)
    {
        if (line == null || !(line.StartsWith(OutfitTag, StringComparison.Ordinal) || line.StartsWith(OutfitCheckTag, StringComparison.Ordinal))) return null;
        int at = line.IndexOf(LeftOffNote, StringComparison.Ordinal);
        return at < 0 ? null : line.Substring(at + LeftOffNote.Length).TrimStart(' ', ',', ':');
    }

    internal static string[] LeaveOffLeftBehind(Transform root)
    {
        var left = ScanOutfits(root).SelectMany(s => s.Unlinked.Where(u => !s.Rebuilt.Contains(u.puppet)).Select(u => (s.Puppet, u.puppet))).ToArray();
        foreach (var (_, skin) in left) { skin.sharedMesh = null; skin.sharedMaterials = new Material[0]; }
        return left.Select(x => PathOf(x.Puppet, x.puppet.transform)).Distinct().ToArray();
    }
}

public static partial class OCEcho
{
    const string ShapeCurve = "blendShape.", ValueCurve = "material.", SlotCurve = "m_Materials.Array.data[";

    sealed class SceneLook
    {
        public bool SameMesh;
        public (string name, float weight)[] Weights;
        public HashSet<int> OwnSlots = new HashSet<int>();
    }
    static readonly Dictionary<SkinnedMeshRenderer, SceneLook> sceneLooks = new Dictionary<SkinnedMeshRenderer, SceneLook>();

    static SceneLook CompareLook(SkinnedMeshRenderer copy, SkinnedMeshRenderer wearer)
    {
        Material[] a = copy.sharedMaterials, b = wearer.sharedMaterials;
        return new SceneLook
        {
            SameMesh = copy.sharedMesh == wearer.sharedMesh,
            Weights = !copy.sharedMesh ? new (string, float)[0]
                : Enumerable.Range(0, copy.sharedMesh.blendShapeCount).Select(i => (copy.sharedMesh.GetBlendShapeName(i), copy.GetBlendShapeWeight(i))).ToArray(),
            OwnSlots = new HashSet<int>(Enumerable.Range(0, a.Length).Where(i => i >= b.Length || a[i] != b[i]))
        };
    }

    sealed class LookPair
    {
        public SkinnedMeshRenderer Copy, Wearer;
        public Transform Puppet;
        public string CopyPath;
        public bool Face;
        public HashSet<int> OwnSlots, PlugSlots;
        public HashSet<string> Shapes;
    }

    static Dictionary<string, List<LookPair>> LookPairs(Transform root, IEnumerable<Transform> puppets, Func<Transform, bool> inRig)
    {
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        var faces = new[] { descriptor.VisemeSkinnedMesh, descriptor.customEyeLookSettings.eyelidsSkinnedMesh }.Where(f => f).ToArray();
        var pairs = new Dictionary<string, List<LookPair>>();
        foreach (var puppet in puppets)
            foreach (var skin in puppet.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!skin.sharedMesh) continue;
                if (!wearerSkinOf.TryGetValue(skin, out var wearer) || !wearer)
                {
                    var place = FindIn(root, puppet, skin.transform);
                    wearer = place && FindIn(puppet, root, place) == skin.transform ? place.GetComponent<SkinnedMeshRenderer>() : null;
                }
                if (!wearer || !wearer.sharedMesh || !wearer.transform.IsChildOf(root) || inRig(wearer.transform)) continue;
                string path = PathOf(root, wearer.transform);
                if (!pairs.TryGetValue(path, out var list)) pairs[path] = list = new List<LookPair>();
                list.Add(new LookPair
                {
                    Copy = skin, Wearer = wearer, Puppet = puppet, CopyPath = PathOf(root, skin.transform),
                    Face = faces.Contains(wearer), PlugSlots = PlainPlugSlots(skin, wearer),
                    OwnSlots = sceneLooks.TryGetValue(skin, out var look) ? look.OwnSlots : new HashSet<int>()
                });
            }
        return pairs;
    }

    static HashSet<int> PlainPlugSlots(SkinnedMeshRenderer copy, SkinnedMeshRenderer wearer)
    {
        Material[] mine = copy.sharedMaterials, yours = wearer.sharedMaterials;
        return new HashSet<int>(Enumerable.Range(0, yours.Length).Where(i => (IsSpsMaterial(yours[i]) && !(i < mine.Length && IsSpsMaterial(mine[i])))
            || (IsTpsMaterial(yours[i]) && !(i < mine.Length && IsTpsMaterial(mine[i])))));
    }

    static bool IsSpsMaterial(Material m) => m && m.HasProperty("_SPS_Bake");
    static bool IsTpsMaterial(Material m) => m && m.HasProperty("_TPS_PenetratorEnabled") && m.GetFloat("_TPS_PenetratorEnabled") > 0.5f;

    static string TakeLooks(Transform root, IEnumerable<LookPair> pairs)
    {
        int meshes = 0, slots = 0, own = 0, other = 0;
        foreach (var pair in pairs)
        {
            SkinnedMeshRenderer copy = pair.Copy, wearer = pair.Wearer;
            bool sameMesh = copy.sharedMesh == wearer.sharedMesh;
            if (!sameMesh && !pair.Face)
            {
                if (FitsCopy(root, pair)) { copy.sharedMesh = wearer.sharedMesh; sameMesh = true; meshes++; }
                else other++;
            }
            Material[] mine = copy.sharedMaterials, yours = wearer.sharedMaterials;
            if (mine.Length == yours.Length)
            {
                for (int i = 0; i < mine.Length; i++)
                {
                    if (pair.OwnSlots.Contains(i)) { own++; continue; }
                    if (pair.PlugSlots.Contains(i) || mine[i] == yours[i]) continue;
                    mine[i] = yours[i]; slots++;
                }
                copy.sharedMaterials = mine;
            }
            else if (sameMesh && pair.PlugSlots.Count == 0) { copy.sharedMaterials = yours; slots += yours.Length; pair.OwnSlots = new HashSet<int>(); }
            if (!pair.Face) TakeWeights(copy, wearer);
            pair.Shapes = new HashSet<string>(Enumerable.Range(0, copy.sharedMesh.blendShapeCount).Select(i => ShapeCurve + copy.sharedMesh.GetBlendShapeName(i)));
        }
        return $"{meshes} clone meshes and {slots} materials set to yours"
            + (own > 0 ? $", {own} material slots keep the clone's own material" : "")
            + (other > 0 ? $", {other} clone meshes differ from yours and keep their shape" : "");
    }

    static void TakeWeights(SkinnedMeshRenderer copy, SkinnedMeshRenderer wearer)
    {
        for (int i = 0; i < copy.sharedMesh.blendShapeCount; i++)
        {
            int from = wearer.sharedMesh.GetBlendShapeIndex(copy.sharedMesh.GetBlendShapeName(i));
            if (from >= 0) copy.SetBlendShapeWeight(i, wearer.GetBlendShapeWeight(from));
        }
    }

    static bool FitsCopy(Transform root, LookPair pair)
    {
        SkinnedMeshRenderer copy = pair.Copy, wearer = pair.Wearer;
        if (copy.bones.Length != wearer.bones.Length || refusedMerges.Contains(wearer)) return false;
        if (!(sceneLooks.TryGetValue(copy, out var look) && look.SameMesh) && copy.sharedMesh.vertexCount != wearer.sharedMesh.vertexCount) return false;
        if (Mirrors(root, pair.Puppet, copy, wearer)) return true;
        Matrix4x4[] a = copy.sharedMesh.bindposes, b = wearer.sharedMesh.bindposes;
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            for (int k = 0; k < 16; k++)
                if (Mathf.Abs(a[i][k] - b[i][k]) > 0.0001f) return false;
        return true;
    }

    static bool MirrorsLook(LookPair pair, string property)
    {
        if (property.StartsWith(ShapeCurve, StringComparison.Ordinal))
            return !pair.Face && pair.Shapes.Contains(property);
        if (property == "m_UpdateWhenOffscreen") return true;
        if (!property.StartsWith(ValueCurve, StringComparison.Ordinal)) return false;
        if (property.StartsWith(ValueCurve + "_Portal", StringComparison.Ordinal)) return false;
        bool haptic = property.StartsWith(ValueCurve + "_SPS_", StringComparison.Ordinal) || property.StartsWith(ValueCurve + "_TPS_", StringComparison.Ordinal);
        if (pair.OwnSlots.Count > 0 && pair.OwnSlots.Count >= pair.Copy.sharedMaterials.Length) return false;
        return !haptic || (pair.Copy.sharedMaterials.Any(IsSpsMaterial) && property.StartsWith(ValueCurve + "_SPS_Blendshape", StringComparison.Ordinal));
    }

    static bool MirrorsSlot(LookPair pair, string property, ObjectReferenceKeyframe[] keys)
    {
        if (!property.StartsWith(SlotCurve, StringComparison.Ordinal)
            || !int.TryParse(property.Substring(SlotCurve.Length).TrimEnd(']'), out int slot)) return false;
        if (slot >= pair.Copy.sharedMaterials.Length || pair.OwnSlots.Contains(slot) || pair.PlugSlots.Contains(slot)) return false;
        return IsSpsMaterial(pair.Copy.sharedMaterials[slot]) || !keys.Any(k => IsSpsMaterial(k.value as Material));
    }

    static HashSet<(string path, string property)> ShapesOnlyWithFace(UnityEditor.Animations.AnimatorController fx, ICollection<string> facePaths)
    {
        HashSet<(string, string)> with = new HashSet<(string, string)>(), without = new HashSet<(string, string)>();
        foreach (var clip in fx.animationClips.Where(c => c).Distinct())
        {
            var shapes = AnimationUtility.GetCurveBindings(clip).Where(b => b.type == typeof(SkinnedMeshRenderer)
                && b.propertyName.StartsWith(ShapeCurve, StringComparison.Ordinal)).ToArray();
            var set = shapes.Any(b => facePaths.Contains(b.path)) ? with : without;
            foreach (var b in shapes) if (!facePaths.Contains(b.path)) set.Add((b.path, b.propertyName));
        }
        with.ExceptWith(without);
        return with;
    }
}

public sealed class OCEchoSightBuild : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99680;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        if (OCEcho.ConfigFor(avatarGameObject) == null) return true;
        try
        {
            Debug.Log(OCEcho.KeepInSight(avatarGameObject));
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[OCEchoSight] the clones keep the boxes they have (one that walks far may vanish at times): " + ex);
        }
        return true;
    }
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
            if (OCEcho.LeftOffWarning(line) != null) Debug.LogWarning(line); else Debug.Log(line);
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-outfits.txt"), ex.ToString());
            return OCEcho.BuildFailed(ex);
        }
    }
}
