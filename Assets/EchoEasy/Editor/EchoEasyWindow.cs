using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using T = EchoEasyText;

public sealed class EchoEasyWindow : EditorWindow
{
    static readonly HumanBodyBones[] SkippableBones =
    {
        HumanBodyBones.LeftEye, HumanBodyBones.RightEye, HumanBodyBones.Jaw, HumanBodyBones.UpperChest,
        HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, HumanBodyBones.Neck
    };

    VRCAvatarDescriptor avatar;
    Vector2 scroll;
    string message = "";
    MessageType messageType = MessageType.None;
    string goalWhy = "";
    EchoEasyReport lastTest;
    bool showTerms, showWhy, showBones, showSps, newFolder;
    OCEcho.Estimate cachedEstimate;
    List<(string path, int plugs, int sockets)> cachedPieces;
    List<string> cachedFolders;
    string[] cachedLate;
    GameObject cachedFor;

    void Invalidate() { cachedEstimate = null; cachedPieces = null; cachedFolders = null; cachedLate = null; }
    void OnFocus() => Invalidate();
    void OnHierarchyChange() => Invalidate();
    void OnProjectChange() => Invalidate();

    [MenuItem("Tools/Echo Easy")]
    public static void Open() => GetWindow<EchoEasyWindow>("Echo Easy").Show();

    void OnEnable()
    {
        if (!avatar) avatar = PickAvatar();
    }

