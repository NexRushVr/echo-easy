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
    static readonly string[] SpsBakeNames = { "BakedSpsSocket", "BakedSpsPlug" };
    const float CloneErection = 0.7f;

    internal static string MirrorSps(GameObject avatar)
    {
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
        var allBakes = root.GetComponentsInChildren<Transform>(true).Where(t => SpsBakeNames.Contains(t.name) && !InEcho(t)).ToArray();
        if (allBakes.Length == 0) throw Failed("no baked SPS objects on the wearer (VRCFury SPS plug or socket expected)");
        var skipNames = new HashSet<string>(Cfg.SpsSkip.Select(SpsPieceName));
        var bakeNames = allBakes.Select(BakedPieceName).ToArray();
        foreach (string skipped in skipNames)
            if (!bakeNames.Contains(skipped)) throw Failed("SPS piece '" + skipped + "' was not found among the baked SPS objects (" + string.Join(", ", bakeNames) + ")");
        var bakes = allBakes.Where(b => !skipNames.Contains(BakedPieceName(b))).ToArray();
        if (bakes.Length == 0) throw Failed("every SPS piece is unticked, but the clones were built with SPS");
        if (bakes.Any(b => b.name == "BakedSpsPlug") != Cfg.SpsPlug || bakes.Any(b => b.name != "BakedSpsPlug") != Cfg.SpsSockets)
            throw Failed($"SPS pieces at build (plug {bakes.Any(b => b.name == "BakedSpsPlug")}, sockets {bakes.Any(b => b.name != "BakedSpsPlug")})"
                + $" differ from the clone switches (plug {Cfg.SpsPlug}, sockets {Cfg.SpsSockets})");
        var plugBakes = bakes.Where(b => b.name == "BakedSpsPlug").ToArray();
        var puppet0 = FindAnchor(root, Cfg.Ids[0]).Find(Prefix(Cfg.Ids[0]) + "PuppetAnchor/Puppet");
        string wearerArmature = ArmatureNameOf(root);
        bool OnPuppet(Transform t) => puppet0 && !OfMovedPlug(t) && puppet0.Find(PuppetRelPath(PathOf(root, t), wearerArmature));
        var plugSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => !InEcho(r.transform) && r.sharedMesh && !OnPuppet(r.transform) && !placedSkins.Contains(r)
                && (movedPlugSkins.Contains(r) || r.bones.Any(bone => bone && !OnPuppet(bone) && plugBakes.Any(p => p.IsChildOf(bone))))).ToArray();
        var plugBones = new HashSet<Transform>(plugSkins.SelectMany(r => r.bones).Where(b => b));
        var plugObjects = plugBakes.Select(b => b.parent).Where(b => b).ToArray();
        var puppetPlugSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => !InEcho(r.transform) && r.sharedMesh && OnPuppet(r.transform) && !plugSkins.Contains(r)
                && r.bones.Any(bone => bone && plugObjects.Any(p => bone == p || bone.IsChildOf(p)))).ToArray();
        var plugPhys = root.GetComponentsInChildren<VRCPhysBone>(true)
            .Where(pb => !InEcho(pb.transform) && plugBones.Contains(RootOf(pb))).ToArray();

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
        int constraintsAdded = 0, sendersKept = 0, receiversDropped = 0, lightsKept = 0, physAdded = 0, inBodyPlugs = 0, plugFolders = 0, mounted = 0;
        var drivenActive = new HashSet<string>(fx.animationClips.SelectMany(c => AnimationUtility.GetCurveBindings(c))
            .Where(b => b.propertyName == "m_IsActive").Select(b => b.path));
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

            foreach (var bake in bakes)
            {
                var gate = bake.name == "BakedSpsPlug" ? plugGate : socketGate;
                var parentCopy = CopyPath(bake.parent, copies);
                for (var w = bake.parent; w && w != root; w = w.parent) MapPath(w, copies[w]);
                var inst = UnityEngine.Object.Instantiate(bake.gameObject, parentCopy, false);
                inst.name = bake.name;
                var src = bake.GetComponentsInChildren<Transform>(true);
                var dst = inst.GetComponentsInChildren<Transform>(true);
                if (src.Length != dst.Length) throw Failed("SPS copy hierarchy mismatch at " + PathOf(root, bake));
                for (int i = 0; i < src.Length; i++) { copies[src[i]] = dst[i]; MapPath(src[i], dst[i]); }
                if (id == Cfg.Ids[0])
                    report.AppendLine($"OCECHO_SPS_PIECE {PathOf(root, bake.parent)} kind={(bake.name == "BakedSpsPlug" ? "plug" : "socket")}"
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
                foreach (var bake in bakes.Where(b => b.name != "BakedSpsPlug"))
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
            foreach (var skin in puppetPlugSkins)
            {
                var copySkin = copies.TryGetValue(skin.transform, out var copyT) && copyT ? copyT.GetComponent<SkinnedMeshRenderer>() : null;
                if (!copySkin) continue;
                if (copySkin.bones.Length != skin.bones.Length)
                {
                    report.AppendLine($"plug mesh {skin.name}: the SPS bake changed its bones ({skin.bones.Length} vs {copySkin.bones.Length}), clone {id} keeps the plain copy");
                    continue;
                }
                spsSkins.Add(copySkin);
                copySkin.sharedMesh = skin.sharedMesh;
                copySkin.sharedMaterials = skin.sharedMaterials;
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++) copySkin.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                if (id == LiveId) continue;
                copySkin.enabled = false;
                plugGate.Add((PathOf(root, copySkin.transform), typeof(SkinnedMeshRenderer)));
                floatOn[id + "/Plug"].Add((PathOf(root, copySkin.transform), typeof(SkinnedMeshRenderer), "material._TPS_AnimatedToggle"));
                inBodyPlugs++;
            }
            foreach (var skin in plugSkins.Concat(puppetPlugSkins))
                for (var w = skin.transform; w && w != root; w = w.parent)
                {
                    if (!drivenActive.Contains(PathOf(root, w)) || !copies.TryGetValue(w, out var folderCopy) || !folderCopy) continue;
                    string wp = PathOf(root, w), cp = PathOf(root, folderCopy);
                    if (!pathMap.TryGetValue(wp, out var mapped)) pathMap[wp] = mapped = new List<string>();
                    if (!mapped.Contains(cp)) mapped.Add(cp);
                    if (id != LiveId && !activeOn[id + "/Plug"].Contains(cp)) { activeOn[id + "/Plug"].Add(cp); plugFolders++; }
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

        var playerPaths = fx.animationClips.Distinct().SelectMany(c => AnimationUtility.GetCurveBindings(c))
            .Where(b => b.propertyName == SpsPlayerHigh && pathMap.ContainsKey(b.path)).GroupBy(b => b.path).ToDictionary(g => g.Key, g => g.First().type);
        var playerOffsets = new Dictionary<string, (Type type, float value)>();
        int nextOffset = 1;
        foreach (string id in PuppetIds)
        {
            string prefix = PathOf(root, FindAnchor(root, id)) + "/";
            foreach (var wearer in playerPaths)
                foreach (string path in pathMap[wearer.Key].Where(c => c.StartsWith(prefix, StringComparison.Ordinal))) playerOffsets[path] = (wearer.Value, nextOffset);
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
                var floats = AnimationUtility.GetCurveBindings(clip).Where(b => pathMap.ContainsKey(b.path)).ToArray();
                var refs = AnimationUtility.GetObjectReferenceCurveBindings(clip).Where(b => pathMap.ContainsKey(b.path)).ToArray();
                if (floats.Length + refs.Length > 0)
                {
                    var target = Writable(clip, folder, ref copied);
                    var nb = new List<EditorCurveBinding>(); var nc = new List<AnimationCurve>();
                    foreach (var b in floats)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve != null && curve.length > 0)
                            mirrorLog.AppendLine($"{ctxLayer}\t{ctxState}\t{clip.name}\t{b.path}\t{b.type.Name}\t{b.propertyName}\t{curve.keys[0].value}\t{curve.keys[curve.length - 1].value}\t{curve.keys.Min(k => k.value)}\t{curve.keys.Max(k => k.value)}");
                        foreach (string p in pathMap[b.path])
                        {
                            var x = b; x.path = p; nb.Add(x); nc.Add(curve);
                            if (b.propertyName == "m_Enabled") mirroredEnabled.Add((p, b.type));
                        }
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
                    var bindings = AnimationUtility.GetCurveBindings(clip).Where(b =>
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
            string play = "OCEcho/" + id + "Play";
            if (!fx.parameters.Any(p => p.name == play)) throw Failed("Echo play parameter missing: " + play);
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
                tOn.AddCondition(AnimatorConditionMode.If, 0f, play); tOn.AddCondition(AnimatorConditionMode.If, 0f, toggle);
                foreach (string param in new[] { play, toggle })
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
        if (contacts > 256) throw Failed(line + " -> over the 256-contact cap");
        if (constraints > 2000) throw Failed(line + " -> over the 2,000-constraint cap");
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

    static Transform RootOf(VRCPhysBone pb) => pb.rootTransform ? pb.rootTransform : pb.transform;
}

public sealed class OCEchoSpsBuild : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99600;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        var config = OCEcho.ConfigFor(avatarGameObject);
        if (config == null || (!config.Sps && !config.Swap)) return true;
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
