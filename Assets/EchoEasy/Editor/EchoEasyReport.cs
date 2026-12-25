using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.SDKBase.Editor.BuildPipeline;

[Serializable]
internal sealed class EchoEasyReport
{
    [Serializable]
    public sealed class Counts
    {
        public int authored;
        public int buildAdded;
        public int total;
        public int cap;
        public bool exact;
    }

    public string kind, avatar, timestamp, unity;
    public string tool, vrcfury, sdk;
    public bool ok;
    public float seconds;
    public Counts constraints = new Counts(), contacts = new Counts(), physBones = new Counts();
    public int syncedBits, menuButtons;
    public string settingsJson;
    public List<EchoBudgetLine> breakdown = new List<EchoBudgetLine>();
    public List<string> errors = new List<string>(), lines = new List<string>();
    public string stoppedBy = "";
    public string reason = "";
    public List<string> others = new List<string>();
    public bool hidden;

    internal static string Folder
    {
        get
        {
            string over = Environment.GetEnvironmentVariable("ECHOEASY_LOG_DIR");
            if (!string.IsNullOrEmpty(over)) return over;
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "EchoEasy");
        }
    }

    public string Write()
    {
        string written = null;
        try
        {
            if (string.IsNullOrEmpty(timestamp)) timestamp = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");
            if (string.IsNullOrEmpty(unity)) unity = Application.unityVersion;
            tool = EchoEasyAbout.Release; vrcfury = EchoEasyAbout.VrcFuryVersion; sdk = EchoEasyAbout.SdkVersion;
            string folder = Folder;
            Directory.CreateDirectory(folder);
            string safeKind = string.IsNullOrEmpty(kind) ? "report" : kind;
            string pretty = JsonUtility.ToJson(this, true);
            string last = Path.Combine(folder, "last-" + safeKind + ".json");
            try
            {
                File.WriteAllText(last, pretty);
                written = last;
            }
            catch (IOException)
            {
                string alt = Path.Combine(folder, "last-" + safeKind + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".json");
                File.WriteAllText(alt, pretty);
                written = alt;
                Debug.LogWarning("[EchoEasy] " + last + " is locked; wrote " + alt);
            }
            try
            {
                File.AppendAllText(Path.Combine(folder, "history.jsonl"), JsonUtility.ToJson(this, false) + "\n");
            }
            catch (IOException ex)
            {
                Debug.LogWarning("[EchoEasy] could not append history.jsonl: " + ex.Message);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[EchoEasy] could not write the " + kind + " report: " + ex.Message);
        }
        Debug.Log($"[EchoEasy] {kind} ok={(ok ? "true" : "false")} report={written ?? "(not written)"}");
        return written;
    }
}

internal static class EchoToolNames
{
    internal const string Echo = "Echo Easy", Sdk = "VRChat SDK", Unknown = "Unity or another tool";

    static readonly (string tool, string name, string frame)[] Known =
    {
        (Echo, @"OCEcho|EchoEasy", @"^(OCEcho|EchoEasy|EchoSps)|/EchoEasy/|/com\.\w+\.echo-easy/"),
        ("Echo Portals", @"Echo Portals|Portal(?=\])", @"^Portal[A-Z]\w*[:.]|/EchoPortals/"),
        ("Modular Avatar", @"Modular ?Avatar", @"^nadena\.dev\.modular_avatar\."),
        ("Avatar Optimizer (AAO)", @"Avatar ?Optimizer \(AAO\)|AAO\b", @"^Anatawa12\.AvatarOptimizer\."),
        ("d4rkAvatarOptimizer", @"d4rkAvatarOptimizer", @"^d4rkAvatarOptimizer|^d4rkpl4y3r\."),
        ("TexTransTool", @"TexTransTool", @"^net\.rs64\."),
        ("lilToon", @"lilToon", @"^lilToon\.|^jp\.lilxyzw\.liltoon"),
        ("lilycalInventory", @"lilycalInventory", @"^jp\.lilxyzw\.lilycalinventory"),
        ("Poiyomi", @"Poiyomi|Thry", @"^(Thry|Poiyomi|Poi)\."),
        ("Avatar Compressor", @"Avatar ?Compressor", @"^dev\.limitex\."),
        ("NDMF", @"NDMF", @"^nadena\.dev\.ndmf\."),
        ("VRCFury", @"VRCFury", @"^VF\."),
        (Sdk, @"VRCSDK|VRChat", @"^VRC\.|^VRCSdk|^VRC_Sdk"),
    };
    const string Start = @"^(\w*Exception: )?";

