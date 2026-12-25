using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Editor.BuildPipeline;

public sealed class EchoEasySettingsReader : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => -100000;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        OCEcho.RememberBuildConfig(avatarGameObject);
        OCEcho.LeaveClonesOutOnPhones(avatarGameObject);
        EchoUploadLog.Begin(avatarGameObject, OCEcho.TestRunning, OCEcho.ConfigFor(avatarGameObject)?.FromTool == true);
        OCEcho.RememberOutfits(avatarGameObject);
        OCEcho.WarnWhenStale(avatarGameObject);
        if (OCEcho.ConfigFor(avatarGameObject)?.FromTool == true) EchoEasyAbout.SkipOptimizers(avatarGameObject);
        return true;
    }
}

public sealed class EchoEasyPlugReader : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => -10001;

    public bool OnPreprocessAvatar(GameObject avatarGameObject) { OCEcho.RememberPlugMeshes(avatarGameObject); OCEcho.RememberCloneCopies(avatarGameObject); return true; }
}

public sealed class EchoEasyWriteDefaults : IVRCSDKPreprocessAvatarCallback
{
    public int callbackOrder => 99400;

    static int mixedAvatar;
    internal static bool MixedByEcho(GameObject avatar) => avatar && avatar.GetInstanceID() == mixedAvatar;

    public bool OnPreprocessAvatar(GameObject avatarGameObject)
    {
        mixedAvatar = 0;
        if (OCEcho.ConfigFor(avatarGameObject) == null) return true;
        try
        {
            var descriptor = avatarGameObject.GetComponent<VRCAvatarDescriptor>();
            var fx = descriptor ? descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as AnimatorController : null;
            if (!fx) return true;
            AnimationClip noop = null;
            int flipped = 0, filled = 0;
            IEnumerable<AnimatorState> States(AnimatorStateMachine m) =>
                m.states.Select(s => s.state).Concat(m.stateMachines.SelectMany(s => States(s.stateMachine)));
            foreach (var layer in fx.layers.Where(l => l.name.Contains("OCEcho")))
                foreach (var state in States(layer.stateMachine))
                {
                    if (state.writeDefaultValues) { state.writeDefaultValues = false; flipped++; }
                    if (state.motion == null)
                    {
                        if (!noop)
                        {
                            noop = new AnimationClip { name = "EchoNoop" };
                            string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(fx)).Replace('\\', '/');
                            AssetDatabase.CreateAsset(noop, AssetDatabase.GenerateUniqueAssetPath(folder + "/EchoNoop.anim"));
                        }
                        state.motion = noop; filled++;
                    }
                }
            if (flipped > 0) mixedAvatar = avatarGameObject.GetInstanceID();
            EditorUtility.SetDirty(fx);
            Debug.Log($"[OCEchoWD] Echo layers write defaults OFF: {flipped} states switched back, {filled} empty states filled");
            return true;
        }
        catch (Exception ex)
        {
            return OCEcho.BuildFailed(ex);
        }
    }
}
