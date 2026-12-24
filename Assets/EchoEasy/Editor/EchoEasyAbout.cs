using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

internal static class EchoEasyAbout
{
    public const string Version = "0.2.6";
    const string Beta = "beta.2";
    public static string Release => Beta.Length > 0 ? Version + "-" + Beta : Version;

    public const string NeedsVrcFury = "Echo Easy needs VRCFury, and this project does not have it. Add VRCFury to the project in the"
        + " VRChat Creator Companion (it is free), then come back to this window.";
    public const string Sps3Note = "Your VRCFury has SPS 3. Echo Easy cannot copy SPS 3 onto clones yet, so the clones are plain copies"
        + " of you without SPS. Your own SPS keeps working, except while you are swapped with a clone.";

    static Type Find(string fullName) =>
        AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(fullName)).FirstOrDefault(t => t != null);

    static readonly Type FuryApi = Find("com.vrcfury.api.FuryComponents");
    public static bool HasVrcFury => FuryApi != null;

    public static bool CanCopySps => canCopySps ?? (canCopySps =
        !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID("Packages/com.vrcfury.vrcfury/SPS/SpsDataGrabPass.shader"))
        && Find("VF.Builder.Haptics.SpsPlugReceiverService") == null).Value;
    static bool? canCopySps;

    public static string VrcFuryVersion => PackageVersion(FuryApi);
    public static string SdkVersion => PackageVersion(typeof(VRC.SDK3.Avatars.Components.VRCAvatarDescriptor));

    const string Aao = "Anatawa12.AvatarOptimizer.TraceAndOptimize", D4rk = "d4rkAvatarOptimizer";
    public static string OptimizerNote(GameObject root)
    {
        var names = root.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c).Select(c => c.GetType().FullName)
            .Select(n => n == Aao ? "AAO Trace And Optimize" : n == D4rk ? "d4rkAvatarOptimizer" : null).Where(n => n != null).Distinct().ToArray();
        return names.Length == 0 ? null : string.Join(" and ", names) + " will be skipped when this avatar uploads, because it would take the clones apart."
            + " It runs again once you remove the clones.";
    }

    public static void SkipOptimizers(GameObject buildCopy)
    {
        foreach (var c in buildCopy.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c && c.GetType().FullName == Aao).ToArray())
            UnityEngine.Object.DestroyImmediate(c);
        var d4rk = Find(D4rk);
        var apply = d4rk?.GetProperty("ApplyOnUpload");
        if (apply == null) return;
        foreach (var c in buildCopy.GetComponentsInChildren(d4rk, true)) UnityEngine.Object.DestroyImmediate(c);
        apply.SetValue(buildCopy.AddComponent(d4rk), false);
    }

    static string PackageVersion(Type type)
    {
        if (type == null) return "not installed";
        var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(type.Assembly);
        return package == null ? "unknown" : package.version;
    }
}