    internal static string Of(string message, string stack)
    {
        message = message ?? "";
        foreach (var k in Known) if (Regex.IsMatch(message, Start + @"\[(?:" + k.name + ")", RegexOptions.IgnoreCase)) return k.tool;
        foreach (string line in (stack ?? "").Split('\n'))
        {
            string frame = Regex.Replace(line.Trim(), @"^at ", "");
            if (frame.Length == 0 || Regex.IsMatch(frame, @"^(UnityEngine|UnityEditor|System|HarmonyLib|Newtonsoft|Cysharp|\(wrapper)\b")) continue;
            foreach (var k in Known) if (Regex.IsMatch(frame, k.frame)) return k.tool;
            return Unknown;
        }
        foreach (var k in Known) if (Regex.IsMatch(message, Start + "(?:" + k.name + ")", RegexOptions.IgnoreCase)) return k.tool;
        return Unknown;
    }

    internal static string AbortedBy(string message)
    {
        var m = Regex.Match(message ?? "", @"build was aborted because the \w+ '([^']*)'");
        return m.Success ? m.Groups[1].Value : null;
    }
}

internal static class EchoUploadLog
{
    internal const string Kind = "upload";
    static EchoEasyReport open;
    static string plain;
    static readonly List<(string message, string stack)> errors = new List<(string, string)>();
    internal static event Action Written;

    internal static void Begin(GameObject avatar, bool test, bool clones = true)
    {
        Finish();
        plain = null;
        if (test || EditorApplication.isPlayingOrWillChangePlaymode || !avatar || IsTestCopy(Environment.StackTrace)) return;
        string name = avatar.name.Replace("(Clone)", "").Trim();
        if (!clones) { plain = name; return; }
        open = new EchoEasyReport { kind = Kind, avatar = name };
        var settings = avatar.GetComponent<EchoEasySettings>();
        if (settings) open.settingsJson = settings.builtJson;
        errors.Clear();
        Application.logMessageReceived += OnLog;
        EditorApplication.delayCall += Finish;
    }

