using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static partial class OCEcho
{
    const string HudShader = "EchoEasy/HUD";

    sealed class HudAssets
    {
        public Mesh Quad;
        public Material Backing, Zone, Ready, Record, Seam, Tick, Green;
    }

    sealed class PalmHud
    {
        public Transform Root, Backing, Zone, Ready, Record, Seam, Tick, Green;
    }

    static bool GetPalm(Animator animator, bool left, out Transform hand, out Vector3 middle,
        out Vector3 along, out Vector3 normal)
    {
        hand = animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        var index = animator.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
        var little = animator.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
        var knuckle = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
        middle = along = normal = Vector3.zero;
        if (hand && (!index || !little || !knuckle) && Cfg.FromTool)
        {
            var lower = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            if (!lower || !hips) return false;
            along = (hand.position - lower.position).normalized;
            middle = hand.position + along * (0.35f * Vector3.Distance(hand.position, lower.position));
            var down = -animator.transform.up;
            normal = Vector3.ProjectOnPlane(Mathf.Abs(Vector3.Dot(along, down)) < 0.9f ? down : hips.position - hand.position, along).normalized;
            return along.sqrMagnitude > 0.5f && normal.sqrMagnitude > 0.5f;
        }
        if (!hand || !index || !little || !knuckle) return false;
        middle = knuckle.position;
        along = (middle - hand.position).normalized;
        normal = (left ? -1f : 1f) * Vector3.Cross(little.position - index.position, along).normalized;
        return along.sqrMagnitude > 0.5f && normal.sqrMagnitude > 0.5f;
    }

    static HudAssets CreateHudAssets(string folder)
    {
        var shader = Shader.Find(HudShader);
        if (!shader) throw Failed("HUD shader missing: " + HudShader);
        string path = folder + "/PalmHUD.asset";
        var quad = new Mesh { name = "Echo palm quad" };
        quad.vertices = new[] { new Vector3(0, -0.5f, 0), new Vector3(1, -0.5f, 0),
            new Vector3(1, 0.5f, 0), new Vector3(0, 0.5f, 0) };
        quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        quad.RecalculateNormals();
        quad.RecalculateBounds();
        AssetDatabase.CreateAsset(quad, path);
        return new HudAssets
        {
            Quad = quad,
            Backing = HudMaterial(shader, path, "Backing", new Color(0.9f, 0.9f, 0.85f, 0.52f), 4000),
            Zone = HudMaterial(shader, path, "Seam zone", new Color(0.60f, 0.24f, 0.95f, 0.47f), 4001),
            Ready = HudMaterial(shader, path, "Amber", new Color(1f, 0.65f, 0.06f), 4002),
            Record = HudMaterial(shader, path, "Red", new Color(1f, 0.13f, 0.20f), 4002),
            Seam = HudMaterial(shader, path, "Violet", new Color(0.68f, 0.35f, 1f), 4002),
            Tick = HudMaterial(shader, path, "Halfway", new Color(0.12f, 0.10f, 0.14f), 4003),
            Green = HudMaterial(shader, path, "Playing", new Color(0.23f, 1f, 0.38f), 4004)
        };
    }

    static Material HudMaterial(Shader shader, string path, string name, Color color, int queue)
    {
        var material = new Material(shader) { name = name, renderQueue = queue, enableInstancing = true };
        material.SetColor("_Color", color);
        AssetDatabase.AddObjectToAsset(material, path);
        return material;
    }

    static PalmHud BuildHud(Animator animator, EchoClone clone, HudAssets assets)
    {
        string id = clone.Id;
        int perHand = (Cfg.Ids.Length + 1) / 2;
        bool left = clone.Index < perHand;
        int dot = Cfg.Ids.Length <= 2 ? 0 : clone.Index % perHand;
        var lower = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
        if (!lower || !GetPalm(animator, left, out var hand, out var middle, out var along, out var normal))
            throw Failed($"Clone {id} needs a forearm, wrist and three knuckles for the palm HUD");
        float forearm = Vector3.Distance(lower.position, hand.position);
        if (forearm < 0.001f) throw Failed("zero-length HUD forearm for Clone " + id);
        float length = forearm * 0.40f;
        float width = forearm * 0.08f;
        var position = (hand.position + middle) * 0.5f - along * (length * 0.5f) + normal * ((0.08f + 0.004f * dot) * forearm);
        return HudSet(Prefix(id) + "Palm", HudGate(hand, left), position, Quaternion.LookRotation(normal, Vector3.Cross(normal, along)),
            length, width, dot, assets);
    }

    static PalmHud HudSet(string name, Transform gate, Vector3 position, Quaternion rotation, float length, float width, int dot,
        HudAssets assets)
    {
        float margin = width * 0.15f;
        float fill = length - 2f * margin;
        var root = new GameObject(name).transform;
        root.SetPositionAndRotation(position, rotation);
        root.SetParent(gate, true);
        var hud = new PalmHud
        {
            Root = root,
            Backing = HudPart(root, "Backing", assets.Quad, assets.Backing, 0f, length, width),
            Zone = HudPart(root, "Zone", assets.Quad, assets.Zone, margin, fill * (SeamSeconds / TakeSeconds), width),
            Ready = HudPart(root, "Amber", assets.Quad, assets.Ready, margin, fill, 0.6f * width),
            Record = HudPart(root, "Red", assets.Quad, assets.Record, margin, fill, 0.6f * width),
            Seam = HudPart(root, "Violet", assets.Quad, assets.Seam, margin, fill, 0.6f * width),
            Tick = HudPart(root, "Halfway", assets.Quad, assets.Tick, length * 0.5f - 0.075f * width, 0.15f * width, width),
            Green = HudPart(root, "Green", assets.Quad, assets.Green, -1.3f * width - dot * 1.25f * width, width, width)
        };
        root.gameObject.SetActive(false);
        return hud;
    }

    internal const string FrontGateName = HudGatePrefix + "F";
    static PalmHud BuildFrontHud(GameObject avatar, Animator animator, EchoClone clone, HudAssets assets)
    {
        var head = animator.GetBoneTransform(HumanBodyBones.Head);
        var descriptor = avatar.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
        if (!head || !descriptor) throw Failed("the In front indicator needs a head bone and an avatar descriptor");
        var root = avatar.transform;
        var eye = root.TransformPoint(descriptor.ViewPosition);
        float scale = Mathf.Max(0.3f, (eye.y - root.position.y) / 1.6f);
        var gate = head.Find(FrontGateName);
        if (!gate)
        {
            gate = new GameObject(FrontGateName).transform;
            gate.SetParent(head, false);
            var chop = gate.gameObject.AddComponent<VRC.SDK3.Avatars.Components.VRCHeadChop>();
            chop.targetBones = new[] { new VRC.SDK3.Avatars.Components.VRCHeadChop.HeadChopBone
            {
                transform = gate, scaleFactor = 1f,
                applyCondition = VRC.SDK3.Avatars.Components.VRCHeadChop.HeadChopBone.ApplyCondition.AlwaysApply
            } };
        }
        float length = 0.16f * scale, width = 0.014f * scale, row = 0.022f * scale;
        var position = eye + root.forward * (0.42f * scale) - root.up * (0.13f * scale + clone.Index * row) - root.right * (length * 0.5f);
        return HudSet(Prefix(clone.Id) + "Front", gate, position, Quaternion.LookRotation(root.forward, root.up), length, width, 0, assets);
    }

    internal const string HudGatePrefix = "EchoHUD_";
    static Transform HudGate(Transform hand, bool left)
    {
        string name = HudGatePrefix + (left ? "L" : "R");
        var gate = hand.Find(name);
        if (gate) return gate;
        gate = new GameObject(name).transform;
        gate.SetParent(hand, false);
        return gate;
    }

    static Transform HudPart(Transform parent, string name, Mesh quad, Material material, float x, float length, float width)
    {
        var part = Child(parent, name);
        part.localPosition = Vector3.right * x;
        part.localScale = new Vector3(length, width, 1f);
        part.gameObject.AddComponent<MeshFilter>().sharedMesh = quad;
        var renderer = part.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return part;
    }

    enum HudPhase { Idle, Ready, Record, Playing }

    static AnimationClip BuildHudClip(Transform root, EchoClone clone, HudPhase phase, float readySeconds = ReadySeconds)
    {
        bool ready = phase == HudPhase.Ready;
        var clip = NewClip(clone.Id + "_HUD_" + phase + (ready && readySeconds != ReadySeconds ? readySeconds + "s" : ""));
        foreach (var hud in new[] { clone.Hud, clone.Front })
            HudSetClip(root, clip, hud, phase, readySeconds);
        return clip;
    }

    static void HudSetClip(Transform root, AnimationClip clip, PalmHud hud, HudPhase phase, float readySeconds)
    {
        bool ready = phase == HudPhase.Ready;
        bool record = phase == HudPhase.Record;
        bool timed = ready || record;
        float length = ready ? readySeconds : record ? (ShortTake ? SyncSeconds : TakeSeconds) : PrimeSeconds;
        float seamStart = TakeSeconds - SeamSeconds;
        SetActive(root, clip, hud.Root, phase != HudPhase.Idle, length);
        SetActive(root, clip, hud.Backing, timed, length);
        SetActive(root, clip, hud.Zone, record && !ShortTake, length);
        SetActive(root, clip, hud.Tick, timed, length);
        SetActive(root, clip, hud.Ready, ready, length);
        SetActive(root, clip, hud.Green, phase == HudPhase.Playing, length);
        if (record && (ShortTake || seamStart >= length - 0.0001f))
        {
            SetActive(root, clip, hud.Record, true, length);
            SetActive(root, clip, hud.Seam, false, length);
            DrainRecord(root, clip, hud.Record, length);
        }
        else if (record)
        {
            SetStep(clip, ActiveBinding(root, hud.Record), new Keyframe(0f, 1f), new Keyframe(seamStart, 0f), new Keyframe(length, 0f));
            SetStep(clip, ActiveBinding(root, hud.Seam), new Keyframe(0f, 0f), new Keyframe(seamStart, 1f), new Keyframe(length, 1f));
            Drain(root, clip, hud.Record, length);
            Drain(root, clip, hud.Seam, length);
        }
        else
        {
            SetActive(root, clip, hud.Record, false, length);
            SetActive(root, clip, hud.Seam, false, length);
        }
        if (ready) Drain(root, clip, hud.Ready, length);
    }

    static void Drain(Transform root, AnimationClip clip, Transform fill, float length)
    {
        var scale = fill.localScale;
        string path = PathOf(root, fill);
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale.x"),
            AnimationCurve.Linear(0f, scale.x, length, 0f));
        SetConstant(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale.y"), scale.y, length);
        SetConstant(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale.z"), scale.z, length);
    }
}
