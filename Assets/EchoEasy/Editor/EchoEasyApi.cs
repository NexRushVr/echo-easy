using System;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;
using Debug = UnityEngine.Debug;

public static class EchoEasyApi
{
    public static string Estimate(GameObject avatarRoot) => Json(EstimateReport(avatarRoot));
    public static string TestBuild(GameObject avatarRoot) => Json(TestBuildReport(avatarRoot));
    public static string Add(GameObject avatarRoot) => Json(AddReport(avatarRoot));
    public static string Remove(GameObject avatarRoot) => Json(RemoveReport(avatarRoot));
    public static string QuickCheck(GameObject avatarRoot) => Json(QuickCheckReport(avatarRoot));
    public static string ApplyGoal(GameObject avatarRoot, string goal) => Json(ApplyGoalReport(avatarRoot, goal));

    static string Json(EchoEasyReport report) => JsonUtility.ToJson(report, true);

    internal static EchoEasyReport EstimateReport(GameObject root) => Run("estimate", root, (report, settings) =>
    {
        var e = OCEcho.EstimateFor(root, settings);
        if (e.Error != null) throw new InvalidOperationException(e.Error);
        report.constraints = new EchoEasyReport.Counts { authored = e.Total, buildAdded = e.BuildConstraints, total = e.BuiltTotal, cap = OCEcho.SdkConstraintCap, exact = e.Exact };
        report.contacts = new EchoEasyReport.Counts { authored = e.ContactsNow, buildAdded = e.BuildContacts, total = e.ContactsNow + e.BuildContacts, cap = OCEcho.SdkContactCap, exact = e.Exact };
        report.physBones = new EchoEasyReport.Counts { authored = e.PhysBonesAfter, buildAdded = e.BuildPhysBones, total = e.PhysBonesAfter + e.BuildPhysBones, cap = OCEcho.PhysBoneCap, exact = e.Exact };
        report.syncedBits = e.SyncedBits;
        if (e.Budget != null) report.breakdown = e.Budget.Lines.ToList();
        report.lines.Add($"loop {e.Seconds:0.##} s, {e.Channels} recorded bones, {e.Banks} relay groups");
        report.lines.Add(e.Exact ? $"build steps add {e.BuildConstraints} constraints, {e.BuildContacts} contacts, {e.BuildPhysBones} PhysBones (measured by Quick check)"
            : $"build steps: {OCEcho.BuildReserve} constraints kept free (estimated; run Quick check for exact numbers and contacts)");
        if (e.SpsNote != null) report.lines.Add(e.SpsNote);
        if (e.OptimizerNote != null) report.lines.Add(e.OptimizerNote);
        if (e.NotCopied.Length > 0) report.lines.Add(EchoEasyText.NotCopied(e.NotCopied));
        if (e.SameName.Length > 0) report.lines.Add(EchoEasyText.SameName(e.SameName));
        var problems = OCEcho.FitProblems(e);
        report.errors.AddRange(problems);
        report.ok = problems.Count == 0;
    });

    internal static EchoEasyReport TestBuildReport(GameObject root) => Run("test", root, (report, settings) =>
    {
        var test = OCEcho.TestBuild(root);
        var e = OCEcho.EstimateFor(root, settings, built: true);
        if (settings.Built() != null) report.settingsJson = settings.builtJson;
        int authored = e.Error == null ? e.Total : test.Constraints;
        report.constraints = new EchoEasyReport.Counts { authored = authored, buildAdded = test.Constraints - authored, total = test.Constraints, cap = OCEcho.SdkConstraintCap, exact = true };
        report.contacts = new EchoEasyReport.Counts { total = test.Contacts, cap = OCEcho.SdkContactCap, exact = true };
        report.physBones = new EchoEasyReport.Counts { total = test.PhysBones, cap = OCEcho.PhysBoneCap, exact = true };
        if (e.Budget != null) report.breakdown = e.Budget.Lines.ToList();
        report.syncedBits = e.SyncedBits;
        report.lines.AddRange(test.Lines);
        report.errors.AddRange(test.Errors.Distinct());
        report.others = test.Others;
        report.ok = test.Passed;
        report.reason = test.Reason;
        if (!report.ok) report.stoppedBy = test.StoppedBy.Length > 0 ? test.StoppedBy : EchoToolNames.Echo;
        else EchoUploadLog.Solved(root.name);
    });

