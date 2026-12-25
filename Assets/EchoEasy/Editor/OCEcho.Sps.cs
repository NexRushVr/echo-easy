using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.SDKBase.Editor.BuildPipeline;

public static partial class OCEcho
{
    static readonly System.Text.RegularExpressions.Regex SpsBakeName = new System.Text.RegularExpressions.Regex(@"^BakedSps(Socket|Plug)(_\d+)?$");
    internal static bool IsSpsBake(Transform t) => SpsBakeName.IsMatch(t.name);
    internal static bool IsPlugBake(Transform t) => t.name.StartsWith("BakedSpsPlug", StringComparison.Ordinal) && IsSpsBake(t);
    internal static bool OnPlug(Transform t) => t.GetComponentsInParent<MonoBehaviour>(true).Any(c => c && c.GetType().Name == "VRCFuryHapticPlug");
    const float CloneErection = 0.7f;

    internal static string MirrorSps(GameObject avatar)
    {
        toyConstraints.Clear();
        Configure(ConfigFor(avatar));
        if (!Cfg.Sps) return null;
        var root = avatar.transform;
        var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
        var fx = descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
        if (!fx) throw Failed("compiled FX controller is missing");
        string fxPath = AssetDatabase.GetAssetPath(fx);
        if (!IsTemp(fxPath)) throw Failed("FX controller is a project asset (" + fxPath + "), refusing to edit it");
        string folder = Path.GetDirectoryName(fxPath).Replace('\\', '/');

        var anchors = PuppetIds.Select(id => FindAnchor(root, id)).ToArray();
        if (anchors.Any(a => !a)) throw Failed("an Echo anchor is missing");
        bool InEcho(Transform t) => anchors.Any(a => t.IsChildOf(a));
        var allBakes = root.GetComponentsInChildren<Transform>(true).Where(t => IsSpsBake(t) && !InEcho(t)).ToArray();
        if (allBakes.Length == 0) throw Failed("no baked SPS objects on the wearer (VRCFury SPS plug or socket expected)");
        var skipNames = new HashSet<string>(Cfg.SpsSkip.Select(SpsPieceName));
        var bakeNames = allBakes.Select(BakedPieceName).ToArray();
        foreach (string skipped in skipNames)
            if (!bakeNames.Contains(skipped)) throw Failed("the SPS piece '" + skipped + "' that you left off the clones is not on the avatar any more (removed or renamed). Open Tools > Echo Easy, check the SPS list and press Update clones. SPS on the avatar now: " + string.Join(", ", bakeNames));
        var bakes = allBakes.Where(b => !skipNames.Contains(BakedPieceName(b))).ToArray();
        if (bakes.Length == 0) throw Failed("every SPS piece is unticked, but the clones were built with SPS");
        if (bakes.Any(b => IsPlugBake(b)) != Cfg.SpsPlug || bakes.Any(b => !IsPlugBake(b)) != Cfg.SpsSockets)
            throw Failed($"SPS pieces at build (plug {bakes.Any(b => IsPlugBake(b))}, sockets {bakes.Any(b => !IsPlugBake(b))})"
                + $" differ from the clone switches (plug {Cfg.SpsPlug}, sockets {Cfg.SpsSockets})");
        var plugBakes = bakes.Where(b => IsPlugBake(b)).ToArray();
        var puppet0 = FindAnchor(root, Cfg.Ids[0]).Find(Prefix(Cfg.Ids[0]) + "PuppetAnchor/Puppet");
        string wearerArmature = ArmatureNameOf(root);
        bool OnPuppet(Transform t) => puppet0 && !OfMovedPlug(t) && puppet0.Find(PuppetRelPath(PathOf(root, t), wearerArmature));
        var plugObjects = plugBakes.Select(b => b.parent).Where(b => b).ToArray();
        var humanBones = new HashSet<Transform>(HumanBones(avatar.GetComponent<Animator>()));
        bool Hidden(SkinnedMeshRenderer r) => hiddenAtStart.Contains(r.transform) || Cfg.HideObjects.Any(h => h && r.transform.IsChildOf(h.transform));
        var head = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
        var faces = new[] { descriptor.VisemeSkinnedMesh, descriptor.customEyeLookSettings.eyelidsSkinnedMesh };
        var ownMeshes = new HashSet<Transform>(plugObjects.Where(plugMeshes.ContainsKey).SelectMany(p => plugMeshes[p]));
        var leftOff = new HashSet<Transform>(plugMeshes.Where(p => !plugObjects.Contains(p.Key)).SelectMany(p => p.Value).Where(t => !ownMeshes.Contains(t)));
        bool unread = plugObjects.Any(p => !plugMeshes.ContainsKey(p));
        bool BonesOnPlug(SkinnedMeshRenderer r) => r.bones.Any(bone => bone && plugObjects.Any(p => bone.IsChildOf(p)));
        bool OwnMesh(SkinnedMeshRenderer r) => ownMeshes.Contains(r.transform)
            || unread && !leftOff.Contains(r.transform) && (RiggedFor(r, plugBakes) || BonesOnPlug(r) && r.sharedMaterials.Any(m => IsSpsMaterial(m) || IsTpsMaterial(m)));
        var toyOf = new Dictionary<SkinnedMeshRenderer, bool>();
        bool Toy(SkinnedMeshRenderer r) => toyOf.TryGetValue(r, out bool known) ? known : toyOf[r] = !faces.Contains(r) && IsToy(r, OwnMesh(r), plugObjects, humanBones, head);
        bool OfPlug(SkinnedMeshRenderer r) => OwnMesh(r) || BonesOnPlug(r) && Toy(r);
        var switchedOn = new HashSet<string>(fx.animationClips.Distinct().SelectMany(c => AnimationUtility.GetCurveBindings(c)
            .Where(b => b.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(b.type) && AnimationUtility.GetEditorCurve(c, b).keys.Any(k => k.value > 0.5f))).Select(b => b.path));
        bool OffForGood(SkinnedMeshRenderer r) => !r.enabled && !switchedOn.Contains(PathOf(root, r.transform));
        var removed = new HashSet<Transform>(cloneCopies.Where(c => c.Key && !c.Value.copy && c.Value.path == PathOf(root, c.Key)
            && puppet0 && !puppet0.Find(PuppetRelPath(c.Value.path, wearerArmature))).Select(c => c.Key));
        bool OnPlugChain(SkinnedMeshRenderer r) => movedPlugSkins.Contains(r) || r.bones.Any(bone => bone && !OnPuppet(bone) && plugBakes.Any(p => p.IsChildOf(bone)));
        var plugSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => !InEcho(r.transform) && r.sharedMesh && !OnPuppet(r.transform) && !placedSkins.Contains(r) && !Hidden(r) && !leftOff.Contains(r.transform)
                && (OnPlugChain(r) || OfPlug(r) && Toy(r) && !OffForGood(r))).ToArray();
        var removedChain = new HashSet<SkinnedMeshRenderer>(plugSkins.Where(r => !movedPlugSkins.Contains(r) && OnPlugChain(r)
            && r.bones.All(bone => !bone || OnPuppet(bone) || removed.Contains(bone) || !plugBakes.Any(p => p.IsChildOf(bone)))));
        var plugBones = new HashSet<Transform>(plugSkins.SelectMany(r => r.bones).Where(b => b));
        var puppetPlugSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => !InEcho(r.transform) && r.sharedMesh && OnPuppet(r.transform) && !plugSkins.Contains(r) && !Hidden(r) && OfPlug(r)).ToArray();
        var lostToys = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => !InEcho(r.transform) && r.sharedMesh && (Hidden(r) || leftOff.Contains(r.transform)) && OfPlug(r) && Toy(r) && !OffForGood(r)).ToArray();
        plugBones.UnionWith(puppetPlugSkins.SelectMany(r => r.bones).Where(b => b && !OnPuppet(b)));
        var clonePhys = new HashSet<Transform>(!puppet0 ? new Transform[0] : puppet0.GetComponentsInChildren<VRCPhysBone>(true).Select(RootOf));
        bool HasPhysBone(Transform wearer) => OnPuppet(wearer) && clonePhys.Contains(puppet0.Find(PuppetRelPath(PathOf(root, wearer), wearerArmature)));
        var plugPhys = root.GetComponentsInChildren<VRCPhysBone>(true)
            .Where(pb => !InEcho(pb.transform) && plugBones.Contains(RootOf(pb)) && !HasPhysBone(RootOf(pb))).ToArray();

        var report = new StringBuilder();
        var pathMap = new Dictionary<string, List<string>>();
        var seeded = new HashSet<Transform>();
        void MapPath(Transform wearer, Transform copy)
        {
            if (seeded.Contains(wearer)) return;
            string w = PathOf(root, wearer);
            if (!pathMap.TryGetValue(w, out var list)) pathMap[w] = list = new List<string>();
            string c = PathOf(root, copy);
            if (!list.Contains(c)) list.Add(c);
        }
        var moveMap = new Dictionary<string, List<string>>();
        var bodyBones = new HashSet<Transform>(root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => !InEcho(r.transform) && r.sharedMesh && !plugSkins.Contains(r) && !(puppetPlugSkins.Contains(r) && Toy(r)))
            .Select(r => r.bones).Where(b => b.Any(x => x && humanBones.Contains(x))).SelectMany(b => b).Where(b => b));
        foreach (var bone in bodyBones.ToArray()) for (var up = bone.parent; up && up != root; up = up.parent) if (!bodyBones.Add(up)) break;
        var chains = root.GetComponentsInChildren<VRCPhysBone>(true).Where(pb => !InEcho(pb.transform)).Select(RootOf).ToArray();
        bool MovedByBody(Transform t) => humanBones.Contains(t) || bodyBones.Contains(t) || chains.Any(c => t.IsChildOf(c));
        var skinMap = new Dictionary<string, List<string>>();
        var drivenActive = new HashSet<string>(fx.animationClips.SelectMany(c => AnimationUtility.GetCurveBindings(c))
            .Where(b => b.propertyName == "m_IsActive").Select(b => b.path));
        var versionMap = new Dictionary<string, List<string>>();
        var versionOf = new Dictionary<string, HashSet<string>>();
        var restOf = new List<(GameObject copy, string key, bool live)>();
        var candidates = plugSkins.Concat(puppetPlugSkins.Where(Toy)).ToArray();
        IEnumerable<string> ObjectKeys(Transform from, Transform notAbove)
        {
            for (var u = from; u && u != root && !(notAbove && notAbove.IsChildOf(u)); u = u.parent) yield return PathOf(root, u) + "|o";
        }
        var switchKeys = new HashSet<string>(candidates.Length < 2 ? new string[0] : candidates.SelectMany(x => ObjectKeys(x.transform, null).Append(PathOf(root, x.transform) + "|r")));
        string SwitchKey(EditorCurveBinding b) => b.propertyName == "m_IsActive" ? b.path + "|o" : b.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(b.type) ? b.path + "|r" : null;
        Dictionary<string, bool> Switches(AnimationClip clip)
        {
            var found = new Dictionary<string, bool>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                string key = SwitchKey(b);
                var keys = key == null || !switchKeys.Contains(key) ? null : AnimationUtility.GetEditorCurve(clip, b)?.keys;
                if (keys != null && keys.Length > 0) found[key] = keys[keys.Length - 1].value > 0.5f;
            }
            return found;
        }
        var clipSwitches = switchKeys.Count == 0 ? new Dictionary<string, bool>[0] : fx.animationClips.Distinct().Select(Switches).Where(d => d.Count > 1).ToArray();
        var rivalKeys = new Dictionary<(string, SkinnedMeshRenderer), string[]>();
        string[] RivalKeys(string key, Transform mine, SkinnedMeshRenderer other)
        {
            if (rivalKeys.TryGetValue((key, other), out var known)) return known;
            bool Clip(string o, bool shown) => clipSwitches.Any(d => d.TryGetValue(key, out bool on) && on == shown && d.TryGetValue(o, out bool its) && its != shown);
            return rivalKeys[(key, other)] = ObjectKeys(other.transform, mine).Append(PathOf(root, other.transform) + "|r").Where(o => Clip(o, true) && Clip(o, false)).ToArray();
        }
        bool CanShow(SkinnedMeshRenderer mesh)
        {
            for (var t = mesh.transform; t && t != root; t = t.parent) if (!t.gameObject.activeSelf && !drivenActive.Contains(PathOf(root, t))) return false;
            return true;
        }
        int constraintsAdded = 0, sendersKept = 0, receiversDropped = 0, lightsKept = 0, physAdded = 0, inBodyPlugs = 0, plugFolders = 0, mounted = 0;
        var drivenRenderers = new HashSet<string>(fx.animationClips.Distinct().SelectMany(c => AnimationUtility.GetCurveBindings(c))
            .Where(b => b.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(b.type)).Select(b => b.path));
        var gates = new Dictionary<string, List<(string path, Type type)>>();
        var plugGates = new Dictionary<string, List<(string path, Type type)>>();
        var activeOn = new Dictionary<string, List<string>>();
        var activeOff = new Dictionary<string, List<string>>();
        var floatOn = new Dictionary<string, List<(string path, Type type, string prop)>>();

        foreach (string id in PuppetIds)
        {
            var puppet = FindAnchor(root, id).Find(Prefix(id) + "PuppetAnchor/Puppet");
            if (!puppet) throw Failed("puppet missing for clone " + id);
            var copies = new Dictionary<Transform, Transform> { { root, puppet } };
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root || InEcho(t)) continue;
                var existing = puppet.Find(PuppetRelPath(PathOf(root, t), wearerArmature));
                if (existing) { copies[t] = existing; if (!OfMovedPlug(t)) seeded.Add(t); }
            }
            if (Cfg.Ghost && id != LiveId)
            {
                var wearerAnimator = avatar.GetComponent<Animator>();
                var mounts = new Dictionary<string, Transform>();
                foreach (var follow in puppet.GetComponentsInChildren<VRCConstraintBase>(true))
                {
                    var frame = follow.Sources.Count == 1 ? follow.Sources[0].SourceTransform : null;
                    if (!frame || !frame.name.StartsWith(BodyFramePrefix, StringComparison.Ordinal)) continue;
                    string boneName = frame.name.Substring(BodyFramePrefix.Length);
                    var mount = new GameObject(SpsMountPrefix + boneName).transform;
                    mount.SetParent(follow.transform, false);
                    mount.localRotation = Quaternion.Inverse(frame.localRotation);
                    mount.localScale = Vector3.one * (frame.parent.lossyScale.x / Mathf.Max(1e-6f, follow.transform.lossyScale.x));
                    mounts[boneName] = mount;
                }
                int seededMounts = 0;
                foreach (HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (bone == HumanBodyBones.LastBone) continue;
                    var w = wearerAnimator.GetBoneTransform(bone);
                    if (w && mounts.TryGetValue(bone.ToString(), out var mount)) { copies[w] = mount; seeded.Add(w); seededMounts++; }
                }
                report.AppendLine($"OCECHO_SPS_MOUNTS {id} found {mounts.Count} mounts, seeded {seededMounts} wearer bones (animator {(wearerAnimator ? wearerAnimator.isHuman.ToString() : "missing")})");
            }
            var socketGate = gates[id] = new List<(string, Type)>();
            var plugGate = plugGates[id] = new List<(string, Type)>();

            var held = new HashSet<Transform>(puppet.GetComponentsInChildren<VRCConstraintBase>(true).Select(c => c.TargetTransform ? c.TargetTransform : c.transform));
            foreach (var bake in bakes)
            {
                var gate = IsPlugBake(bake) ? plugGate : socketGate;
                var parentCopy = CopyPath(bake.parent, copies);
                for (var w = bake.parent; w && w != root; w = w.parent)
                {
                    MapPath(w, copies[w]);
                    if (!seeded.Contains(w) || MovedByBody(w) || held.Contains(copies[w])) continue;
                    string from = PathOf(root, w), to = PathOf(root, copies[w]);
                    if (!moveMap.TryGetValue(from, out var moves)) moveMap[from] = moves = new List<string>();
                    if (!moves.Contains(to)) moves.Add(to);
                }
                var inst = UnityEngine.Object.Instantiate(bake.gameObject, parentCopy, false);
                inst.name = bake.name;
                var src = bake.GetComponentsInChildren<Transform>(true);
                var dst = inst.GetComponentsInChildren<Transform>(true);
                if (src.Length != dst.Length) throw Failed("SPS copy hierarchy mismatch at " + PathOf(root, bake));
                for (int i = 0; i < src.Length; i++) { copies[src[i]] = dst[i]; MapPath(src[i], dst[i]); }
                if (id == Cfg.Ids[0])
                    report.AppendLine($"OCECHO_SPS_PIECE {PathOf(root, bake.parent)} kind={(IsPlugBake(bake) ? "plug" : "socket")}"
                        + $" contacts={bake.GetComponentsInChildren<VRCContactSender>(true).Length} per clone"
                        + (Cfg.Ghost && parentCopy.GetComponentsInParent<Transform>(true).Any(t => t.name.StartsWith(SpsMountPrefix, StringComparison.Ordinal)) ? " (stand-in mount)" : ""));
                if (parentCopy.GetComponentsInParent<Transform>(true).Any(t => t.name.StartsWith(SpsMountPrefix, StringComparison.Ordinal))) mounted++;
                foreach (var r in inst.GetComponentsInChildren<VRCContactReceiver>(true)) { UnityEngine.Object.DestroyImmediate(r); receiversDropped++; }
                foreach (var s in inst.GetComponentsInChildren<VRCContactSender>(true)) { gate.Add((PathOf(root, s.transform), typeof(VRCContactSender))); sendersKept++; }
                foreach (var l in inst.GetComponentsInChildren<Light>(true)) { gate.Add((PathOf(root, l.transform), typeof(Light))); lightsKept++; }
            }
            {
                var plugBake = plugBakes.FirstOrDefault();
                var plugChain = new List<Transform>();
                if (plugBake) for (var w = plugBake; w && w != root && !seeded.Contains(w); w = w.parent) plugChain.Add(w);
                var inPlugChain = new HashSet<Transform>(plugChain);
                var socketOn = new List<string>(); var socketOff = new List<string>();
                foreach (var bake in bakes.Where(b => !IsPlugBake(b)))
                {
                    socketOff.Add(PathOf(root, copies[bake]));
                    for (var w = bake; w && w != root && !seeded.Contains(w) && !inPlugChain.Contains(w); w = w.parent)
                        socketOn.Add(PathOf(root, copies[w]));
                }
                activeOn[id + "/Sockets"] = socketOn.Distinct().ToList();
                activeOff[id + "/Sockets"] = socketOff;
                activeOn[id + "/Plug"] = plugChain.Select(w => PathOf(root, copies[w])).ToList();
                var plugOnly = plugChain.TakeWhile(w => !placedSkins.Any(s => s && s.transform.IsChildOf(w))).ToArray();
                activeOff[id + "/Plug"] = plugChain.Count == 0 ? new List<string>()
                    : new[] { plugChain[0], plugOnly.Length > 0 ? plugOnly[plugOnly.Length - 1] : plugChain[0] }.Select(w => PathOf(root, copies[w])).Distinct().ToList();
                var floats = floatOn[id + "/Plug"] = new List<(string, Type, string)>();
                var resolver = plugBake ? copies[plugBake].Find("OneSpace/SpsResolver") : null;
                if (resolver && resolver.GetComponent<MeshRenderer>()) floats.Add((PathOf(root, resolver), typeof(MeshRenderer), "material._SPS_Enabled"));
                floatOn[id + "/Sockets"] = new List<(string, Type, string)>();
            }
            foreach (var skin in plugSkins)
            {
                CopySkin(skin, copies);
                MapPath(skin.transform, copies[skin.transform]);
                foreach (var b in skin.bones.Where(b => b)) MapPath(b, copies[b]);
                var copySkin = copies[skin.transform].GetComponent<SkinnedMeshRenderer>();
                spsSkins.Add(copySkin);
                copySkin.enabled = false;
                plugGate.Add((PathOf(root, copySkin.transform), typeof(SkinnedMeshRenderer)));
                floatOn[id + "/Plug"].Add((PathOf(root, copySkin.transform), typeof(SkinnedMeshRenderer), "material._TPS_AnimatedToggle"));
            }
            var added = new HashSet<SkinnedMeshRenderer>();
            foreach (var skin in puppetPlugSkins)
            {
                if (!copies.TryGetValue(skin.transform, out var copyT) || !copyT) continue;
                var copySkin = copyT.GetComponent<SkinnedMeshRenderer>();
                bool toy = Toy(skin);
                if (!copySkin || copySkin.bones.Length != skin.bones.Length)
                {
                    if (!toy)
                    {
                        report.AppendLine($"mesh {skin.name}: the SPS bake changed its bones ({skin.bones.Length} vs {(copySkin ? copySkin.bones.Length : 0)}), clone {id} keeps the plain copy");
                        continue;
                    }
                    if (!copySkin && OffForGood(skin)) continue;
                    if (!copySkin) added.Add(skin);
                    if (copySkin) UnityEngine.Object.DestroyImmediate(copySkin);
                    CopySkin(skin, copies);
                    foreach (var b in skin.bones.Where(b => b)) MapPath(b, copies[b]);
                    copySkin = copyT.GetComponent<SkinnedMeshRenderer>();
                }
                string skinPath = PathOf(root, skin.transform);
                if (!skinMap.TryGetValue(skinPath, out var skinCopies)) skinMap[skinPath] = skinCopies = new List<string>();
                skinCopies.Add(PathOf(root, copySkin.transform));
                if (toy) spsSkins.Add(copySkin);
                copySkin.sharedMesh = skin.sharedMesh;
                copySkin.sharedMaterials = skin.sharedMaterials;
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++) copySkin.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                if (id == LiveId || !toy) continue;
                copySkin.enabled = false;
                plugGate.Add((PathOf(root, copySkin.transform), typeof(SkinnedMeshRenderer)));
                floatOn[id + "/Plug"].Add((PathOf(root, copySkin.transform), typeof(SkinnedMeshRenderer), "material._TPS_AnimatedToggle"));
                inBodyPlugs++;
            }
            bool Late(SkinnedMeshRenderer s) => added.Contains(s) || (plugSkins.Contains(s) ? !OnPlugChain(s) || removedChain.Contains(s) && NoneIsLost(s) : !BonesOnPlug(s));
            bool SamePlug(SkinnedMeshRenderer a, SkinnedMeshRenderer b) => plugObjects.Any(p => On(a, p) && On(b, p));
            bool On(SkinnedMeshRenderer s, Transform p) => s.transform.IsChildOf(p) || plugMeshes.TryGetValue(p, out var its) && its.Contains(s.transform) || s.bones.Any(b => b && b.IsChildOf(p));
            var toys = plugSkins.Concat(puppetPlugSkins.Where(Toy)).Where(s => copies.TryGetValue(s.transform, out var c) && c && c.GetComponent<SkinnedMeshRenderer>()).ToArray();
            var noneIsLost = new Dictionary<SkinnedMeshRenderer, bool>();
            bool NoneIsLost(SkinnedMeshRenderer s)
            {
                if (noneIsLost.TryGetValue(s, out bool known)) return known;
                var all = new List<SkinnedMeshRenderer> { s };
                for (int i = 0; i < all.Count; i++) all.AddRange(toys.Concat(lostToys).Where(t => !all.Contains(t) && SamePlug(t, all[i])).ToArray());
                bool none = !all.Any(t => lostToys.Contains(t) || drivenRenderers.Contains(PathOf(root, t.transform)) && !switchedOn.Contains(PathOf(root, t.transform)));
                foreach (var t in all) noneIsLost[t] = none;
                return none;
            }
            bool ShowsMore(SkinnedMeshRenderer skin, Transform w) => Late(skin) && WithClothes(w)
                || toys.Any(s => s != skin && !s.transform.IsChildOf(w) && SamePlug(s, skin) && (Late(s) || Late(skin)));
            bool ByObject(SkinnedMeshRenderer s) => !plugSkins.Contains(s) && s.gameObject.activeSelf && !drivenActive.Contains(PathOf(root, s.transform)) && copies[s.transform].childCount == 0
                && copies[s.transform].GetComponents<Component>().All(c => c is Transform || c is SkinnedMeshRenderer);
            bool ByItself(SkinnedMeshRenderer s) => id != LiveId && plugSkins.Contains(s) && removed.Contains(s.transform) && !OnPlugChain(s) && s.gameObject.activeSelf
                && !drivenActive.Contains(PathOf(root, s.transform)) && switchedOn.Contains(PathOf(root, s.transform)) && NoneIsLost(s);
            string[] Rivals(SkinnedMeshRenderer skin, string key, Transform w) => !CanShow(skin) ? new string[0] : toys.Where(s => s != skin && !s.transform.IsChildOf(w) && SamePlug(s, skin) && CanShow(s))
                .SelectMany(s => RivalKeys(key, skin.transform, s).Where(k => k.EndsWith(key.Substring(key.Length - 2), StringComparison.Ordinal) && (k.EndsWith("|o", StringComparison.Ordinal) ? AsObjects(skin, s, k) : ByObject(s) || ByItself(s)))).Distinct().ToArray();
            bool AsObjects(SkinnedMeshRenderer skin, SkinnedMeshRenderer other, string key) => root.Find(key.Substring(0, key.Length - 2)) is Transform at && at && !ShowsMore(other, at)
                && !drivenRenderers.Contains(PathOf(root, skin.transform)) && !drivenRenderers.Contains(PathOf(root, other.transform));
            bool Followable(SkinnedMeshRenderer skin)
            {
                var all = new List<SkinnedMeshRenderer> { skin };
                for (int i = 0; i < all.Count; i++) all.AddRange(toys.Where(s => !all.Contains(s) && SamePlug(s, all[i]) && CanShow(s)).ToArray());
                if (id == LiveId && lostToys.Any(lost => all.Any(s => SamePlug(lost, s)))) return false;
                return all.All(s => id == LiveId ? ByObject(s) || plugSkins.Contains(s) : (ByObject(s) || ByItself(s)) && !InMenuFolder(s));
            }
            bool InMenuFolder(SkinnedMeshRenderer s)
            {
                for (var w = s.transform.parent; w && w != root; w = w.parent) if (drivenActive.Contains(PathOf(root, w)) && ShowsMore(s, w)) return true;
                return false;
            }
            void Follow(string key, string[] against, GameObject copy)
            {
                if (!versionOf.TryGetValue(key, out var known)) versionOf[key] = known = new HashSet<string>();
                known.UnionWith(against);
                restOf.Add((copy, key, id == LiveId));
            }
            bool WithClothes(Transform w) => w.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(s => s.sharedMesh && !InEcho(s.transform) && !plugSkins.Contains(s) && !(puppetPlugSkins.Contains(s) && Toy(s)));
            foreach (var skin in toys.Where(ByObject))
            {
                string path = PathOf(root, skin.transform); var copy = copies[skin.transform];
                if (!Followable(skin)) continue;
                var rivals = Rivals(skin, path + "|r", skin.transform);
                if (rivals.Length == 0 && !(id == LiveId && drivenRenderers.Contains(path))) continue;
                if (!versionMap.TryGetValue(path, out var versions)) versionMap[path] = versions = new List<string>();
                versions.Add(PathOf(root, copy));
                Follow(path + "|r", rivals, copy.gameObject);
                if (id == LiveId) liveVersions.Add(copy.GetComponent<SkinnedMeshRenderer>());
            }
            foreach (var skin in plugSkins.Concat(puppetPlugSkins))
                for (var w = skin.transform; w && w != root; w = w.parent)
                {
                    if (!drivenActive.Contains(PathOf(root, w)) || !copies.TryGetValue(w, out var folderCopy) || !folderCopy) continue;
                    string wp = PathOf(root, w), cp = PathOf(root, folderCopy);
                    if (!pathMap.TryGetValue(wp, out var mapped)) pathMap[wp] = mapped = new List<string>();
                    if (!mapped.Contains(cp)) mapped.Add(cp);
                    if (id == LiveId || !plugSkins.Contains(skin) && !Toy(skin) || ShowsMore(skin, w) || activeOn[id + "/Plug"].Contains(cp)) continue;
                    var rivals = Rivals(skin, wp + "|o", w);
                    if (rivals.Length > 0) Follow(wp + "|o", rivals, folderCopy.gameObject);
                    else { activeOn[id + "/Plug"].Add(cp); plugFolders++; }
                }
            foreach (var pb in plugPhys)
            {
                foreach (var bone in RootOf(pb).GetComponentsInChildren<Transform>(true)) { CopyPath(bone, copies); MapPath(bone, copies[bone]); }
                CopyPath(pb.transform, copies); MapPath(pb.transform, copies[pb.transform]);
                CopyPhysics(pb, copies, report, id);
                physAdded++;
            }
            var bakeSet = new HashSet<Transform>(bakes.SelectMany(b => b.GetComponentsInChildren<Transform>(true)));
            foreach (var pair in copies.ToList())
            {
                if (seeded.Contains(pair.Key) || bakeSet.Contains(pair.Key) || pair.Key == root) continue;
                foreach (var c in pair.Key.GetComponents<VRCConstraintBase>())
                {
                    var dup = (VRCConstraintBase)pair.Value.gameObject.AddComponent(c.GetType());
                    EditorUtility.CopySerialized(c, dup);
                    toyConstraints.Add(dup.transform);
                    for (int i = 0; i < dup.Sources.Count; i++)
                    {
                        var s = dup.Sources[i];
                        if (s.SourceTransform && s.SourceTransform.IsChildOf(root) && !InEcho(s.SourceTransform))
                        { s.SourceTransform = CopyPath(s.SourceTransform, copies); dup.Sources[i] = s; }
                    }
                    if (dup.TargetTransform && dup.TargetTransform.IsChildOf(root) && !InEcho(dup.TargetTransform))
                        dup.TargetTransform = CopyPath(dup.TargetTransform, copies);
                    constraintsAdded++;
                }
            }
            foreach (var bake in bakes)
            foreach (var c in copies[bake].GetComponentsInChildren<VRCConstraintBase>(true))
            {
                constraintsAdded++;
                for (int i = 0; i < c.Sources.Count; i++)
                {
                    var s = c.Sources[i];
                    if (s.SourceTransform && (s.SourceTransform == root || s.SourceTransform.IsChildOf(root)) && !InEcho(s.SourceTransform))
                    { s.SourceTransform = CopyPath(s.SourceTransform, copies); c.Sources[i] = s; }
                }
            }
        }

        DropPartialMoves(avatar, fx, moveMap, path => { var t = root.Find(path); return t && !InEcho(t) && !pathMap.ContainsKey(path) && OnPuppet(t); }, report);

        var none = new List<string>();
        List<string> Targets(EditorCurveBinding b)
        {
            if (b.propertyName.StartsWith(ValueCurve + "_Portal", StringComparison.Ordinal)) return none;
            var mapped = pathMap.TryGetValue(b.path, out var list) ? list : none;
            var more = b.type == typeof(Transform) ? moveMap : typeof(Renderer).IsAssignableFrom(b.type) && b.propertyName.StartsWith("material._SPS_", StringComparison.Ordinal) ? skinMap : null;
            return more != null && more.TryGetValue(b.path, out var extra) ? mapped.Concat(extra).Distinct().ToList() : mapped;
        }
        List<string> Versions(EditorCurveBinding b) => b.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(b.type) && versionMap.TryGetValue(b.path, out var versions) ? versions : none;
        string livePrefix = PuppetIds.Contains(LiveId) ? PathOf(root, FindAnchor(root, LiveId)) + "/" : null;
        List<string> Followers(EditorCurveBinding b, List<string> paths, Dictionary<string, bool> shown)
        {
            string key = shown == null ? null : SwitchKey(b);
            if (key == null || !versionOf.TryGetValue(key, out var against) || !shown.TryGetValue(key, out bool on) || on || against.Any(k => shown.TryGetValue(k, out bool its) && its)) return paths;
            return paths.Where(p => livePrefix != null && p.StartsWith(livePrefix, StringComparison.Ordinal)).ToList();
        }
        var playerPaths = fx.animationClips.Distinct().SelectMany(c => AnimationUtility.GetCurveBindings(c))
            .Where(b => b.propertyName == SpsPlayerHigh && Targets(b).Count > 0).GroupBy(b => b.path).ToDictionary(g => g.Key, g => g.First());
        var playerOffsets = new Dictionary<string, (Type type, float value)>();
        int nextOffset = 1;
        foreach (string id in PuppetIds)
        {
            string prefix = PathOf(root, FindAnchor(root, id)) + "/";
            foreach (var wearer in playerPaths)
                foreach (string path in Targets(wearer.Value).Where(c => c.StartsWith(prefix, StringComparison.Ordinal))) playerOffsets[path] = (wearer.Value.type, nextOffset);
            nextOffset++;
        }
        var idClips = fx.animationClips.Distinct().Where(c => AnimationUtility.GetCurveBindings(c).Any(b => (b.propertyName == SpsIdLow || b.propertyName == SpsIdHigh)
            && pathMap.ContainsKey(b.path) && AnimationUtility.GetEditorCurve(c, b).keys.Any(k => k.value != 0f))).ToArray();
        if (playerOffsets.Count > 0 && idClips.Length != 1)
            throw Failed($"expected one clip that sets the SPS ids, found {idClips.Length}: {string.Join(", ", idClips.Select(c => c.name))}");

        var done = new Dictionary<Motion, Motion>();
        int clipsChanged = 0, curvesAdded = 0, copied = 0;
        var mirroredEnabled = new HashSet<(string, Type)>();
        var mirrorLog = new StringBuilder("layer\tstate\tclip\twearerPath\ttype\tproperty\tfirst\tlast\tmin\tmax\n");
        string ctxLayer = "", ctxState = "";
        Motion Process(Motion motion)
        {
            if (!motion) return motion;
            if (done.TryGetValue(motion, out var result)) return result;
            result = motion;
            if (motion is AnimationClip clip)
            {
                var floats = AnimationUtility.GetCurveBindings(clip).Where(b => Targets(b).Count > 0 || Versions(b).Count > 0).ToArray();
                var refs = AnimationUtility.GetObjectReferenceCurveBindings(clip).Where(b => pathMap.ContainsKey(b.path)).ToArray();
                if (floats.Length + refs.Length > 0)
                {
                    var target = Writable(clip, folder, ref copied);
                    var shown = versionOf.Count == 0 ? null : Switches(clip);
                    var nb = new List<EditorCurveBinding>(); var nc = new List<AnimationCurve>();
                    foreach (var b in floats)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve != null && curve.length > 0)
                            mirrorLog.AppendLine($"{ctxLayer}\t{ctxState}\t{clip.name}\t{b.path}\t{b.type.Name}\t{b.propertyName}\t{curve.keys[0].value}\t{curve.keys[curve.length - 1].value}\t{curve.keys.Min(k => k.value)}\t{curve.keys.Max(k => k.value)}");
                        foreach (string p in Followers(b, Targets(b), shown))
                        {
                            var x = b; x.path = p; nb.Add(x); nc.Add(curve);
                            if (b.propertyName == "m_Enabled") mirroredEnabled.Add((p, b.type));
                        }
                        foreach (string p in Followers(b, Versions(b), shown)) { nb.Add(EditorCurveBinding.FloatCurve(p, typeof(GameObject), "m_IsActive")); nc.Add(curve); }
                    }
                    if (idClips.Contains(clip))
                        foreach (var offset in playerOffsets)
                        {
                            nb.Add(EditorCurveBinding.FloatCurve(offset.Key, offset.Value.type, SpsPlayerHigh));
                            nc.Add(new AnimationCurve(new Keyframe(0f, offset.Value.value)));
                        }
                    if (nb.Count > 0) AnimationUtility.SetEditorCurves(target, nb.ToArray(), nc.ToArray());
                    foreach (var b in refs)
                    {
                        var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                        foreach (string p in pathMap[b.path]) { var x = b; x.path = p; AnimationUtility.SetObjectReferenceCurve(target, x, keys); curvesAdded++; }
                    }
                    clipsChanged++; curvesAdded += nb.Count; result = target;
                }
            }
            else if (motion is BlendTree tree)
            {
                var children = tree.children; bool changed = false;
                for (int i = 0; i < children.Length; i++)
                {
                    var next = Process(children[i].motion);
                    if (next != children[i].motion) { children[i].motion = next; changed = true; }
                }
                if (changed) { var target = (BlendTree)Writable(tree, folder, ref copied); target.children = children; result = target; }
            }
            done[motion] = result;
            return result;
        }
        void Walk(AnimatorStateMachine machine)
        {
            foreach (var child in machine.states) { ctxState = child.state.name; var next = Process(child.state.motion); if (next != child.state.motion) child.state.motion = next; }
            foreach (var sub in machine.stateMachines) Walk(sub.stateMachine);
        }
        foreach (var layer in fx.layers) if (!layer.name.StartsWith("OCEcho", StringComparison.Ordinal)) { ctxLayer = layer.name; Walk(layer.stateMachine); }
        SaveCopies();
        versionRests.AddRange(restOf.Select(v => (v.copy, v.key, versionOf[v.key].Append(v.key).OrderBy(k => k, StringComparer.Ordinal).ToArray(), v.live)));
        RestVersions(root);
        {
            string dumpDir = Environment.GetEnvironmentVariable("OC_ECHO_BUILD_OUT");
            if (!string.IsNullOrEmpty(dumpDir))
            {
                File.WriteAllText(Path.Combine(dumpDir, "echo-sps-mirror.tsv"), mirrorLog.ToString());
                var active = new StringBuilder("puppetPath\tactiveSelf\n");
                foreach (var list in pathMap.Values) foreach (string pp in list)
                {
                    var t = root.Find(pp);
                    active.AppendLine(pp + "\t" + (t ? t.gameObject.activeSelf.ToString() : "missing"));
                }
                File.WriteAllText(Path.Combine(dumpDir, "echo-sps-active.tsv"), active.ToString());
            }
        }

        var erection = new List<(string path, Type type, string prop, float value)>();
        {
            var plugTop = plugBakes.FirstOrDefault();
            while (plugTop && plugTop.parent && plugTop.parent != root && !seeded.Contains(plugTop.parent)) plugTop = plugTop.parent;
            var timed = new List<string>();
            void Sample(AnimatorStateMachine machine, string layerName)
            {
                foreach (var child in machine.states)
                {
                    var state = child.state;
                    if (!state.timeParameterActive || !(state.motion is AnimationClip clip) || clip.length <= 0f) continue;
                    var bindings = AnimationUtility.GetCurveBindings(clip).Where(b => !b.propertyName.StartsWith(ValueCurve + "_Portal", StringComparison.Ordinal)).Where(b =>
                    {
                        var t = root.Find(b.path);
                        return t && plugTop && t.IsChildOf(plugTop) && !InEcho(t);
                    }).ToArray();
                    if (bindings.Length == 0) continue;
                    timed.Add($"{layerName}/{state.name} time={state.timeParameter} clip={clip.name} {bindings.Length} curves");
                    foreach (var b in bindings)
                    {
                        float v = AnimationUtility.GetEditorCurve(clip, b).Evaluate(CloneErection * clip.length);
                        foreach (string pp in pathMap.TryGetValue(b.path, out var list) ? list : new List<string>())
                            erection.Add((pp, b.type, b.propertyName, v));
                    }
                }
                foreach (var sub in machine.stateMachines) Sample(sub.stateMachine, layerName);
            }
            foreach (var layer in fx.layers) if (!layer.name.Contains("OCEcho")) Sample(layer.stateMachine, layer.name);
            report.AppendLine($"erection {CloneErection:0.##}: " + (timed.Count == 0 ? "no motion-time plug state found" : string.Join("; ", timed)));
        }

        foreach (string id in Cfg.Ids)
        {
            string play = "OCEcho/" + id + "Play", latch = "OCEcho/" + id + "Captured";
            if (!fx.parameters.Any(p => p.name == play)) throw Failed("Echo play parameter missing: " + play);
            var latches = fx.parameters.Where(p => p.type == AnimatorControllerParameterType.Bool
                && (p.name == latch || p.name.EndsWith("_" + latch, StringComparison.Ordinal))).Select(p => p.name).ToArray();
            if (latches.Length != 1 && !latches.Contains(latch))
            {
                string seen = string.Join(", ", fx.parameters.Where(p => p.name.EndsWith(id + "Captured", StringComparison.Ordinal)).Select(p => p.name + " " + p.type));
                Debug.LogWarning($"[OCEcho] clone {id}: expected one Bool parameter named or ending in '{latch}', found {latches.Length} ({seen}), so its SPS switches wait for Play only");
                latch = null;
            }
            else if (!latches.Contains(latch)) latch = latches[0];
            var needed = latch != null ? new[] { play, latch } : new[] { play };
            report.AppendLine($"gate {id}: waits for {string.Join(" + ", needed)}");
            foreach (var (kind, suffix, list) in new[] { ("Sockets", SpsRecv, gates[id]), ("Plug", SpsPen, plugGates[id]) })
            {
                if (!SpsSwitches.Contains(suffix)) continue;
                string toggle = "OCEcho/" + id + suffix;
                if (!fx.parameters.Any(p => p.name == toggle)) throw Failed("Clone SPS parameter missing: " + toggle);
                var machine = AddFaceLayer(fx, "OCEcho SPS " + kind + " " + id);
                var offClip = new AnimationClip { name = "EchoSps_" + id + "_" + kind + "_Off", frameRate = FrameRate };
                foreach (var (path, type) in list)
                    AnimationUtility.SetEditorCurve(offClip, EditorCurveBinding.FloatCurve(path, type, "m_Enabled"), AnimationCurve.Constant(0f, PrimeSeconds, 0f));
                string key = id + "/" + kind;
                foreach (string path in activeOff[key])
                    AnimationUtility.SetEditorCurve(offClip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, PrimeSeconds, 0f));
                foreach (var (path, type, prop) in floatOn[key])
                    AnimationUtility.SetEditorCurve(offClip, EditorCurveBinding.FloatCurve(path, type, prop), AnimationCurve.Constant(0f, PrimeSeconds, 0f));
                var off = machine.AddState("Off"); off.writeDefaultValues = false; off.motion = SaveTemp(folder, offClip);
                var onClip = new AnimationClip { name = "EchoSps_" + id + "_" + kind + "_On", frameRate = FrameRate };
                int onCount = 0, leftToToggles = 0;
                foreach (var (path, type) in list)
                {
                    if (mirroredEnabled.Contains((path, type))) { leftToToggles++; continue; }
                    AnimationUtility.SetEditorCurve(onClip, EditorCurveBinding.FloatCurve(path, type, "m_Enabled"), AnimationCurve.Constant(0f, PrimeSeconds, 1f));
                    onCount++;
                }
                foreach (string path in activeOn[key])
                    AnimationUtility.SetEditorCurve(onClip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, PrimeSeconds, 1f));
                foreach (var (path, type, prop) in floatOn[key])
                    AnimationUtility.SetEditorCurve(onClip, EditorCurveBinding.FloatCurve(path, type, prop), AnimationCurve.Constant(0f, PrimeSeconds, 1f));
                if (kind == "Plug")
                    foreach (var (path, type, prop, value) in erection.Where(e => e.path.StartsWith(PathOf(root, FindAnchor(root, id)) + "/", StringComparison.Ordinal)))
                        AnimationUtility.SetEditorCurve(onClip, EditorCurveBinding.FloatCurve(path, type, prop), AnimationCurve.Constant(0f, PrimeSeconds, value));
                var on = machine.AddState("On"); on.writeDefaultValues = false; on.motion = SaveTemp(folder, onClip);
                report.AppendLine($"gate {id} {kind} ({toggle}): On turns on {onCount}, leaves {leftToToggles} to the wearer's own m_Enabled toggles;"
                    + $" active on {activeOn[key].Count} / off {activeOff[key].Count} objects, {floatOn[key].Count} material switches");
                machine.defaultState = off;
                var tOn = off.AddTransition(on); tOn.hasExitTime = false; tOn.duration = 0f;
                foreach (string param in needed.Append(toggle)) tOn.AddCondition(AnimatorConditionMode.If, 0f, param);
                if (Cfg.CanHide)
                {
                    NotWhileHidden(off, id);
                    var hide = on.AddTransition(off); hide.hasExitTime = false; hide.duration = 0f;
                    hide.AddCondition(AnimatorConditionMode.If, 0f, "OCEcho/" + id + "Rec");
                }
                foreach (string param in needed.Append(toggle))
                {
                    var tOff = on.AddTransition(off); tOff.hasExitTime = false; tOff.duration = 0f;
                    tOff.AddCondition(AnimatorConditionMode.IfNot, 0f, param);
                }
            }
        }
        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();

        report.AppendLine(CheckSpsIdentity(root, fx));
        report.AppendLine(EchoSpsTags.Apply(avatar, t => InEcho(t)));
        string outDir = Environment.GetEnvironmentVariable("OC_ECHO_BUILD_OUT");
        if (!string.IsNullOrEmpty(outDir)) File.WriteAllText(Path.Combine(outDir, "echo-sps-contacts.tsv"), EchoSpsTags.Dump(avatar, t => InEcho(t)));

        int contacts = root.GetComponentsInChildren<VRCContactReceiver>(true).Length + root.GetComponentsInChildren<VRCContactSender>(true).Length;
        int constraints = CountConstraints(avatar);
        string line = $"[OCEchoSps] {Cfg.Label}: {bakes.Length} SPS bakes x {Cfg.Ids.Length} puppets; kept {sendersKept} senders + {lightsKept} lights, dropped {receiversDropped} receivers;"
            + $" plug mesh {string.Join(",", plugSkins.Concat(puppetPlugSkins).Select(s => s.name))} ({inBodyPlugs} in-body copies switched, {plugFolders} toggled folders opened by the clone switch) + {physAdded} PhysBones; {constraintsAdded} constraints inside the copies;"
            + $" mirrored {curvesAdded} curves into {clipsChanged} clips ({copied} copied); avatar now {contacts} contacts, {constraints} constraints"
            + (Cfg.SpsSkip.Length > 0 ? $"; {Cfg.SpsSkip.Length} piece(s) left off the clones" : "")
            + (Cfg.Ghost ? $"; SPS source: wearer, {mounted} piece copies on stand-in mounts" : "")
            + (report.Length > 0 ? "\n" + report : "");
        int puppets = PuppetIds.Count();
        LastSpsBuild = new SpsBuildStats { Puppets = puppets, Constraints = constraintsAdded, Senders = sendersKept, PhysBones = physAdded };
        if (contacts > 256) throw Failed($"too many contacts for VRChat: {contacts} of 256 with SPS on the clones. Untick SPS pieces the clones do not need or use fewer clones, then press Update clones. " + line);
        if (constraints > 2000) throw Failed($"too many constraints for VRChat: {constraints:N0} of 2,000 with SPS on the clones. Use a shorter loop or fewer clones, then press Update clones. " + line);
        return line;
    }

    const string SpsIdLow = "material._SPS_IdLow", SpsIdHigh = "material._SPS_IdHigh", SpsPlayerLow = "material._SPS_PlayerIdLow", SpsPlayerHigh = "material._SPS_PlayerIdHigh";

    static string CheckSpsIdentity(Transform root, AnimatorController fx)
    {
        var clips = fx.animationClips.Distinct().ToArray();
        var ids = new Dictionary<string, (float low, float high)>();
        var offsets = new Dictionary<string, float>();
        var players = new HashSet<string>();
        foreach (var clip in clips)
        {
            var bindings = AnimationUtility.GetCurveBindings(clip);
            float Value(EditorCurveBinding b) { var c = AnimationUtility.GetEditorCurve(clip, b); return c == null || c.length == 0 ? 0f : c.keys[0].value; }
            bool setsIds = bindings.Any(b => (b.propertyName == SpsIdLow || b.propertyName == SpsIdHigh) && Value(b) != 0f);
            foreach (var b in bindings)
            {
                float v = Value(b);
                if (v == 0f) continue;
                ids.TryGetValue(b.path, out var id);
                if (b.propertyName == SpsIdLow) ids[b.path] = (v, id.high);
                else if (b.propertyName == SpsIdHigh) ids[b.path] = (id.low, v);
                else if (b.propertyName == SpsPlayerHigh && setsIds) offsets[b.path] = v;
                else if (b.propertyName == SpsPlayerHigh) players.Add(b.path);
            }
        }
        if (ids.Count == 0) return "sps identity: no SPS id curves in this VRCFury version, nothing to check";
        float Offset(string path) => offsets.TryGetValue(path, out float o) ? o : 0f;
        var clashes = ids.Where(p => root.Find(p.Key)).GroupBy(p => (p.Value.low, p.Value.high, Offset(p.Key))).Where(g => g.Count() > 1).ToArray();
        if (clashes.Length > 0)
            throw Failed($"{clashes.Length} SPS identities are shared by several sockets/plugs (the clones block each other), e.g. "
                + string.Join(" == ", clashes[0].Select(p => p.Key)));
        foreach (string id in PuppetIds)
        {
            string prefix = PathOf(root, FindAnchor(root, id)) + "/";
            var own = players.Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).Select(Offset).Distinct().ToArray();
            if (own.Length > 1) throw Failed("clone " + id + " has SPS parts with different player offsets (" + string.Join(", ", own) + "), its plug would not bend");
        }
        return $"sps identity: {ids.Count} sockets/plugs, all unique; player offsets {string.Join(", ", PuppetIds.Select(id => { string prefix = PathOf(root, FindAnchor(root, id)) + "/"; return id + "=" + players.Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).Select(Offset).DefaultIfEmpty(-1f).First(); }))}";
    }

    internal sealed class SpsBuildStats { public int Puppets, Constraints, Senders, PhysBones; }
    internal static SpsBuildStats LastSpsBuild;

    internal static string SpsPieceName(string path) => path.Substring(path.LastIndexOf('/') + 1);

    static string BakedPieceName(Transform bake)
    {
        var holder = bake.parent;
        if (holder.name == "Original Object" && holder.parent) holder = holder.parent;
        return System.Text.RegularExpressions.Regex.Replace(holder.name, @"^\[VF\d+\]\s*", "");
    }

    static bool RiggedFor(SkinnedMeshRenderer skin, Transform[] plugBakes)
    {
        var rig = ChildNamed(skin.transform, "SpsAutoRig");
        return rig && plugBakes.Any(b => (b.position - rig.position).sqrMagnitude < 1e-8f && Quaternion.Angle(b.rotation, rig.rotation) < 0.1f);
    }

    static bool IsToy(SkinnedMeshRenderer skin, bool own, Transform[] plugObjects, HashSet<Transform> humanBones, Transform head)
    {
        if (plugObjects.Any(p => skin.transform.IsChildOf(p))) return true;
        var bones = skin.bones;
        var weights = skin.sharedMesh.boneWeights;
        bool OnPlug(Transform b) => plugObjects.Any(p => b.IsChildOf(p)) || b.IsChildOf(skin.transform) && PathOf(skin.transform, b).StartsWith("Sps", StringComparison.Ordinal);
        if (weights.Length == 0) return own || bones.All(b => b && OnPlug(b));
        var perBone = new float[bones.Length];
        float all = 0f, plug = 0f;
        void Count(int bone, float weight) { all += weight; if (weight > 0f && bone < perBone.Length) perBone[bone] += weight; }
        foreach (var w in weights) { Count(w.boneIndex0, w.weight0); Count(w.boneIndex1, w.weight1); Count(w.boneIndex2, w.weight2); Count(w.boneIndex3, w.weight3); }
        var body = new Dictionary<Transform, float>();
        for (int i = 0; i < bones.Length; i++)
        {
            if (!bones[i] || perBone[i] <= 0f) continue;
            if (OnPlug(bones[i])) { plug += perBone[i]; continue; }
            var human = bones[i];
            while (human && !humanBones.Contains(human)) human = human.parent;
            if (human) body[human] = (body.TryGetValue(human, out float sum) ? sum : 0f) + perBone[i];
        }
        if (plug * 2f >= all) return true;
        return own && body.Values.Count(w => w >= all * 0.05f) < 3 && !(head && body.TryGetValue(head, out float onHead) && onHead >= all * 0.1f);
    }

    static readonly Dictionary<Transform, HashSet<Transform>> plugMeshes = new Dictionary<Transform, HashSet<Transform>>();

    static readonly HashSet<Transform> toyConstraints = new HashSet<Transform>();

    static readonly Dictionary<Transform, (string path, Transform copy)> cloneCopies = new Dictionary<Transform, (string, Transform)>();

    internal static void RememberCloneCopies(GameObject avatar)
    {
        cloneCopies.Clear();
        var config = ConfigFor(avatar);
        if (config?.Sps != true) return;
        Configure(config);
        var root = avatar.transform;
        var anchor = FindAnchor(root, Cfg.Ids[0]);
        var puppet = anchor ? anchor.Find(Prefix(Cfg.Ids[0]) + "PuppetAnchor/Puppet") : null;
        if (!puppet) return;
        string armature = ArmatureNameOf(root);
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == root || t.IsChildOf(anchor)) continue;
            string path = PathOf(root, t);
            var copy = puppet.Find(PuppetRelPath(path, armature));
            if (copy) cloneCopies[t] = (path, copy);
        }
    }

    internal static void RememberPlugMeshes(GameObject avatar)
    {
        plugMeshes.Clear();
        if (ConfigFor(avatar)?.Sps != true) return;
        var find = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VF.Inspector.VRCFuryHapticPlugEditor")).FirstOrDefault(t => t != null)?
            .GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "GetRenderers" && m.GetParameters().Length == 1);
        if (find == null) return;
        foreach (var plug in avatar.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c && find.GetParameters()[0].ParameterType.IsInstanceOfType(c)))
        {
            try
            {
                var found = ((System.Collections.IEnumerable)find.Invoke(null, new object[] { plug })).OfType<Renderer>().Where(r => r).Select(r => r.transform).ToArray();
                if (!plugMeshes.TryGetValue(plug.transform, out var list)) plugMeshes[plug.transform] = list = new HashSet<Transform>();
                list.UnionWith(found);
            }
            catch (Exception) { }
        }
    }

    static void DropPartialMoves(GameObject avatar, AnimatorController fx, Dictionary<string, List<string>> moveMap, Func<string, bool> staysOnClone, StringBuilder report)
    {
        if (moveMap.Count == 0) return;
        bool Moves(AnimationClip clip, EditorCurveBinding b) => AnimationUtility.GetFloatValue(avatar, b, out float rest)
            && AnimationUtility.GetEditorCurve(clip, b).keys.Any(k => Mathf.Abs(k.value - rest) > 1e-4f);
        var moved = fx.animationClips.Distinct().Select(c => (c, b: AnimationUtility.GetCurveBindings(c).Where(b => b.type == typeof(Transform)).ToArray()))
            .Where(x => x.b.Any(b => moveMap.ContainsKey(b.path)))
            .Select(x => new HashSet<string>(x.b.Where(b => Moves(x.c, b)).Select(b => b.path))).ToArray();
        for (bool again = true; again;)
        {
            again = false;
            foreach (var paths in moved)
                if (paths.Any(p => !moveMap.ContainsKey(p) && staysOnClone(p)))
                    foreach (string p in paths) if (moveMap.Remove(p)) { again = true; report.AppendLine("not moved on the clones (they can't follow all of that menu): " + p); }
        }
    }

    static Transform RootOf(VRCPhysBone pb) => pb.rootTransform ? pb.rootTransform : pb.transform;
}

public sealed class OCEchoSpsBuild : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99600;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        var config = OCEcho.ConfigFor(avatarGameObject);
        if (config == null || (!config.Sps && !config.Swap && !config.Vanish)) return true;
        string output = Environment.GetEnvironmentVariable("OC_ECHO_BUILD_OUT");
        try
        {
            string line = OCEcho.MirrorSps(avatarGameObject) ?? "[OCEchoSps] the clones carry no SPS";
            string swap = OCEcho.MirrorSwap(avatarGameObject);
            if (swap != null) line += "\n" + swap;
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-sps.txt"), line + "\n");
            Debug.Log(line);
            return true;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(output)) OCEcho.WriteEvidence(Path.Combine(output, "echo-sps.txt"), ex.ToString());
            return OCEcho.BuildFailed(ex);
        }
    }
}
