using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;

public sealed class EchoEasyRest : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99700;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        if (OCEcho.ConfigFor(avatarGameObject) == null || !EchoEasyWriteDefaults.MixedByEcho(avatarGameObject)) return true;
        try
        {
            Debug.Log(Write(avatarGameObject));
            return true;
        }
        catch (Exception ex)
        {
            return OCEcho.BuildFailed(ex);
        }
    }

    static string Write(GameObject root)
    {
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        var fx = descriptor.baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController;
        if (!fx) throw OCEcho.Failed("compiled FX controller is missing");
        var states = fx.layers.Where(l => !l.name.Contains("OCEcho") || OCEcho.IsStillFaceLayer(l.name)).SelectMany(l => States(l.stateMachine)).ToArray();
        var held = new HashSet<EditorCurveBinding>(states.Where(s => !s.writeDefaultValues).SelectMany(s => Clips(s.motion)).SelectMany(Bindings));
        foreach (var other in descriptor.baseAnimationLayers.Where(l => l.type != VRCAvatarDescriptor.AnimLayerType.Action).Select(l => l.animatorController).Where(c => c && c != fx).Distinct())
            foreach (var clip in other.animationClips.Where(c => c).Distinct()) held.UnionWith(Bindings(clip));
        var wanted = states.Where(s => s.writeDefaultValues).SelectMany(s => Clips(s.motion)).SelectMany(Bindings)
            .Where(b => b.type != typeof(Animator) && !held.Contains(b)).Distinct().ToArray();
        if (wanted.Length == 0) return "[OCEchoRest] write defaults are on, nothing to put back";
        var bottom = fx.layers[0].stateMachine;
        bool empty = bottom.states.Length == 0 && bottom.stateMachines.Length == 0;
        var only = bottom.states.Length == 1 && bottom.stateMachines.Length == 0 && bottom.anyStateTransitions.Length == 0 ? bottom.states[0].state : null;
        if (!empty && (!only || only.transitions.Length > 0 || (only.motion && !(only.motion is AnimationClip))))
        {
            bottom = InsertBottomLayer(descriptor, fx);
            only = null;
        }
        var existing = only ? only.motion as AnimationClip : null;
        var rest = existing ? UnityEngine.Object.Instantiate(existing) : new AnimationClip { frameRate = 60 };
        rest.name = "EchoRestingValues";
        var present = new HashSet<EditorCurveBinding>(Bindings(rest));
        int floats = 0, objects = 0, missing = 0;
        var floatBindings = new List<EditorCurveBinding>(); var floatCurves = new List<AnimationCurve>();
        var objectBindings = new List<EditorCurveBinding>(); var objectKeys = new List<ObjectReferenceKeyframe[]>();
        foreach (var b in wanted.Where(b => !present.Contains(b)))
        {
            if (b.isPPtrCurve)
            {
                if (!AnimationUtility.GetObjectReferenceValue(root, b, out var value)) { missing++; continue; }
                objectBindings.Add(b); objectKeys.Add(new[] { new ObjectReferenceKeyframe { time = 0f, value = value } });
                objects++;
            }
            else
            {
                if (!AnimationUtility.GetFloatValue(root, b, out float value)) { missing++; continue; }
                floatBindings.Add(b); floatCurves.Add(AnimationCurve.Constant(0f, 1f / 60f, value));
                floats++;
            }
        }
        if (floats > 0) AnimationUtility.SetEditorCurves(rest, floatBindings.ToArray(), floatCurves.ToArray());
        if (objects > 0) AnimationUtility.SetObjectReferenceCurves(rest, objectBindings.ToArray(), objectKeys.ToArray());
        if (floats + objects == 0) return $"[OCEchoRest] write defaults are on, nothing to put back ({missing} missing)";
        string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(fx)).Replace('\\', '/');
        AssetDatabase.CreateAsset(rest, AssetDatabase.GenerateUniqueAssetPath(folder + "/EchoRestingValues.anim"));
        var state = only;
        if (!state)
        {
            state = bottom.AddState("Echo resting values");
            state.writeDefaultValues = false;
            bottom.defaultState = state;
        }
        state.motion = rest;
        EditorUtility.SetDirty(state);
        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();
        return $"[OCEchoRest] write defaults are on: the bottom layer puts {floats} values and {objects} materials/objects back to rest ({missing} missing, {held.Count} held by the avatar, {present.Count} already there)";
    }

    static AnimatorStateMachine InsertBottomLayer(VRCAvatarDescriptor descriptor, AnimatorController fx)
    {
        var machine = new AnimatorStateMachine { name = "Echo resting values", hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(machine, fx);
        var layers = fx.layers.ToList();
        foreach (var l in layers) if (l.syncedLayerIndex >= 0) l.syncedLayerIndex++;
        layers[0].defaultWeight = 1f;
        layers.Insert(0, new AnimatorControllerLayer { name = "Echo resting values", defaultWeight = 1f, stateMachine = machine, avatarMask = layers[0].avatarMask });
        fx.layers = layers.ToArray();
        var moved = new HashSet<VRCAnimatorLayerControl>();
        foreach (var controller in descriptor.baseAnimationLayers.Concat(descriptor.specialAnimationLayers).Select(l => l.animatorController as AnimatorController).Where(c => c).Distinct())
            foreach (var control in controller.GetBehaviours<VRCAnimatorLayerControl>().Where(b => b.playable == VRC.SDKBase.VRC_AnimatorLayerControl.BlendableLayer.FX && moved.Add(b)))
            {
                control.layer++;
                EditorUtility.SetDirty(control);
            }
        return machine;
    }

    static IEnumerable<AnimatorState> States(AnimatorStateMachine m) =>
        m.states.Select(s => s.state).Concat(m.stateMachines.SelectMany(s => States(s.stateMachine)));

    static IEnumerable<AnimationClip> Clips(Motion motion) =>
        motion is AnimationClip clip ? new[] { clip } : motion is BlendTree tree ? tree.children.SelectMany(c => Clips(c.motion)) : Enumerable.Empty<AnimationClip>();

    static IEnumerable<EditorCurveBinding> Bindings(AnimationClip clip) =>
        AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip));
}