    internal static EchoEasyReport QuickCheckReport(GameObject root) => Run("quick", root, (report, settings) =>
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException(EchoEasyText.InPlayMode);
        var quick = OCEcho.QuickCheck(root);
        report.lines.AddRange(quick.Test.Lines);
        report.errors.AddRange(quick.Test.Errors.Distinct());
        report.others = quick.Test.Others;
        report.reason = quick.Test.Reason;
        report.ok = quick.Test.Passed;
        if (!report.ok) { report.stoppedBy = quick.Test.StoppedBy.Length > 0 ? quick.Test.StoppedBy : EchoToolNames.Echo; return; }
        var e = OCEcho.EstimateFor(root, settings);
        if (e.Error != null) throw new InvalidOperationException(e.Error);
        report.constraints = new EchoEasyReport.Counts { authored = e.Total, buildAdded = e.BuildConstraints, total = e.BuiltTotal, cap = OCEcho.SdkConstraintCap, exact = e.Exact };
        report.contacts = new EchoEasyReport.Counts { authored = e.ContactsNow, buildAdded = e.BuildContacts, total = e.ContactsNow + e.BuildContacts, cap = OCEcho.SdkContactCap, exact = e.Exact };
        report.physBones = new EchoEasyReport.Counts { authored = e.PhysBonesAfter, buildAdded = e.BuildPhysBones, total = e.PhysBonesAfter + e.BuildPhysBones, cap = OCEcho.PhysBoneCap, exact = e.Exact };
        if (e.Budget != null) report.breakdown = e.Budget.Lines.ToList();
        if (!e.Exact) { report.ok = false; report.errors.Add("the measured numbers do not match the current choices"); }
        if (report.constraints.total > OCEcho.SdkConstraintCap || report.contacts.total > OCEcho.SdkContactCap || report.physBones.total > OCEcho.PhysBoneCap)
        { report.ok = false; report.errors.Add("over a VRChat limit at the full pose count"); }
    });

    internal static EchoEasyReport ApplyGoalReport(GameObject root, string goal) => Run("goal", root, (report, settings) =>
    {
        var result = ApplyGoal(settings, OCEcho.EstimateFor(root, settings), goal);
        report.lines.Add(goal + ": " + result.Why);
        if (!result.Ok) { report.ok = false; report.errors.Add(result.Why); return; }
        var after = EstimateReport(root);
        report.constraints = after.constraints; report.contacts = after.contacts; report.physBones = after.physBones;
        report.breakdown = after.breakdown; report.lines.AddRange(after.lines); report.errors.AddRange(after.errors);
        report.settingsJson = JsonUtility.ToJson(settings.Current());
        report.ok = after.ok;
    });

    internal static EchoLimits LimitsFor(EchoEasySettings s, OCEcho.Estimate e) => new EchoLimits
    {
        BuildConstraints = e.Exact ? s.measuredBuildConstraints : 30,
        BuildConstraintsPerClone = e.Exact ? s.measuredSpsConstraints : 30,
        BuildMinimum = e.Exact ? 0 : OCEcho.BuildReserve,
        ContactsBase = e.ContactsNow + (e.Exact ? s.measuredContacts : 0),
        ContactsPerClone = e.Exact && e.Sps ? s.measuredSpsContacts : 0,
        PhysBonesBase = e.PhysBonesNow + (e.Exact ? s.measuredPhysBones : 0),
        PhysBonesPerClone = e.PhysBonesEach + (e.Exact && e.Sps ? s.measuredSpsPhysBones : 0),
        Sps = e.Sps,
        Swap = s.kind == EchoEasySettings.CloneKind.Shadow ? new bool[0] : s.swap.Take(Math.Max(0, s.clones)).ToArray(),
    };

    internal static EchoGoalResult ApplyGoal(EchoEasySettings s, OCEcho.Estimate e, string goal)
    {
        if (e.Plan == null) return new EchoGoalResult { Ok = false, Why = e.Error ?? "no estimate" };
        var result = EchoGoals.Solve(goal, e.Plan, LimitsFor(s, e));
        if (!result.Ok) return result;
        Undo.RecordObject(s, "Echo Easy goal");
        s.kind = (EchoEasySettings.CloneKind)(int)result.Plan.Kind;
        if (result.Plan.Kind == EchoKind.Shadow) result.Swap = new bool[0];
        s.clones = result.Plan.Clones;
        if (result.Plan.Kind == EchoKind.Loop)
        {
            s.posesPerSecond = result.Plan.Rate;
            s.poses = result.Plan.Poses;
            s.stillClones = result.Plan.StillClones;
            s.smoothCurve = result.Plan.Smooth;
        }
        for (int i = 0; i < result.Swap.Length; i++)
            if (i < s.swap.Count) s.swap[i] = result.Swap[i]; else s.swap.Add(result.Swap[i]);
        OCEcho.SaveSettings(s);
        return result;
    }

    internal static EchoEasyReport AddReport(GameObject root) => Run("add", root, (report, settings) =>
    {
        string text = OCEcho.Add(root);
        report.lines.AddRange(text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        int now = OCEcho.CountConstraints(root);
        report.constraints = new EchoEasyReport.Counts { authored = now, total = now, cap = OCEcho.SdkConstraintCap };
        report.ok = OCEcho.IsAdded(root);
    });

    internal static EchoEasyReport RemoveReport(GameObject root) => Run("remove", root, (report, settings) =>
    {
        int removed = OCEcho.Remove(root);
        report.lines.Add($"removed {removed} objects");
        report.ok = !OCEcho.IsAdded(root);
    });

    internal static EchoEasyReport MakeReport(GameObject root, string choice, out EchoEasyReport test, Action<string, float> step = null)
    {
        EchoEasyReport tested = null;
        var made = Run("make", root, (report, settings) =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException(EchoEasyText.InPlayMode);
            void Take(EchoEasyReport part)
            {
                report.ok = part.ok; report.stoppedBy = part.stoppedBy; report.reason = part.reason; report.settingsJson = part.settingsJson;
                report.errors.AddRange(part.errors); report.others.AddRange(part.others);
                report.constraints = part.constraints; report.contacts = part.contacts; report.physBones = part.physBones; report.syncedBits = part.syncedBits;
            }
            var e = OCEcho.EstimateFor(root, settings);
            if (e.Error == null && !e.Exact)
            {
                step?.Invoke("Measuring your avatar", 0.1f);
                var quick = QuickCheckReport(root);
                e = OCEcho.EstimateFor(root, settings);
                if (!e.Exact)
                {
                    Take(quick);
                    report.ok = false;
                    report.lines.Add("stopped while measuring; nothing was added");
                    return;
                }
                report.lines.Add("measured");
            }
            if (!string.IsNullOrEmpty(choice))
            {
                var result = ApplyChoice(root, settings, choice);
                if (!result.Ok) { report.errors.Add(result.Why); return; }
            }
            var problems = OCEcho.FitProblems(OCEcho.EstimateFor(root, settings));
            if (problems.Count > 0) { report.errors.AddRange(problems); return; }
            step?.Invoke("Adding the clones", 0.4f);
            var added = AddReport(root);
            if (!added.ok) { Take(added); return; }
            report.lines.Add("added");
            step?.Invoke("Test build", 0.6f);
            tested = TestBuildReport(root);
            Take(tested);
            report.lines.Add(tested.ok ? "test build passed" : "test build failed");
        });
        test = tested;
        return made;
    }

    static EchoGoalResult ApplyChoice(GameObject root, EchoEasySettings settings, string choice) =>
        EchoSetup.Find(choice) != null ? ApplySetup(root, settings, choice) : ApplyGoal(settings, OCEcho.EstimateFor(root, settings), choice);

    internal static EchoGoalResult ApplySetup(GameObject root, EchoEasySettings s, string key)
    {
        var setup = EchoSetup.Find(key);
        if (setup == null) return new EchoGoalResult { Ok = false, Why = "unknown setup " + key };
        if (setup.Swap && s.cloneBody) return new EchoGoalResult { Ok = false, Why = "Nothing changed: to swap places the clone must have your own body. Clear 'Clone body' first" };
        Undo.RecordObject(s, "Echo Easy setup");
        string before = EditorJsonUtility.ToJson(s);
        s.kind = setup.Kind == EchoKind.Still ? EchoEasySettings.CloneKind.Still : EchoEasySettings.CloneKind.Loop;
        s.clones = 1; s.stillClones = 0;
        s.swap = new System.Collections.Generic.List<bool> { setup.Swap };
        s.cloneSize = setup.Size;
        s.smoothCurve = false;
        s.loopBlendSeconds = -1f;
        s.posesPerSecond = 8;
        s.poses = 40;
        var e = OCEcho.EstimateFor(root, s);
        EchoGoalResult result;
        if (e.Plan == null) result = new EchoGoalResult { Ok = false, Why = e.Error ?? "no estimate" };
        else if (setup.Goal != null) result = ApplyGoal(s, e, setup.Goal);
        else
        {
            string blocked = e.Error ?? EchoGoals.Blocker(e.Plan, LimitsFor(s, e));
            result = blocked == null ? new EchoGoalResult { Ok = true, Plan = e.Plan, Swap = new[] { setup.Swap }, Why = "1 clone" } : new EchoGoalResult { Ok = false, Why = "Nothing fits: " + blocked };
        }
        if (!result.Ok) EditorJsonUtility.FromJsonOverwrite(before, s);
        OCEcho.SaveSettings(s);
        return result;
    }

    internal static bool HasUploadId(GameObject root)
    {
        var id = root ? root.GetComponent<VRC.Core.PipelineManager>() : null;
        return id && !string.IsNullOrEmpty(id.blueprintId);
    }

    internal static GameObject MakeTestCopy(GameObject root)
    {
        if (OCEcho.NotInScene(root)) throw new InvalidOperationException(EchoEasyText.NotInScene);
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException(EchoEasyText.InPlayMode);
        Undo.IncrementCurrentGroup();
        var copy = UnityEngine.Object.Instantiate(root, root.transform.parent);
        copy.name = GameObjectUtility.GetUniqueNameForSibling(root.transform.parent, root.name + " - Clones");
        if (!copy.transform.parent && copy.scene != root.scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(copy, root.scene);
        copy.transform.SetSiblingIndex(root.transform.GetSiblingIndex() + 1);
        copy.transform.position = root.transform.position + root.transform.right * 1.5f;
        foreach (var id in copy.GetComponentsInChildren<VRC.Core.PipelineManager>(true)) id.blueprintId = "";
        copy.SetActive(true);
        Undo.RegisterCreatedObjectUndo(copy, "Echo Easy test copy");
        EditorSceneManager.MarkSceneDirty(copy.scene);
        return copy;
    }

    internal static bool PickInSdkWindow(GameObject avatar)
    {
        if (!VRCSdkControlPanel.window) return false;
        if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder) || builder == null) return false;
        if (builder.BuildState == SdkBuildState.Building || builder.UploadState == SdkUploadState.Uploading) return false;
        var page = typeof(VRCSdkControlPanelAvatarBuilder).GetField("_visualRoot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (page == null || !(builder is VRCSdkControlPanelAvatarBuilder) || page.GetValue(builder) == null) return false;
        return Pick(() => builder.SelectedAvatar, builder.SelectAvatar, avatar);
    }

    internal static bool Pick<T>(Func<T> picked, Action<T> pick, T avatar) where T : class
    {
        try
        {
            if (picked()?.Equals(null) != false) return false;
            pick(avatar);
            return ReferenceEquals(picked(), avatar);
        }
        catch (Exception) { return false; }
    }

    static EchoEasyReport Run(string kind, GameObject root, Action<EchoEasyReport, EchoEasySettings> action)
    {
        var report = new EchoEasyReport { kind = kind, avatar = root ? root.name : "(none)" };
        var clock = Stopwatch.StartNew();
        try
        {
            if (!root) throw new InvalidOperationException("no avatar given");
            var settings = root.GetComponent<EchoEasySettings>();
            if (!settings) throw new InvalidOperationException("this avatar has no Echo Easy settings (Tools > Echo Easy > Start)");
            report.settingsJson = JsonUtility.ToJson(settings.Current());
            action(report, settings);
        }
        catch (Exception ex)
        {
            report.ok = false;
            report.errors.Add(ex.Message.Replace("[OCEcho] FAILED: ", ""));
            Debug.LogException(ex);
        }
        report.seconds = (float)clock.Elapsed.TotalSeconds;
        report.Write();
        return report;
    }

    public static void Batch()
    {
        bool allOk = true;
        try
        {
            string scenePath = Environment.GetEnvironmentVariable("ECHOEASY_SCENE");
            string rootName = Environment.GetEnvironmentVariable("ECHOEASY_ROOT");
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var root = scene.GetRootGameObjects().SingleOrDefault(g => g.name == rootName);
            if (!root) throw new InvalidOperationException($"avatar root '{rootName}' not found in {scenePath}");
            string rename = Environment.GetEnvironmentVariable("ECHOEASY_RENAME");
            if (!string.IsNullOrEmpty(rename)) root.name = rename;
            string overlay = Environment.GetEnvironmentVariable("ECHOEASY_SETTINGS");
            if (!string.IsNullOrEmpty(overlay))
            {
                var settings = root.GetComponent<EchoEasySettings>();
                if (!settings) settings = root.AddComponent<EchoEasySettings>();
                JsonUtility.FromJsonOverwrite(overlay, settings);
            }
            foreach (string action in (Environment.GetEnvironmentVariable("ECHOEASY_ACTIONS") ?? "estimate").Split(',').Select(a => a.Trim().ToLowerInvariant()))
            {
                EchoEasyReport report;
                switch (action)
                {
                    case "estimate": report = EstimateReport(root); break;
                    case "add": report = AddReport(root); break;
                    case "test": report = TestBuildReport(root); break;
                    case "remove": report = RemoveReport(root); break;
                    case "quick": report = QuickCheckReport(root); break;
                    default: throw new InvalidOperationException("unknown action " + action);
                }
                allOk &= report.ok;
            }
            if (Environment.GetEnvironmentVariable("ECHOEASY_SAVE") == "1") EditorSceneManager.SaveScene(scene);
        }
        catch (Exception ex)
        {
            allOk = false;
            new EchoEasyReport { kind = "batch", ok = false, errors = { ex.Message } }.Write();
            Debug.LogException(ex);
        }
        if (Application.isBatchMode) EditorApplication.Exit(allOk ? 0 : 2);
    }
}