    static VRCAvatarDescriptor PickAvatar()
    {
        var selected = Selection.activeGameObject ? Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>() : null;
        if (selected) return selected;
        var all = FindObjectsOfType<VRCAvatarDescriptor>();
        return all.Length == 1 ? all[0] : null;
    }

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        try { DrawWindow(); }
        finally { EditorGUILayout.EndScrollView(); }
    }

    void DrawWindow()
    {
        EditorGUILayout.LabelField("Echo Easy", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Record yourself, and a clone replays it where you placed it.", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.LabelField("Version " + EchoEasyAbout.Release, EditorStyles.miniLabel);
        EditorGUILayout.Space();
        if (!EchoEasyAbout.HasVrcFury)
        {
            EditorGUILayout.HelpBox(EchoEasyAbout.NeedsVrcFury, MessageType.Error);
            return;
        }

        avatar = (VRCAvatarDescriptor)EditorGUILayout.ObjectField("Your avatar", avatar, typeof(VRCAvatarDescriptor), true);
        if (!avatar)
        {
            EditorGUILayout.HelpBox("Drag your avatar (the object with the VRC Avatar Descriptor) from the scene into the box above.", MessageType.Info);
            return;
        }
        if (OCEcho.NotInScene(avatar.gameObject))
        {
            EditorGUILayout.HelpBox(T.NotInScene, MessageType.Warning);
            return;
        }
        var root = avatar.gameObject;
        var settings = root.GetComponent<EchoEasySettings>();
        if (!settings)
        {
            if (GUILayout.Button("Start: set up Echo Easy on this avatar", GUILayout.Height(32)))
            {
                settings = root.AddComponent<EchoEasySettings>();
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
                settings.posesPerSecond = 8;
                settings.poses = 40;
                settings.clones = 1;
                settings.swap = new List<bool> { false };
            }
            return;
        }

        if (cachedFor != root)
        {
            if (cachedFor) { lastTest = null; message = ""; goalWhy = ""; }
            Invalidate(); cachedFor = root;
        }
        if (ClampClones(settings)) { OCEcho.SaveSettings(settings); Invalidate(); }
        var estimate = cachedEstimate ?? (cachedEstimate = OCEcho.EstimateFor(root, settings));
        DrawGoals(settings, estimate);
        DrawResult(settings, estimate);
        EditorGUILayout.Space();
        DrawChoices(root, settings);
        EditorGUILayout.Space();
        DrawActions(root, settings, estimate);
        if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, messageType);
        DrawTest();
        EditorGUILayout.Space();
        DrawWhy(estimate);
        DrawTerms();
        DrawHelp();
    }

    static void DrawHelp()
    {
        EditorGUILayout.Space();
        if (!GUILayout.Button(T.Reports)) return;
        System.IO.Directory.CreateDirectory(EchoEasyReport.Folder);
        EditorUtility.OpenWithDefaultApp(EchoEasyReport.Folder);
    }

    void DrawGoals(EchoEasySettings s, OCEcho.Estimate e)
    {
        EditorGUILayout.LabelField("Goal", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(e.Plan == null))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(T.GoalLongest)) ApplyGoal(s, e, EchoGoals.Longest);
            if (GUILayout.Button(T.GoalMost)) ApplyGoal(s, e, EchoGoals.Most);
            if (GUILayout.Button(T.GoalSmoothest)) ApplyGoal(s, e, EchoGoals.Smoothest);
            if (GUILayout.Button(T.GoalStill)) ApplyGoal(s, e, EchoGoals.Still);
        }
        if (!string.IsNullOrEmpty(goalWhy)) EditorGUILayout.LabelField(goalWhy, EditorStyles.wordWrappedMiniLabel);
    }

    void ApplyGoal(EchoEasySettings s, OCEcho.Estimate e, string goal)
    {
        var result = EchoEasyApi.ApplyGoal(s, e, goal);
        goalWhy = result.Why;
        if (result.Ok) { lastTest = null; Invalidate(); }
    }

    void DrawResult(EchoEasySettings s, OCEcho.Estimate e)
    {
        EditorGUILayout.Space();
        if (e.Error != null)
        {
            EditorGUILayout.HelpBox(e.Error, MessageType.Error);
            return;
        }
        string what = s.kind == EchoEasySettings.CloneKind.Still
            ? $"{s.clones} still clone{(s.clones == 1 ? "" : "s")}"
            : $"{s.clones} clone{(s.clones == 1 ? "" : "s")} x {e.Seconds:0.#} s loop at {s.posesPerSecond} poses/s" + (s.smoothCurve ? ", smooth curve" : "");
        string hands = T.HandLabels[(int)s.hands].Split(':')[0].Replace(" (free)", "");
        EditorGUILayout.LabelField(what + $" | hands: {hands}" + (e.Sps ? " | SPS" : ""), EditorStyles.boldLabel);

        string tag = e.Exact ? "exact" : "estimated";
        Bar($"Constraints: {e.BuiltTotal:N0} of {OCEcho.SdkConstraintCap:N0} ({tag})", e.BuiltTotal / (float)OCEcho.SdkConstraintCap);
        if (e.Exact)
            Bar($"Contacts: {e.ContactsNow + e.BuildContacts} of {OCEcho.SdkContactCap} (exact)", (e.ContactsNow + e.BuildContacts) / (float)OCEcho.SdkContactCap);
        else
            Bar($"Contacts: {e.ContactsNow}{(e.Sps ? " + the SPS copies" : "")} of {OCEcho.SdkContactCap} (estimated)", e.ContactsNow / (float)OCEcho.SdkContactCap);
        int physBones = e.PhysBonesAfter + e.BuildPhysBones;
        Bar($"PhysBones: {physBones} of {OCEcho.PhysBoneCap} ({tag})", physBones / (float)OCEcho.PhysBoneCap);
        EditorGUILayout.LabelField(e.Exact ? T.Exact : T.Estimated, EditorStyles.wordWrappedMiniLabel);

        if (e.OptimizerNote != null) EditorGUILayout.HelpBox(e.OptimizerNote, MessageType.Info);
        if (e.NotCopied.Length > 0) EditorGUILayout.HelpBox(T.NotCopied(e.NotCopied), MessageType.Info);
        if (e.SameName.Length > 0) EditorGUILayout.HelpBox(T.SameName(e.SameName), MessageType.Warning);
        if (e.BuiltTotal > OCEcho.SdkConstraintCap)
            EditorGUILayout.HelpBox("Too many constraints for VRChat. Press a goal button, make the loop shorter, lower the poses per second, or use fewer clones.", MessageType.Error);
        else if (e.Exact && e.ContactsNow + e.BuildContacts > OCEcho.SdkContactCap)
            EditorGUILayout.HelpBox("Too many contacts for VRChat. Untick SPS pieces the clones do not need, or use fewer clones.", MessageType.Error);
        if (physBones > OCEcho.PhysBoneCap) EditorGUILayout.HelpBox(T.TooManyPhysBones(physBones, e.PhysBonesEach), MessageType.Error);
    }

    static void Bar(string label, float fill)
    {
        var rect = EditorGUILayout.GetControlRect(false, 18);
        EditorGUI.ProgressBar(rect, Mathf.Clamp01(fill), label);
    }

    void DrawChoices(GameObject root, EchoEasySettings s)
    {
        EditorGUI.BeginChangeCheck();
        Undo.RecordObject(s, "Echo Easy settings");

        EditorGUILayout.LabelField("Loop", EditorStyles.boldLabel);
        s.kind = (EchoEasySettings.CloneKind)EditorGUILayout.Popup(T.Kind, (int)s.kind, new[] { new GUIContent("Loop (replays a recording)"), new GUIContent("Still (holds one pose)") });
        s.clones = EditorGUILayout.IntSlider(T.Clones, s.clones, 1, EchoGoals.MaxClones);
        if (s.kind == EchoEasySettings.CloneKind.Loop)
        {
            int rateIndex = Array.IndexOf(EchoGoals.Rates, s.posesPerSecond);
            var rateLabels = EchoGoals.Rates.Select(r => new GUIContent(RateLabel(r))).ToList();
            if (rateIndex < 0) { rateLabels.Add(new GUIContent(RateLabel(s.posesPerSecond))); rateIndex = rateLabels.Count - 1; }
            float seconds = s.poses / (float)Math.Max(1, s.posesPerSecond);
            EditorGUI.BeginChangeCheck();
            int newIndex = EditorGUILayout.Popup(T.Rate, rateIndex, rateLabels.ToArray());
            float newSeconds = EditorGUILayout.Slider(T.Seconds, seconds, 0.1f, 15f);
            if (EditorGUI.EndChangeCheck())
            {
                int rate = newIndex < EchoGoals.Rates.Length ? EchoGoals.Rates[newIndex] : s.posesPerSecond;
                s.posesPerSecond = rate;
                s.poses = Mathf.Max(2, Mathf.RoundToInt(newSeconds * rate));
            }
            using (new EditorGUI.DisabledScope(s.poses > EchoGoals.SmoothMaxPoses && !s.smoothCurve))
                s.smoothCurve = EditorGUILayout.Toggle(T.Smooth, s.smoothCurve);
            if (s.smoothCurve && s.poses > EchoGoals.SmoothMaxPoses)
                EditorGUILayout.HelpBox($"The smooth curve is meant for loops of {EchoGoals.SmoothMaxPoses} poses or fewer; this loop has {s.poses}.", MessageType.Info);
            using (new EditorGUI.DisabledScope(s.smoothCurve))
            {
                bool auto = s.loopBlendSeconds < 0f;
                auto = EditorGUILayout.Toggle(T.BlendAuto, auto);
                if (auto) s.loopBlendSeconds = -1f;
                else s.loopBlendSeconds = EditorGUILayout.Slider(T.Blend, Mathf.Max(0f, s.loopBlendSeconds), 0f, Mathf.Max(0f, (s.poses - 1) / (float)Math.Max(1, s.posesPerSecond)));
            }
            if (s.smoothCurve) EditorGUILayout.LabelField("The smooth curve joins the end to the start itself, so the loop blend is off.", EditorStyles.wordWrappedMiniLabel);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Hands and bones", EditorStyles.boldLabel);
        int hand = EditorGUILayout.Popup(T.Hands, (int)s.hands,
            T.HandLabels.Select((l, i) => new GUIContent(l, T.HandTips[i])).ToArray());
        s.hands = (EchoEasySettings.HandMode)hand;
        EditorGUILayout.LabelField(T.HandTips[hand], EditorStyles.wordWrappedMiniLabel);
        s.toes = EditorGUILayout.Toggle(T.Toes, s.toes);
        showBones = EditorGUILayout.Foldout(showBones, T.SkipBones, true);
        if (showBones)
        {
            var animator = root.GetComponent<Animator>();
            EditorGUI.indentLevel++;
            foreach (var bone in SkippableBones)
            {
                if (!animator || !animator.isHuman || !animator.GetBoneTransform(bone)) continue;
                string name = bone.ToString();
                bool skip = s.skipBones.Contains(name);
                bool now = EditorGUILayout.Toggle("Leave out " + ObjectNames.NicifyVariableName(name), skip);
                if (now && !skip) s.skipBones.Add(name);
                if (!now && skip) s.skipBones.Remove(name);
            }
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Clone body", EditorStyles.boldLabel);
        s.cloneBody = (GameObject)EditorGUILayout.ObjectField(T.Body, s.cloneBody, typeof(GameObject), true);
        if (OCEcho.IsSelfBody(root, s.cloneBody))
        {
            EditorGUILayout.HelpBox("This is your own avatar or something inside it. Leave Clone body empty for clones that look like you. To play your recording on a different avatar, pick one that is not inside yours.", MessageType.Error);
            if (GUILayout.Button("Clear clone body")) { s.cloneBody = null; GUI.changed = true; }
        }
        if (s.cloneBody && s.swap.Take(s.clones).Any(x => x))
            EditorGUILayout.HelpBox("Swap needs your own body. Turn off 'Can swap' or clear the clone body.", MessageType.Warning);

        DrawSps(root, s);
        DrawMenu(root, s);

        while (s.swap.Count < s.clones) s.swap.Add(s.swap.Count > 0 && s.swap[s.swap.Count - 1]);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Swap places", EditorStyles.boldLabel);
        for (int i = 0; i < s.clones; i++)
            s.swap[i] = EditorGUILayout.Toggle(new GUIContent("Clone " + (i + 1).ToString("D2") + " can swap", T.Swap.tooltip), s.swap[i]);
        if (s.swap.Take(s.clones).Any(x => x) && s.spsSkip.Count > 0 && OCEcho.HasSps(root))
            EditorGUILayout.HelpBox("While you are swapped, your SPS follows the clones' SPS choice: pieces the clones do not carry are off for you too until you swap back.", MessageType.Info);

        EditorGUILayout.Space();
        s.cloneSize = EditorGUILayout.Slider(T.CloneSize, EchoEasySettings.ClampSize(s.cloneSize), EchoEasySettings.MinSize, EchoEasySettings.MaxSize);
        s.everyOutfit = EditorGUILayout.Toggle(T.EveryOutfit, s.everyOutfit);
        s.stopIfClonesCantWear = EditorGUILayout.ToggleLeft(T.StopIfCantWear, s.stopIfClonesCantWear);
        var so = new SerializedObject(s);
        EditorGUILayout.PropertyField(so.FindProperty("hideOnClones"), T.Hide, true);
        so.ApplyModifiedProperties();

        if (EditorGUI.EndChangeCheck())
        {
            OCEcho.SaveSettings(s);
            lastTest = null;
            goalWhy = "";
            Invalidate();
        }
    }

    void DrawSps(GameObject root, EchoEasySettings s)
    {
        if (!OCEcho.HasSps(root)) return;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("SPS", EditorStyles.boldLabel);
        if (!EchoEasyAbout.CanCopySps)
        {
            EditorGUILayout.HelpBox(EchoEasyAbout.Sps3Note, MessageType.Info);
            return;
        }
        var pieces = cachedPieces ?? (cachedPieces = OCEcho.SpsPieceCounts(root));
        int kept = pieces.Count(p => !s.spsSkip.Contains(p.path));
        bool carry = EditorGUILayout.Toggle(T.SpsCarry, kept > 0);
        if (!carry && kept > 0) { s.spsSkip = pieces.Select(p => p.path).ToList(); return; }
        if (carry && kept == 0) { s.spsSkip.Clear(); kept = pieces.Count; }
        if (!carry) { EditorGUILayout.LabelField("The clones have no SPS: fewer contacts, and more than 4 clones are allowed.", EditorStyles.wordWrappedMiniLabel); return; }
        s.clonesStartWithSps = EditorGUILayout.Toggle(T.SpsStart, s.clonesStartWithSps);
        showSps = EditorGUILayout.Foldout(showSps, new GUIContent(SpsPiecesLabel(pieces, s.spsSkip), T.SpsPieces.tooltip), true);
        if (!showSps) return;
        EditorGUI.indentLevel++;
        foreach (var piece in pieces)
        {
            bool on = !s.spsSkip.Contains(piece.path);
            bool now = EditorGUILayout.ToggleLeft(new GUIContent(SpsPieceLabel(piece), piece.path), on);
            if (now && !on) s.spsSkip.Remove(piece.path);
            if (!now && on) s.spsSkip.Add(piece.path);
        }
        if (kept == 0) EditorGUILayout.LabelField("No pieces ticked: the clones carry no SPS.", EditorStyles.wordWrappedMiniLabel);
        EditorGUI.indentLevel--;
    }

    static string SpsPiecesLabel(List<(string path, int plugs, int sockets)> pieces, List<string> skip) =>
        $"{T.SpsPieces.text}: {pieces.Where(p => !skip.Contains(p.path)).Sum(p => p.plugs + p.sockets)} of {pieces.Sum(p => p.plugs + p.sockets)}";

    static string SpsPieceLabel((string path, int plugs, int sockets) piece)
    {
        string Named(int n, string one) => n == 0 ? null : n == 1 ? one : n + " " + one + "s";
        return $"{OCEcho.SpsPieceName(piece.path)} ({string.Join(" + ", new[] { Named(piece.plugs, "plug"), Named(piece.sockets, "socket") }.Where(x => x != null))}, about {piece.plugs * 4 + piece.sockets * 2} contacts per clone)";
    }

    internal static string[] SpsPieceLabels(GameObject root)
    {
        var pieces = OCEcho.SpsPieceCounts(root);
        return new[] { SpsPiecesLabel(pieces, new List<string>()) }.Concat(pieces.Select(SpsPieceLabel)).ToArray();
    }

    internal static bool ClampClones(EchoEasySettings s)
    {
        if (s.clones <= EchoGoals.MaxClones) return false;
        s.clones = EchoGoals.MaxClones;
        return true;
    }

    internal static string RateLabel(int rate) => rate + " per second";
    internal static string MenuLabel(string folder) => folder.Replace("/", " > ");

    internal static List<string> MenuFolders(GameObject root)
    {
        var folders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var descriptor = root.GetComponent<VRCAvatarDescriptor>();
        var seen = new HashSet<VRCExpressionsMenu>();
        void Walk(VRCExpressionsMenu menu, string prefix)
        {
            if (!menu || !seen.Add(menu) || menu.controls == null) return;
            foreach (var control in menu.controls)
            {
                if (control == null || control.type != VRCExpressionsMenu.Control.ControlType.SubMenu || string.IsNullOrEmpty(control.name)) continue;
                string path = prefix.Length == 0 ? control.name : prefix + "/" + control.name;
                folders.Add(path);
                Walk(control.subMenu, path);
            }
        }
        if (descriptor && descriptor.customExpressions) Walk(descriptor.expressionsMenu, "");
        foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!component || component.GetType().FullName != "VF.Model.VRCFury") continue;
            var it = new SerializedObject(component).GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.String || (it.name != "path" && it.name != "menuPath")) continue;
                string value = it.stringValue ?? "";
                int slash = value.LastIndexOf('/');
                if (slash <= 0) continue;
                string folder = value.Substring(0, slash);
                for (int i = folder.IndexOf('/'); i > 0; i = folder.IndexOf('/', i + 1)) folders.Add(folder.Substring(0, i));
                folders.Add(folder);
            }
        }
        folders.RemoveWhere(f => f.StartsWith("Clones", StringComparison.OrdinalIgnoreCase));
        return folders.ToList();
    }

    void DrawMenu(GameObject root, EchoEasySettings s)
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Menu", EditorStyles.boldLabel);
        var folders = cachedFolders ?? (cachedFolders = MenuFolders(root));
        string current = s.menuFolder ?? "";
        var options = new List<string> { "Top page" };
        options.AddRange(folders);
        if (current.Length > 0 && !folders.Contains(current)) options.Add(current);
        options.Add("New folder...");
        int index = newFolder ? options.Count - 1 : current.Length == 0 ? 0 : options.IndexOf(current);
        int picked = EditorGUILayout.Popup(T.Menu, index, options.Select(o => new GUIContent(MenuLabel(o))).ToArray());
        newFolder = picked == options.Count - 1;
        if (newFolder)
            s.menuFolder = EditorGUILayout.TextField(new GUIContent("New folder name", "A folder Echo makes in your Action Menu. Use / for a folder inside a folder, e.g. Fun/Echo."), current);
        else
            s.menuFolder = picked == 0 ? "" : options[picked];
        EditorGUILayout.LabelField("The Clones menu goes in: " + (s.menuFolder.Length == 0 ? "the top page of your Action Menu" : s.menuFolder), EditorStyles.wordWrappedMiniLabel);
    }

    void DrawActions(GameObject root, EchoEasySettings s, OCEcho.Estimate e)
    {
        bool added = OCEcho.IsAdded(root);
        EditorGUILayout.LabelField(added ? "Status: clones are on this avatar." : "Status: not added yet.", EditorStyles.boldLabel);
        if (OCEcho.PhoneBuild) EditorGUILayout.HelpBox(T.PhoneWindow, MessageType.Info);
        if (added && s.builtVersion <= 0) EditorGUILayout.HelpBox(T.SettingsGone, MessageType.Warning);
        var late = cachedLate ?? (cachedLate = added ? OCEcho.MeshesAddedSince(root, s) : new string[0]);
        if (late.Length > 0) EditorGUILayout.HelpBox(T.AddedLater(late), MessageType.Warning);
        if (added && s.ChangedSinceAdd)
            EditorGUILayout.HelpBox("You changed settings since you added the clones. Press Update so the upload uses them.", MessageType.Warning);
        else if (added && s.BuiltBeforeEveryOutfit && s.everyOutfit)
            EditorGUILayout.HelpBox("These clones were added by an older Echo Easy: they keep the outfits they were added with. Press Update so they wear every outfit and switch outfits with you.", MessageType.Info);
        bool over = OCEcho.FitProblems(e).Count > 0;
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(over))
                if (GUILayout.Button(added ? T.Update : T.Add, GUILayout.Height(32)))
                    Run(() =>
                    {
                        var report = EchoEasyApi.AddReport(root);
                        lastTest = null;
                        Invalidate();
                        if (!report.ok) throw new InvalidOperationException(string.Join("\n", report.errors));
                        return "Added. Next: press Test build, then upload as usual.";
                    });
            using (new EditorGUI.DisabledScope(e.Error != null || OCEcho.PhoneBuild))
                if (GUILayout.Button(T.Quick, GUILayout.Height(32), GUILayout.Width(110)))
                    Run(() =>
                    {
                        lastTest = EchoEasyApi.QuickCheckReport(root);
                        Invalidate();
                        return lastTest.ok ? "Quick check done: the numbers above are exact now." : "Quick check found a problem, see below.";
                    }, () => lastTest != null && lastTest.ok ? MessageType.Info : MessageType.Error);
        }
        using (new EditorGUI.DisabledScope(!added))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(T.Test, GUILayout.Height(26)))
                Run(() =>
                {
                    lastTest = EchoEasyApi.TestBuildReport(root);
                    return lastTest.ok ? "Test build passed. Upload as usual (VRChat SDK > Build and Publish)." : "Test build found a problem, see below.";
                }, () => lastTest != null && lastTest.ok ? MessageType.Info : MessageType.Error);
            if (GUILayout.Button(T.Remove, GUILayout.Height(26), GUILayout.Width(110)))
                Run(() =>
                {
                    var report = EchoEasyApi.RemoveReport(root);
                    if (!report.ok) throw new InvalidOperationException(string.Join("\n", report.errors));
                    return $"Removed ({string.Join(", ", report.lines)}). Your settings stay, so you can add them again.";
                });
        }
    }

    void DrawTest()
    {
        if (lastTest == null) return;
        EditorGUILayout.LabelField(lastTest.kind == "quick" ? "Last quick check" : "Last test build", EditorStyles.boldLabel);
        if (lastTest.constraints != null)
            EditorGUILayout.LabelField($"Constraints {lastTest.constraints.total} / {OCEcho.SdkConstraintCap}   Contacts {lastTest.contacts.total} / {OCEcho.SdkContactCap}"
                + $"   PhysBones {lastTest.physBones.total} / {OCEcho.PhysBoneCap}");
        foreach (var error in lastTest.errors.Distinct().Take(8)) EditorGUILayout.HelpBox(error, MessageType.Error);
        foreach (string left in lastTest.lines.Select(OCEcho.LeftOffWarning).Where(w => w != null).Take(4))
            EditorGUILayout.HelpBox("Some clothes are left off the clones (and off you while you swap) because they can't follow them " + left, MessageType.Warning);
        foreach (string tag in new[] { OCEcho.PortalsTag, OCEcho.StaleTag, OCEcho.LimitTag })
            foreach (string line in lastTest.lines.Where(l => l.StartsWith(tag, System.StringComparison.Ordinal)).Distinct().Take(2))
                EditorGUILayout.HelpBox(line.Substring(tag.Length).Trim(), MessageType.Warning);
        foreach (var line in lastTest.lines.Take(40)) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.LabelField("Report (for tools and agents): " + EchoEasyReport.Folder, EditorStyles.miniLabel);
    }

    void DrawWhy(OCEcho.Estimate e)
    {
        showWhy = EditorGUILayout.Foldout(showWhy, "Why these numbers?", true);
        if (!showWhy || e.Budget == null) return;
        EditorGUI.indentLevel++;
        foreach (var line in e.Budget.Lines) EditorGUILayout.LabelField(line.Part, $"{line.Formula} = {line.Count:N0}", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.LabelField("Build steps", e.Exact
            ? $"measured by Quick check = {e.BuildConstraints:N0}"
            : $"kept free until a Quick check = {e.BuildConstraints:N0}", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.LabelField("Total", $"{e.BuiltTotal:N0} of {OCEcho.SdkConstraintCap:N0}", EditorStyles.boldLabel);
        EditorGUILayout.LabelField($"Synced parameter bits: {e.SyncedBits}. Loop: {e.Seconds:0.#} s.", EditorStyles.miniLabel);
        EditorGUI.indentLevel--;
    }

    void DrawTerms()
    {
        showTerms = EditorGUILayout.Foldout(showTerms, "Understanding the terms", true);
        if (!showTerms) return;
        EditorGUI.indentLevel++;
        foreach (var (term, meaning) in T.Glossary)
        {
            EditorGUILayout.LabelField(term, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(meaning, EditorStyles.wordWrappedLabel);
        }
        EditorGUI.indentLevel--;
    }

    void Run(Func<string> action, Func<MessageType> type = null)
    {
        try
        {
            message = action();
            messageType = type != null ? type() : MessageType.Info;
        }
        catch (Exception ex)
        {
            message = ex.Message.Replace("[OCEcho] FAILED: ", "");
            messageType = MessageType.Error;
            Debug.LogException(ex);
        }
        Repaint();
    }
}