    static void OnLog(string message, string stack, LogType type)
    {
        if (open == null) return;
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) { if (errors.Count < 100) errors.Add((message, stack)); return; }
        foreach (string line in message.Split('\n'))
            if (open.lines.Count < 200 && (line.StartsWith("[OCEcho", StringComparison.Ordinal) || line.StartsWith("OCECHO_", StringComparison.Ordinal))) open.lines.Add(line.Trim());
    }

    internal static void EchoStopped(string reason)
    {
        if (open == null) return;
        open.stoppedBy = EchoToolNames.Echo;
        open.errors.Add(reason);
        Close(false);
        if (!Application.isBatchMode) EditorApplication.delayCall += EchoEasyWindow.ShowQuietly;
    }

    internal static void Passed(GameObject avatar)
    {
        if (open == null) return;
        open.constraints = Count(avatar.GetComponentsInChildren<VRCConstraintBase>(true).Length, OCEcho.SdkConstraintCap);
        open.contacts = Count(avatar.GetComponentsInChildren<ContactBase>(true).Length, OCEcho.SdkContactCap);
        open.physBones = Count(avatar.GetComponentsInChildren<VRCPhysBone>(true).Length, OCEcho.PhysBoneCap);
        Close(true);
    }

    internal static bool IsTestCopy(string calledBy) => (calledBy ?? "").Contains("VRCFuryTestCopyMenuItem");

    internal static void PassedPlain(GameObject avatar)
    {
        string name = plain;
        plain = null;
        if (name != null && avatar && avatar.name.Replace("(Clone)", "").Trim() == name) Solved(name);
    }

    static EchoEasyReport.Counts Count(int total, int cap) => new EchoEasyReport.Counts { total = total, cap = cap, exact = true };

    internal static void Finish()
    {
        if (open == null) return;
        var (tool, message) = Blame(errors, FullName);
        open.stoppedBy = tool;
        open.errors.Add(message);
        Close(false);
    }

    internal static string FullName(string hook) =>
        OnlyOne(hook, TypeCache.GetTypesDerivedFrom<IVRCSDKPreprocessAvatarCallback>().Where(t => t.Name == hook || t.FullName == hook).Select(t => t.FullName));

    internal static string OnlyOne(string hook, IEnumerable<string> fullNames)
    {
        var names = fullNames.ToArray();
        return names.Select(n => EchoToolNames.Of("", n)).Distinct().Count() == 1 ? names[0] : hook;
    }

    internal static (string tool, string message) Blame(IEnumerable<(string message, string stack)> all, Func<string, string> fullName)
    {
        string hook = all.Select(e => EchoToolNames.AbortedBy(e.message)).LastOrDefault(h => h != null);
        var real = all.Where(e => IsError(e.message)).ToArray();
        if (hook == null)
            return (EchoToolNames.Unknown, real.Length == 0 ? NoError : "It is not known what stopped it. The last error in the Console, which may have nothing to do with it: " + FirstLine(real[real.Length - 1].message));
        string tool = EchoToolNames.Of("", fullName(hook));
        bool Inside((string message, string stack) e) => Regex.IsMatch(e.stack ?? "", @"(?<!\w)" + Regex.Escape(hook) + @"(?!\w)");
        bool ByNdmf((string message, string stack) e) => tool == "NDMF" && Regex.IsMatch(e.stack ?? "", @"(?m)^\s*(at )?nadena\.dev\.ndmf\.");
        var reason = real.LastOrDefault(Inside);
        if (reason.message == null) reason = real.LastOrDefault(e => ByNdmf(e) || tool != EchoToolNames.Unknown && EchoToolNames.Of(e.message, e.stack) == tool);
        if (tool == "NDMF" && reason.message != null)
        {
            string inner = EchoToolNames.Of(reason.message, reason.stack);
            if (inner != EchoToolNames.Unknown && inner != EchoToolNames.Sdk) tool = inner;
        }
        if (tool == EchoToolNames.Unknown) tool = "another tool (" + hook + ")";
        return (tool, reason.message != null ? FirstLine(reason.message) : NoError);
    }

    internal const string NoError = "The build stopped, and no error about it was written to the Console.";

    internal static void Solved(string avatar)
    {
        var last = Last();
        if (last == null || last.ok || last.hidden || last.avatar != avatar.Replace("(Clone)", "").Trim()) return;
        Hide(last);
        Written?.Invoke();
    }

    static void Close(bool ok)
    {
        var report = open;
        open = null;
        Application.logMessageReceived -= OnLog;
        report.ok = ok;
        report.others = Others(errors);
        errors.Clear();
        report.Write();
        Written?.Invoke();
    }

    internal static bool IsError(string message) => EchoToolNames.AbortedBy(message) == null && !(message ?? "").StartsWith("Cancelling DisplayDialog", StringComparison.Ordinal);

    internal static string FirstLine(string message) => (message ?? "").Split('\n')[0].Trim();

    internal static List<string> Others(IEnumerable<(string message, string stack)> all) => all.Where(e => IsError(e.message))
        .Select(e => (tool: EchoToolNames.Of(e.message, e.stack), e.message)).Where(e => e.tool != EchoToolNames.Echo)
        .Select(e => e.tool + ": " + FirstLine(e.message)).Distinct().Take(50).ToList();

    internal static EchoEasyReport Last()
    {
        try
        {
            string path = Path.Combine(EchoEasyReport.Folder, "last-" + Kind + ".json");
            return File.Exists(path) ? JsonUtility.FromJson<EchoEasyReport>(File.ReadAllText(path)) : null;
        }
        catch (Exception) { return null; }
    }

    internal static void Hide(EchoEasyReport report)
    {
        report.hidden = true;
        try { File.WriteAllText(Path.Combine(EchoEasyReport.Folder, "last-" + Kind + ".json"), JsonUtility.ToJson(report, true)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal static class EchoSupportText
{
    static readonly HashSet<string> Harmless = new HashSet<string>(Enum.GetNames(typeof(HumanBodyBones)).Concat(new[]
    {
        "Armature", "Root", "Body", "Face", "Head", "Hair", "Mesh", "Avatar", "Clone", "Clones", "Echo", "Easy", "Unity", "VRChat", "VRCFury", "SPS", "Menu", "Settings",
        "Toggle", "Off", "On", "Update", "Add", "Upload", "Place", "Swap", "Stop", "Loop", "Still", "Puppet", "Left", "Right", "Base Layer", "The", "And", "For", "Not", "New", "None",
        "Default", "Idle", "Assets", "Packages", "Editor", "Untagged", "Main Camera", "Directional Light", "Action", "Gesture", "Additive", "Sitting", "Error", "Exception",
        "Open", "Close", "Closed", "Press", "Build", "Test", "Step", "Tools", "Limit", "Constraint", "Constraints", "Contact", "Contacts", "PhysBone", "PhysBones", "Pose", "Poses", "Plug", "Socket",
        "Layer", "Clip", "State", "Parameter", "Object", "Name", "Wear", "Clothes", "Show", "Hide", "Size", "Hand", "Hands", "Bone", "Bones", "Use", "One", "Two", "Was", "Has", "With"
    }), StringComparer.OrdinalIgnoreCase);
    static readonly Regex OwnPart = new Regex(@"^(OCEcho|Echo(Live|HUD|\d\d))\S*$");
    static readonly string[] ToolPackages =
    {
        "nadena.dev.modular-avatar", "nadena.dev.ndmf", "com.anatawa12.avatar-optimizer", "net.rs64.tex-trans-tool", "jp.lilxyzw.liltoon", "jp.lilxyzw.lilycalinventory",
        "dev.limitex.avatar-compressor", "com.ramtype0.meshia.mesh-simplification", "gogoloco", "lyuma.av3emulator", "vrchat.blackstartx.gesture-manager", "d4rkpl4y3r.d4rkavataroptimizer"
    };

    internal static HashSet<string> Names(GameObject root, EchoEasyReport report)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || Harmless.Contains(name) || OwnPart.IsMatch(name) || name.All(c => char.IsDigit(c) || char.IsPunctuation(c) || char.IsSymbol(c))) return;
            if (name.Length < 3 && name.All(c => c < 128)) return;
            names.Add(name);
            string flat = Regex.Replace(name, @"[^\p{L}\p{N}]", "_");
            if (flat != name && flat.Trim('_').Length > 2) names.Add(flat);
        }
        void Path(string path) { foreach (string part in (path ?? "").Split('/')) Add(part); }
        Add(Environment.UserName); Add(Environment.MachineName);
        Add(new DirectoryInfo(Directory.GetParent(Application.dataPath).FullName).Name); Add(PlayerSettings.productName); Add(PlayerSettings.companyName);
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            Add(scene.name);
            if (scene.isLoaded) foreach (var top in scene.GetRootGameObjects()) Add(top.name);
        }
        if (report != null) { Add(report.avatar); Path(report.avatar); }
        if (!root) return names;
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) Path(t.name);
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            foreach (var m in r.sharedMaterials) if (m) { Add(m.name); Add(m.name.Replace("(Instance)", "")); }
            if (r is SkinnedMeshRenderer s && s.sharedMesh) { Add(s.sharedMesh.name); for (int i = 0; i < s.sharedMesh.blendShapeCount; i++) Add(s.sharedMesh.GetBlendShapeName(i)); }
        }
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        if (descriptor)
        {
            var seen = new HashSet<VRCExpressionsMenu>();
            void Walk(VRCExpressionsMenu menu)
            {
                if (!menu || !seen.Add(menu) || menu.controls == null) return;
                Add(menu.name);
                foreach (var c in menu.controls) if (c != null) { Path(c.name); Path(c.parameter?.name); Walk(c.subMenu); }
            }
            Walk(descriptor.expressionsMenu);
            if (descriptor.expressionParameters && descriptor.expressionParameters.parameters != null)
                foreach (var p in descriptor.expressionParameters.parameters) Path(p?.name);
            foreach (var layer in (descriptor.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]).Concat(descriptor.specialAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]))
            {
                var c = layer.animatorController as UnityEditor.Animations.AnimatorController;
                if (!c) continue;
                Add(c.name);
                foreach (var l in c.layers) { Path(l.name); if (l.stateMachine) foreach (var state in l.stateMachine.states) if (state.state) Add(state.state.name); }
                foreach (var p in c.parameters) Path(p.name);
                foreach (var clip in c.animationClips) if (clip) Add(clip.name);
            }
        }
        foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!component || component is EchoEasySettings) continue;
            string type = component.GetType().FullName ?? "";
            if (!type.StartsWith("VF.", StringComparison.Ordinal) && !type.StartsWith("nadena.dev.", StringComparison.Ordinal) && !type.StartsWith("jp.lilxyzw.", StringComparison.Ordinal)
                && !type.StartsWith("net.", StringComparison.Ordinal)) continue;
            using (var so = new SerializedObject(component))
            {
                var it = so.GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.String) Path(it.stringValue);
                    else if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue && !(it.objectReferenceValue is MonoScript)) Add(it.objectReferenceValue.name);
            }
        }
        var settings = root.GetComponent<EchoEasySettings>();
        if (settings)
        {
            Path(settings.menuFolder);
            if (settings.cloneBody) foreach (var t in settings.cloneBody.GetComponentsInChildren<Transform>(true)) Path(t.name);
            foreach (string path in settings.spsSkip ?? new List<string>()) Path(path);
        }
        return names;
    }

    static readonly Regex Ids = new Regex(@"\b(?:avtr|usr|wrld|file|grp|prnt)_[0-9A-Fa-f-]{6,}");
    static readonly Regex Mail = new Regex(@"[^\s@""<>]+@[^\s@'""<>]+\.\w+");
    const string Slash = @"(?:[\\/]|%(?:25)*(?:5C|2F))", Colon = @"(?::|%(?:25)*3A)", Rest = @"[^\r\n""]*";
    static readonly Regex PcPath = new Regex(@"\bfile" + Colon + Slash + Rest
        + @"|(?:(?<![A-Za-z])|(?<=%(?:5C|2F)))[A-Za-z]" + Colon + Slash + Rest
        + @"|\\\\[^\s""]" + Rest + @"|(?<![:\w/])//[^\s/""]+/" + Rest + @"|(?<![\w.])\.\.[\\/]" + Rest
        + "|(?:" + Slash + @"|(?<!\w))(?:Users|home|Volumes|mnt|AppData|Documents and Settings)" + Slash + @"[^\r\n]*", RegexOptions.IgnoreCase);
    const string OwnFile = @"EchoEasy[\\/][A-Za-z0-9_./\\]+\.(?:cs|shader)\b(?::\d+)?";
    static readonly Regex AssetPath = new Regex(@"\bAssets" + Slash + "(?!" + OwnFile + ")" + Rest + @"|\bPackages[\\/](?:com\.vrcfury\.temp|nadena\.dev\.ndmf[\\/]__Generated)" + Rest);
    static readonly Regex Quoted = new Regex(@"(?<![\p{L}\p{N}])'(?=[^\s'])(?:[^'\r\n]|'(?=[\p{L}\p{N}]))*(?:'(?![\p{L}\p{N}])(?:[^'\r\n]*[^\s'(\[]'(?![\p{L}\p{N}]))*|(?=[\r\n]|$))"
        + @"|""[^""\r\n]+(?:""|(?=[\r\n]|$))|`[^`\r\n]+(?:`|(?=[\r\n]|$))"
        + @"|[\u201c\u201e][^\r\n]*?(?:[\u201d\u201c]|(?=[\r\n]|$))|[\u2018\u201a](?:[^\u2019\r\n]|\u2019(?=[\p{L}\p{N}]))*(?:\u2019|(?=[\r\n]|$))|\u00ab[^\u00bb\r\n]*\u00bb?|[\u300c\u300e][^\u300d\u300f\r\n]*[\u300d\u300f]?");
    static readonly Regex NotAscii = new Regex(@"[^\x00-\x7F]+(?:[ _-]+[^\x00-\x7F]+)*");

    internal const string LastLine = "Names and folder paths that Echo Easy found were replaced. One can still be left: read this before you send it.\n";
    internal static string[] UserNamesForTests;
    static string[] UserNames() => UserNamesForTests ?? new[] { Environment.UserName, System.IO.Path.GetFileName((Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "").TrimEnd('\\', '/')) };

    static readonly string Known = string.Join("|", ToolPackages.Concat(new[] { "Echo Easy", "VRCFury", "Unity", "Last action", "Also in the project", "Constraints", "Contacts", "PhysBones", "Synced bits", "estimated" }).Select(Regex.Escape));

    internal static string HideUser(string text, params string[] userNames)
    {
        if (string.IsNullOrEmpty(text)) return "";
        const string before = @"(?:(?<!\p{L})|(?<=%[0-9A-F]{2}))";
        var any = new List<string>();
        foreach (string name in (userNames ?? new string[0]).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Composed(n.Trim())).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string Word(string part)
            {
                string p = Flexible(part);
                bool shorter = part.Count(char.IsLetterOrDigit) <= 3 && part.All(c => c < 0x2e80);
                return shorter ? before + p + @"(?:(?!\p{L})|(?-i:(?<=\p{Ll})(?=\p{Lu})))" : p;
            }
            any.Add(Word(name));
            string letters = new string(name.Where(char.IsLetterOrDigit).ToArray());
            if (letters.Length > 4) any.Add(Flexible(letters.Substring(0, 4)) + @"[^\s\\/~]{0,4}~\d");
            var parts = Regex.Matches(name, @"\p{Lu}?\p{Ll}+|[\p{L}]+").Cast<Match>().Select(m => m.Value).Where(v => v.Length > 2 && v.Length < name.Length);
            foreach (string part in parts) any.Add(before + Flexible(part) + @"(?!\p{L})");
        }
        if (any.Count == 0) return text;
        text = Regex.Replace(text, @"(?<kept><(?:avatar|path|id|mail|text|user|object \d+)>|(?<![\p{L}\p{N}])(?:" + Known + @")(?![\p{L}\p{N}]))|" + string.Join("|", any.OrderByDescending(p => p.Length)),
            m => m.Groups["kept"].Success ? m.Value : "<user>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return Regex.Replace(text, @"[\p{L}\p{N}]*(?:<user>[\p{L}\p{N}]*)+", "<user>");
    }

    static string Flexible(string name)
    {
        const string gap = @"(?:(?:%(?:25)*[0-9A-F]{2})+|[^\p{L}\p{N}\r\n<>]{0,3})";
        var p = new StringBuilder();
        bool open = false;
        foreach (char c in name)
        {
            if (!char.IsLetterOrDigit(c)) { open = p.Length > 0; continue; }
            if (open) { p.Append(gap); open = false; }
            if (c < 128) { p.Append(c); if (char.IsLetter(c)) p.Append(@"\p{Mn}*"); continue; }
            string plain = new string(c.ToString().Normalize(NormalizationForm.FormD).Where(x => x < 128).ToArray());
            string coded = string.Concat(Encoding.UTF8.GetBytes(c.ToString()).Select(b => "%(?:25)*" + b.ToString("X2")));
            p.Append("(?:").Append(c).Append(plain.Length > 0 ? "|" + plain + @"\p{Mn}*" : "").Append("|").Append(coded).Append(@"|[_?\ufffd])");
        }
        return p.Length > 0 ? p.ToString() : Regex.Escape(name);
    }

    static string Composed(string text) { try { return text.Normalize(); } catch (ArgumentException) { return text; } }

    internal static string Scrub(string text, ICollection<string> names, bool quotes, Dictionary<string, int> numbers = null, string avatar = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        numbers = numbers ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        text = Composed(text);
        text = PcPath.Replace(text, m => { var own = Regex.Match(m.Value, @"Assets[\\/]" + OwnFile); return own.Success ? own.Value.Replace('\\', '/') : "<path>"; });
        text = AssetPath.Replace(text, m => m.Value.EndsWith(")", StringComparison.Ordinal) ? "<path>)" : "<path>");
        text = Ids.Replace(text, "<id>");
        text = Mail.Replace(text, "<mail>");
        if (names != null && names.Count > 0)
        {
            string any = string.Join("|", names.Select(Composed).OrderByDescending(n => n.Length).Select(Regex.Escape));
            text = Regex.Replace(text, @"(?<![\p{L}\p{N}<])(?:" + any + @")(?![\p{L}\p{N}])", m =>
            {
                if (string.Equals(m.Value, avatar, StringComparison.OrdinalIgnoreCase)) return "<avatar>";
                if (!numbers.TryGetValue(m.Value, out int n)) numbers[m.Value] = n = numbers.Count + 1;
                return "<object " + n + ">";
            }, quotes ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant);
        }
        text = HideUser(text, UserNames());
        if (quotes) text = Quoted.Replace(text, m => Regex.IsMatch(m.Value.Trim('\'', '"', '`'), @"^(<object \d+>|<avatar>|<path>|<user>)$") ? m.Value : "'<text>'");
        return NotAscii.Replace(text, "<text>");
    }

    internal static string Build(EchoEasyReport report, GameObject root) => HideUser(Text(report, root), UserNames()) + LastLine;

    static string Text(EchoEasyReport report, GameObject root)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        root = AvatarOf(report, root);
        var settings = root ? root.GetComponent<EchoEasySettings>() : null;
        string Or(string value, string other) => string.IsNullOrEmpty(value) ? other : value;
        var text = new StringBuilder();
        text.Append($"Echo Easy {Or(report?.tool, EchoEasyAbout.Release)} | VRCFury {Or(report?.vrcfury, EchoEasyAbout.VrcFuryVersion)} | SDK {Or(report?.sdk, EchoEasyAbout.SdkVersion)} | Unity {Or(report?.unity, Application.unityVersion)}\n");
        if (report != null && !string.IsNullOrEmpty(report.tool) && report.tool != EchoEasyAbout.Release) text.Append("(now Echo Easy " + EchoEasyAbout.Release + ")\n");
        text.Append("Last action: ").Append(report == null ? "none" : string.Format(inv, "{0}, {1}{2}{3}", report.kind, report.ok ? "ok" : "failed",
            report.stoppedBy.Length > 0 ? " (" + report.stoppedBy + ")" : "", report.seconds > 0f ? $", {report.seconds.ToString("0", inv)} s" : "")).Append('\n');
        EchoEasySettings.Choices choices = null;
        try { if (!string.IsNullOrEmpty(report?.settingsJson)) choices = JsonUtility.FromJson<EchoEasySettings.Choices>(report.settingsJson); } catch (ArgumentException) { }
        if (choices == null && settings) choices = settings.Current();
        if (choices != null) text.Append("Setup: ").Append(Setup(choices, settings, root)).Append('\n');
        if (report != null && report.constraints.total > 0)
            text.Append(string.Format(inv, "Constraints {0:N0} of {1:N0} ({2}) | Contacts {3} of {4} | PhysBones {5} of {6} | Synced bits {7}\n", report.constraints.total, report.constraints.cap,
                report.constraints.exact ? "exact" : "estimated", report.contacts.total, report.contacts.cap, report.physBones.total, report.physBones.cap, report.syncedBits));
        try
        {
            var tools = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Where(p => ToolPackages.Contains(p.name)).Select(p => p.name + " " + p.version).ToArray();
            string messages = report == null ? "" : root || report.errors.Count + report.others.Count == 0 ? Messages(report, root)
                : "(The messages are left out: this avatar is not in the open scene, so its names could not be replaced. Open its scene and press Copy for support again.)\n";
            if (tools.Length > 0) text.Append("Also in the project: ").Append(string.Join(", ", tools)).Append('\n');
            text.Append(messages);
        }
        catch (Exception ex) { text.Append("(The messages could not be cleaned, so they are left out: ").Append(ex.GetType().Name).Append(")\n"); }
        return text.ToString();
    }

    static GameObject AvatarOf(EchoEasyReport report, GameObject picked)
    {
        if (report == null || string.IsNullOrEmpty(report.avatar)) return picked;
        bool Same(GameObject g) => g && g.name.Replace("(Clone)", "").Trim() == report.avatar.Replace("(Clone)", "").Trim();
        if (Same(picked)) return picked;
        return Resources.FindObjectsOfTypeAll<VRCAvatarDescriptor>().Select(d => d.gameObject).FirstOrDefault(g => Same(g) && !OCEcho.NotInScene(g));
    }

    static string Messages(EchoEasyReport report, GameObject root)
    {
        var names = Names(root, report);
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string avatar = report.avatar ?? "";
        string Clean(string line, bool foreign)
        {
            line = Scrub(line, names, foreign, numbers, avatar);
            return line.Length <= 400 ? line : line.Substring(0, 400) + "...";
        }
        bool Foreign(string error) => report.others.Any(o => o.EndsWith(": " + error, StringComparison.Ordinal)) || !EchoUploadLog.IsError(error);
        var text = new StringBuilder();
        bool stoppedByOther = report.stoppedBy.Length > 0 && report.stoppedBy != EchoToolNames.Echo;
        var own = report.errors.Distinct().Where(e => !Foreign(e)).Take(8).Select(e => Clean(e, stoppedByOther)).ToArray();
        if (own.Length > 0) text.Append("Errors:").Append('\n');
        foreach (string line in own) text.Append("  ").Append(line).Append('\n');
        if (report.others.Count > 0) text.Append("Errors from other tools:").Append('\n');
        foreach (string other in report.others.Take(8))
        {
            int at = other.IndexOf(": ", StringComparison.Ordinal);
            text.Append("  ").Append(at < 0 ? Clean(other, true) : other.Substring(0, at + 2) + Clean(other.Substring(at + 2), true)).Append('\n');
        }
        return text.ToString();
    }

    static string Setup(EchoEasySettings.Choices c, EchoEasySettings settings, GameObject root)
    {
        bool still = c.kind == EchoEasySettings.CloneKind.Still;
        var parts = new List<string> { c.kind.ToString(), c.clones + (c.clones == 1 ? " clone" : " clones") };
        if (!still) { parts.Add(c.posesPerSecond + " poses/s"); parts.Add(c.poses + " poses"); if (c.smoothCurve) parts.Add("smooth curve"); }
        int frozen = EchoEasySettings.StillAmong(c.kind, c.clones, c.stillClones);
        if (frozen > 0) parts.Add(frozen + " of them frozen");
        foreach (var (on, name) in new[] { (c.arrival != EchoEasySettings.Arrival.None, "appear " + c.arrival), (c.slowChange != EchoEasySettings.SlowChange.None, "slow " + c.slowChange), (c.headsTurn, "heads"),
            (c.bubble, "bubble"), (c.pocket, "pocket"), (c.hop, "hop"), (c.decoy, "vanish"), (c.speeds, "speed") })
            if (on) parts.Add(name);
        parts.Add("size " + c.cloneSize.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        parts.Add("hands " + c.hands);
        parts.Add("swap " + (c.swap.Any(x => x) ? "on" : "off"));
        parts.Add("every outfit " + (c.everyOutfit ? "on" : "off"));
        if (settings) parts.Add("SPS " + (OCEcho.FromSettings(settings, root).Sps ? "on" : "off"));
        if (!string.IsNullOrEmpty(c.cloneBody)) parts.Add("another clone body");
        if (c.hiddenOnClones.Count > 0) parts.Add(c.hiddenOnClones.Count + " hidden on clones");
        if (settings)
        {
            var e = OCEcho.EstimateFor(root, settings);
            if (e.NotCopied.Length > 0) parts.Add(e.NotCopied.Length + (e.NotCopied.Length == 1 ? " prop" : " props") + " not on the clones");
            if (!OCEcho.IsAdded(root)) parts.Add("no clones on the avatar");
            else if (settings.ChangedSinceAdd) parts.Add("settings changed since Add");
        }
        return string.Join(", ", parts);
    }
}
