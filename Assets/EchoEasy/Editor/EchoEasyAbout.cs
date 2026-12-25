using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

internal static class EchoEasyAbout
{
    public const string Version = "0.2.7";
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

internal static class EchoAfterUpdate
{
    internal const string CheckedFor = "0.2.7";
    internal static readonly (string since, Func<GameObject, bool> applies, string why)[] NeedUpdate =
    {
        ("0.2.6", root => EchoEasyAbout.CanCopySps && OCEcho.SpsPieceCounts(root).Any(p => p.plugs > 0 && p.sockets > 0), "a plug and a socket sit on the same object"),
        ("0.2.7-beta.1", root => OCEcho.HasShortTake(root), "clones that take their pose at once now also reach players with a slow connection"),
    };

    internal static (bool press, string text)? For(GameObject root, EchoEasySettings settings, EchoEasyReport lastUpload)
    {
        if (settings.builtVersion <= 0 || settings.BuiltBeforeEveryOutfit) return null;
        string with = settings.builtWith ?? "";
        if (with == EchoEasyAbout.Release) return null;
        if (with.Length == 0 && OCEcho.HasLongRec(settings)) with = "0.2.7-beta.1";
        string added = "Your clones were added with Echo Easy " + (with.Length > 0 ? with : "0.2.7-beta.1 or older") + ". ";
        foreach (var need in NeedUpdate)
            if (Older(with, need.since) && need.applies(root)) return (true, added + "Press Update clones once: " + need.why + ".");
        bool uploaded = lastUpload != null && lastUpload.ok && lastUpload.tool == EchoEasyAbout.Release && lastUpload.avatar == root.name.Replace("(Clone)", "").Trim();
        return uploaded ? ((bool, string)?)null : (false, added + "You have nothing to press: upload once more and they get the fixes of " + EchoEasyAbout.Release + ".");
    }

    internal static bool Older(string version, string than)
    {
        if (string.IsNullOrEmpty(version)) return true;
        int[] Numbers(string v) => Regex.Matches(v.Split('-')[0], @"\d+").Cast<Match>().Select(m => int.Parse(m.Value)).Concat(new[] { 0, 0, 0 }).Take(3).ToArray();
        int[] a = Numbers(version), b = Numbers(than);
        for (int i = 0; i < 3; i++) if (a[i] != b[i]) return a[i] < b[i];
        return version.Contains("-") && !than.Contains("-");
    }

    internal static string StaleFile()
    {
        string path = ScriptPath();
        return path == null ? null : StaleText(File.ReadAllText(Path.GetFullPath(path)), EchoEasyAbout.Release);
    }

    internal static string StaleText(string code, string running)
    {
        var version = Regex.Match(code, @"const string Version = ""([^""]+)""");
        var beta = Regex.Match(code, @"const string Beta = ""([^""]*)""");
        if (!version.Success) return null;
        string onDisk = version.Groups[1].Value + (beta.Success && beta.Groups[1].Value.Length > 0 ? "-" + beta.Groups[1].Value : "");
        return onDisk == running ? null : onDisk;
    }

    static string ScriptPath() => AssetDatabase.FindAssets("EchoEasyAbout t:MonoScript").Select(AssetDatabase.GUIDToAssetPath)
        .FirstOrDefault(p => p.EndsWith("/Editor/EchoEasyAbout.cs", StringComparison.Ordinal) && File.Exists(Path.GetFullPath(p)));

    internal static void Reload()
    {
        string path = ScriptPath();
        if (path != null) AssetDatabase.ImportAsset(Path.GetDirectoryName(Path.GetDirectoryName(path)).Replace('\\', '/'), ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
    }
}
