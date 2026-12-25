using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.Dynamics;

public static partial class OCEcho
{
    const string Local = "IsLocal";
    const string WeightPrefix = "Sources.source";
    const float RelayHandoff = 1f / 8192f;

    static void BuildFx(GameObject root, EchoClone[] clones, string folder, StringBuilder report)
    {
        string controllerPath = folder + "/EchoFX.controller";
        var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        controller.AddParameter(Local, AnimatorControllerParameterType.Bool);
        if (Cfg.SmoothToggle) controller.AddParameter(new AnimatorControllerParameter { name = Smooth, type = AnimatorControllerParameterType.Bool, defaultBool = true });
        var expression = ScriptableObject.CreateInstance<VRCExpressionParameters>();
        bool synced = !Cfg.LocalOnly;
        expression.parameters = clones.SelectMany(c => new[]
        {
            ExpressionBool(c.Param("Menu"), false), ExpressionBool(c.Param("Rec"), synced), ExpressionBool(c.Param("Play"), synced)
        }).Concat(Cfg.Ids.Length > 2 ? new[] { ExpressionBool(StopAll, false) } : new VRCExpressionParameters.Parameter[0])
          .Concat(Cfg.SmoothToggle ? new[] { new VRCExpressionParameters.Parameter
          {
              name = Smooth, valueType = VRCExpressionParameters.ValueType.Bool, networkSynced = synced, saved = true, defaultValue = 1f
          } } : new VRCExpressionParameters.Parameter[0])
          .Concat(new[]
          {
              new VRCExpressionParameters.Parameter
              {
                  name = HudPlace, valueType = VRCExpressionParameters.ValueType.Int, networkSynced = false, saved = true, defaultValue = HudPalm
              },
              new VRCExpressionParameters.Parameter
              {
                  name = Countdown, valueType = VRCExpressionParameters.ValueType.Int, networkSynced = false, saved = true, defaultValue = ReadySeconds
              }
          })
          .Concat(Cfg.Sps ? clones.SelectMany(c => SpsSwitches.Select(x => SpsToggleParam(c.Param(x))))
              : new VRCExpressionParameters.Parameter[0])
          .Concat(Cfg.Swap ? SwapParams() : new VRCExpressionParameters.Parameter[0]).ToArray();
        controller.AddParameter(new AnimatorControllerParameter { name = HudPlace, type = AnimatorControllerParameterType.Int, defaultInt = HudPalm });
        controller.AddParameter(new AnimatorControllerParameter { name = Countdown, type = AnimatorControllerParameterType.Int, defaultInt = (int)ReadySeconds });
        if (Cfg.Sps)
            foreach (var c in clones)
            {
                foreach (string x in SpsSwitches)
                    controller.AddParameter(new AnimatorControllerParameter { name = c.Param(x), type = AnimatorControllerParameterType.Bool, defaultBool = Cfg.SpsDefaultOn });
            }
        AssetDatabase.CreateAsset(expression, folder + "/EchoParameters.asset");

        var menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        var submenu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        menu.Parameters = submenu.Parameters = expression;
        menu.controls.Add(new VRCExpressionsMenu.Control
        {
            name = "Clones", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = submenu
        });
        VRCExpressionsMenu more = null, clearPage = null;
        if (clones.Length > 6 && !Cfg.EasyMenu)
        {
            more = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            more.Parameters = expression;
        }
        if (clones.Length > 2)
        {
            clearPage = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            clearPage.Parameters = expression;
            clearPage.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Stop all", type = VRCExpressionsMenu.Control.ControlType.Button,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = StopAll }, value = 1f
            });
            AssetDatabase.CreateAsset(clearPage, folder + "/Clones clear all.asset");
        }
        VRCExpressionsMenu spsPage = null;
        if (Cfg.Sps)
        {
            if (clones.Length > 4) throw Failed("the Clone SPS page holds two toggles per clone, four clones at most");
            spsPage = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            spsPage.Parameters = expression;
            foreach (var c in clones)
            {
                if (Cfg.SpsPlug)
                    spsPage.controls.Add(new VRCExpressionsMenu.Control
                    {
                        name = c.Id + " Penis show", type = VRCExpressionsMenu.Control.ControlType.Toggle,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = c.Param(SpsPen) }, value = 1f
                    });
                if (Cfg.SpsSockets)
                    spsPage.controls.Add(new VRCExpressionsMenu.Control
                    {
                        name = c.Id + " Receive any", type = VRCExpressionsMenu.Control.ControlType.Toggle,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = c.Param(SpsRecv) }, value = 1f
                    });
            }
            AssetDatabase.CreateAsset(spsPage, folder + "/Clones SPS.asset");
        }
        if (more != null) AssetDatabase.CreateAsset(more, folder + "/Clones more.asset");
        AssetDatabase.CreateAsset(submenu, folder + "/Clones.asset");
        AssetDatabase.CreateAsset(menu, folder + "/EchoMenu.asset");

        if (Cfg.LocalOnly) AddLocalRigLayer(root.transform, controller, folder);
        foreach (var clone in clones)
        {
            foreach (string suffix in new[] { "Menu", "Rec", "Play", "Captured" })
                controller.AddParameter(clone.Param(suffix), AnimatorControllerParameterType.Bool);
            var page = more != null && clone.Index >= 6 ? more : submenu;
            page.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Clone " + clone.Id,
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = clone.Param("Menu") },
                value = 1f,
                icon = CreateIcon(folder, clone)
            });
            AddCloneLayers(root.transform, clone, controller, folder, report);
        }
        var lastPage = more ?? submenu;
        if (Cfg.SmoothToggle)
            lastPage.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Smooth", type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = Smooth }, value = 1f
            });
        var countdownPage = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        countdownPage.Parameters = expression;
        foreach (int seconds in CountdownChoices)
            countdownPage.controls.Add(new VRCExpressionsMenu.Control
            {
                name = seconds == 0 ? "0 s (instant)" : seconds + " s", type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = Countdown }, value = seconds,
                icon = DigitIcon(folder, "Countdown" + seconds, seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    new Color(1f, 0.65f, 0.06f))
            });
        AssetDatabase.CreateAsset(countdownPage, folder + "/Clones countdown.asset");
        var indicatorPage = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        indicatorPage.Parameters = expression;
        foreach (var (label, value) in new[] { ("Palm", HudPalm), ("In front", HudFront), ("Off", HudOff) })
            indicatorPage.controls.Add(new VRCExpressionsMenu.Control
            {
                name = label, type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = HudPlace }, value = value
            });
        AssetDatabase.CreateAsset(indicatorPage, folder + "/Clones indicator.asset");
        lastPage.controls.Add(new VRCExpressionsMenu.Control
        {
            name = "Countdown", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = countdownPage
        });
        lastPage.controls.Add(new VRCExpressionsMenu.Control
        {
            name = "Indicator", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = indicatorPage
        });
        EditorUtility.SetDirty(countdownPage);
        EditorUtility.SetDirty(indicatorPage);
        AddHudLayer(root.transform, controller, folder);
        if (spsPage != null)
        {
            submenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Clone SPS", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = spsPage
            });
            EditorUtility.SetDirty(spsPage);
        }
        if (clearPage != null)
        {
            lastPage.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Clear all", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = clearPage
            });
            AddStopAllLayer(controller, clones);
            EditorUtility.SetDirty(clearPage);
        }
        if (more != null)
        {
            submenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "More", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = more
            });
            EditorUtility.SetDirty(more);
        }
        if (Cfg.Swap)
        {
            controller.AddParameter(new AnimatorControllerParameter { name = Swap, type = AnimatorControllerParameterType.Int, defaultInt = 0 });
            controller.AddParameter(new AnimatorControllerParameter { name = SwapMenu, type = AnimatorControllerParameterType.Int, defaultInt = 0 });
            AddSwapMenuLayer(controller, Swappable(clones));
            AddSwapLayer(root.transform, controller, folder, clones);
        }
        if (Cfg.EasyMenu) MakeEasyMenu(submenu, expression, folder, clones);

        AddToVrcFury(root, controller, menu, expression);
        foreach (var component in root.GetComponents<MonoBehaviour>())
            if (component && component.GetType().FullName == "VF.Model.VRCFury") EditorUtility.SetDirty(component);
        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(submenu);
        report.AppendLine($"OCECHO_FX {controllerPath} menu={(string.IsNullOrEmpty(Cfg.MenuPath) ? "" : Cfg.MenuPath + "/")}Clones clones={clones.Length} syncedBits={(synced ? 2 * clones.Length : 0)}"
            + $" localOnly={Cfg.LocalOnly} writeDefaults=off hudShader={HudShader}");
    }

    static void AddToVrcFury(GameObject root, AnimatorController controller, VRCExpressionsMenu menu, VRCExpressionParameters expression)
    {
        Type api = EchoVfType("com.vrcfury.api.FuryComponents");
        object full = api.GetMethod("CreateFullController").Invoke(null, new object[] { root });
        var fullType = full.GetType();
        if (controller) fullType.GetMethod("AddController").Invoke(full, new object[] { controller, VRCAvatarDescriptor.AnimLayerType.FX });
        if (menu) fullType.GetMethod("AddMenu").Invoke(full, new object[] { menu, Cfg.MenuPath ?? "" });
        fullType.GetMethod("AddParams").Invoke(full, new object[] { expression });
        foreach (var param in expression.parameters) fullType.GetMethod("AddGlobalParam").Invoke(full, new object[] { param.name });
    }

    const string StopAll = "OCEcho/StopAll";
    internal const string Smooth = "OCEcho/Smooth";
    internal const string HudPlace = "OCEcho/Indicator";
    internal const string Countdown = "OCEcho/Countdown";
    internal const int HudOff = 0, HudPalm = 1, HudFront = 2;
    internal const string SpsPen = "SpsPen", SpsRecv = "SpsRecv";
    internal static string[] SpsSwitches => (Cfg.SpsPlug ? new[] { SpsPen } : new string[0]).Concat(Cfg.SpsSockets ? new[] { SpsRecv } : new string[0]).ToArray();

    static VRCExpressionParameters.Parameter SpsToggleParam(string name) => new VRCExpressionParameters.Parameter
    {
        name = name, valueType = VRCExpressionParameters.ValueType.Bool, networkSynced = true, saved = true, defaultValue = Cfg.SpsDefaultOn ? 1f : 0f
    };

    const string EasySettings = "Settings";
    static void MakeEasyMenu(VRCExpressionsMenu page, VRCExpressionParameters expression, string folder, EchoClone[] clones)
    {
        if (page.controls.Any(c => c.name == "More")) throw Failed("the Easy menu fits clones on one page only");
        int topCount = clones.Length + clones.Count(c => CanSwap(c.Index)) + 1;
        if (topCount > 8) throw Failed($"the Easy top page would hold {topCount} buttons (8 max): fewer clones or fewer Swap clones");
        var settings = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        settings.Parameters = expression;
        foreach (string name in new[] { "Countdown", "Indicator", "Clone SPS", "Smooth", "Clear all" })
        {
            var control = page.controls.FirstOrDefault(c => c.name == name);
            if (control == null) continue;
            page.controls.Remove(control);
            settings.controls.Add(control);
        }
        AssetDatabase.CreateAsset(settings, folder + "/Clones settings.asset");
        var top = new List<VRCExpressionsMenu.Control>();
        foreach (var clone in clones)
        {
            var place = page.controls.First(c => c.name == "Clone " + clone.Id);
            place.name = "Place " + clone.Id;
            top.Add(place);
            if (CanSwap(clone.Index))
                top.Add(new VRCExpressionsMenu.Control
                {
                    name = "Swap " + clone.Id, type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    parameter = new VRCExpressionsMenu.Control.Parameter { name = SwapMenu }, value = clone.Index + 1,
                    icon = DigitIcon(folder, "Swap" + clone.Id, (clone.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        new Color(0.35f, 0.55f, 1f))
                });
        }
        var rest = page.controls.Where(c => !top.Contains(c)).ToList();
        if (rest.Count > 0) throw Failed("unexpected controls left on the Easy page: " + string.Join(", ", rest.Select(c => c.name)));
        top.Add(new VRCExpressionsMenu.Control
        {
            name = EasySettings, type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = settings
        });
        page.controls = top;
        EditorUtility.SetDirty(settings);
        EditorUtility.SetDirty(page);
    }

    static void AddHudLayer(Transform root, AnimatorController controller, string folder)
    {
        var gates = root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith(HudGatePrefix, StringComparison.Ordinal)).ToArray();
        var front = gates.Where(t => t.name == FrontGateName).ToArray();
        var palms = gates.Except(front).ToArray();
        if (palms.Length == 0 || palms.Length > 2 || front.Length != 1)
            throw Failed($"expected one or two palm HUD gates and one front gate, found {palms.Length} + {front.Length}");
        var layer = AddLayer(controller, "OCEcho HUD");
        AnimatorState Place(string name, bool palm, bool ahead)
        {
            var clip = NewClip("HUD_" + name);
            foreach (var gate in palms) SetActive(root, clip, gate, palm, PrimeSeconds);
            SetActive(root, clip, front[0], ahead, PrimeSeconds);
            return State(layer, name, SaveClip(folder, clip));
        }
        var palmState = Place("Palm", true, false);
        var frontState = Place("InFront", false, true);
        var offState = Place("Off", false, false);
        layer.defaultState = palmState;
        foreach (var from in new[] { palmState, frontState, offState })
        {
            if (from != offState) TransitionInt(from, offState, (HudPlace, AnimatorConditionMode.Equals, HudOff));
            if (from != frontState) TransitionInt(from, frontState, (HudPlace, AnimatorConditionMode.Equals, HudFront));
            if (from != palmState)
                TransitionInt(from, palmState, (HudPlace, AnimatorConditionMode.NotEqual, HudOff), (HudPlace, AnimatorConditionMode.NotEqual, HudFront));
        }
    }

    static void TransitionInt(AnimatorState from, AnimatorState to, params (string name, AnimatorConditionMode mode, float threshold)[] conditions)
    {
        var transition = from.AddTransition(to);
        transition.hasExitTime = false;
        transition.hasFixedDuration = true;
        transition.duration = 0f;
        foreach (var condition in conditions) transition.AddCondition(condition.mode, condition.threshold, condition.name);
    }

    static void AddLocalRigLayer(Transform root, AnimatorController controller, string folder)
    {
        var rig = root.Find(RigName);
        if (!rig) throw Failed("local rig root missing");
        var layer = AddLayer(controller, "OCEcho Local");
        var off = NewClip("Rig_Off");
        SetActive(root, off, rig, false, PrimeSeconds);
        var on = NewClip("Rig_On");
        SetActive(root, on, rig, true, PrimeSeconds);
        var remote = State(layer, "Remote", SaveClip(folder, off));
        var local = State(layer, "Local", SaveClip(folder, on));
        layer.defaultState = remote;
        Transition(remote, local, false, (Local, true));
        Transition(local, remote, false, (Local, false));
    }

    static void AddStopAllLayer(AnimatorController controller, EchoClone[] clones)
    {
        controller.AddParameter(StopAll, AnimatorControllerParameterType.Bool);
        var layer = AddLayer(controller, "OCEcho Stop All");
        var idle = State(layer, "Idle", null);
        var stop = State(layer, "Stop", null);
        layer.defaultState = idle;
        Drive(stop, true, clones.Select(c => (c.Param("Menu"), false)).ToArray());
        Transition(idle, stop, false, (Local, true), (StopAll, true));
        Transition(stop, idle, false, (StopAll, false));
    }

    static void AddCloneLayers(Transform root, EchoClone clone, AnimatorController controller, string folder, StringBuilder report)
    {
        string menu = clone.Param("Menu"), rec = clone.Param("Rec"), play = clone.Param("Play"), latch = clone.Param("Captured");
        var hud = new Dictionary<HudPhase, AnimationClip>();
        foreach (HudPhase phase in Enum.GetValues(typeof(HudPhase)))
            hud.Add(phase, SaveClip(folder, BuildHudClip(root, clone, phase)));

        var command = AddLayer(controller, "OCEcho " + clone.Id + " Wearer");
        var idle = State(command, "Idle", hud[HudPhase.Idle]);
        var recording = State(command, "Record", hud[HudPhase.Record]);
        var readies = new List<AnimatorState>();
        foreach (int seconds in CountdownChoices)
        {
            var go = (Countdown, AnimatorConditionMode.Equals, (float)seconds);
            if (seconds == 0)
            {
                TransitionInt(idle, recording, (Local, AnimatorConditionMode.If, 0f), (menu, AnimatorConditionMode.If, 0f), go);
                continue;
            }
            var ready = State(command, seconds == ReadySeconds ? "Ready" : "Ready" + seconds + "s",
                seconds == ReadySeconds ? hud[HudPhase.Ready] : SaveClip(folder, BuildHudClip(root, clone, HudPhase.Ready, seconds)));
            readies.Add(ready);
            TransitionInt(idle, ready, (Local, AnimatorConditionMode.If, 0f), (menu, AnimatorConditionMode.If, 0f), go);
            if (seconds == ReadySeconds)
                TransitionInt(idle, ready, new[] { (Local, AnimatorConditionMode.If, 0f), (menu, AnimatorConditionMode.If, 0f) }
                    .Concat(CountdownChoices.Select(c => (Countdown, AnimatorConditionMode.NotEqual, (float)c))).ToArray());
            Transition(ready, recording, true, (Local, true), (menu, true));
        }
        var playing = State(command, "Play", hud[HudPhase.Playing]);
        var recorded = ShortTake ? State(command, "Recorded", hud[HudPhase.Idle]) : null;
        command.defaultState = idle;
        Drive(idle, true, (rec, false), (play, false));
        Drive(recording, true, (rec, true), (play, false));
        Drive(playing, true, (play, true), (rec, false));
        foreach (var state in readies.Concat(new[] { recording, recorded, playing }).Where(x => x))
        {
            Transition(state, idle, false, (menu, false));
            Transition(state, idle, false, (Local, false));
        }
        if (recorded) Transition(recording, recorded, true, (Local, true), (menu, true));
        Transition(recorded ? recorded : recording, playing, false, (Local, true), (menu, true), (latch, true));

        var view = AddLayer(controller, "OCEcho " + clone.Id + " Capture");
        var rest = State(view, "Idle", SaveClip(folder, ViewClip(root, clone, "Idle", false, false)));
        var prime = State(view, "Freeze", SaveClip(folder, ViewClip(root, clone, "Freeze", true, false)));
        var recordClip = MakeRecordClip(root, clone);
        VerifyRecordClip(root, clone, recordClip);
        var record = State(view, "Record", SaveClip(folder, recordClip));
        var capturedClip = ViewClip(root, clone, "Captured", true, false);
        foreach (var slot in clone.Capture)
            SetConstant(capturedClip, Property(root, slot, nameof(VRCConstraintBase.IsActive)), 0f, PrimeSeconds);
        var captured = State(view, "Captured", SaveClip(folder, capturedClip));
        var playClip = MakePlayClip(root, clone);
        VerifyPlayClip(root, clone, playClip, report);
        var replay = State(view, "Play", SaveClip(folder, playClip));
        AnimatorState replaySmooth = null;
        if (Cfg.SmoothToggle)
        {
            var smoothClip = MakePlayClip(root, clone, true);
            VerifyPlayClip(root, clone, smoothClip, report);
            replaySmooth = State(view, "PlaySmooth", SaveClip(folder, smoothClip));
        }
        var clearClip = ViewClip(root, clone, "Clear", false, false);
        foreach (var slot in clone.Capture)
            SetConstant(clearClip, Property(root, slot, nameof(VRCConstraintBase.IsActive)), 0f, PrimeSeconds);
        var clear = State(view, "Cancel", SaveClip(folder, clearClip));
        view.defaultState = rest;
        Drive(rest, false, (latch, false));
        Drive(clear, false, (latch, false));
        Drive(captured, false, (latch, true));

        Transition(rest, prime, false, (rec, true), (play, false));
        foreach (var state in new[] { prime, record, captured, replay, replaySmooth }.Where(x => x != null))
        {
            Transition(state, clear, false, (Local, true), (menu, false));
            Transition(state, clear, false, (rec, false), (play, false));
        }
        Transition(prime, record, true);
        Transition(record, captured, true);
        if (replaySmooth == null) Transition(captured, replay, false, (play, true), (latch, true));
        else
        {
            Transition(captured, replay, false, (play, true), (latch, true), (Smooth, false));
            Transition(captured, replaySmooth, false, (play, true), (latch, true), (Smooth, true));
            Transition(replay, replaySmooth, false, (Smooth, true));
            Transition(replaySmooth, replay, false, (Smooth, false));
            Transition(replaySmooth, clear, false, (play, false));
        }
        Transition(replay, clear, false, (play, false));
        Transition(clear, rest, true);
    }

    static Type EchoVfType(string full)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) { var t = asm.GetType(full); if (t != null) return t; }
        throw Failed("VRCFury type not found: " + full);
    }

    static AnimationClip MakeRecordClip(Transform root, EchoClone clone)
    {
        float end = TakeSeconds + PrimeSeconds;
        var clip = ViewClip(root, clone, "Record", true, false, end);
        for (int slot = 0; slot < Slots; slot++)
        {
            var keys = CaptureKeys(slot);
            for (int bone = 0; bone < clone.Capture.GetLength(1); bone++)
                SetStep(clip, Property(root, clone.Capture[slot, bone], nameof(VRCConstraintBase.IsActive)), keys);
            if (slot == 0)
                foreach (var held in clone.Snapshot)
                    SetStep(clip, Property(root, held, nameof(VRCConstraintBase.IsActive)), keys);
        }
        return clip;
    }

    internal static Keyframe[] CaptureKeys(int slot)
    {
        float end = TakeSeconds + PrimeSeconds;
        if (Cfg.Kind == EchoKind.Still) return new[] { new Keyframe(0f, 1f), new Keyframe(end, 1f) };
        float start = (float)slot / SamplesPerSecond;
        float stop = (float)(slot + 1) / SamplesPerSecond;
        var keys = new List<Keyframe>();
        if (slot > 0) keys.Add(new Keyframe(0f, 0f));
        keys.Add(new Keyframe(start, 1f));
        keys.Add(new Keyframe(stop, 0f));
        if (stop < TakeSeconds) keys.Add(new Keyframe(TakeSeconds, 0f));
        keys.Add(new Keyframe(end, 0f));
        return keys.ToArray();
    }

    static AnimationClip MakePlayClip(Transform root, EchoClone clone, bool smooth = false)
    {
        var clip = ViewClip(root, clone, smooth ? "PlaySmooth" : "Play", true, true, TakeSeconds);
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        if (Cfg.Kind == EchoKind.Still) return clip;

        float seamStart = TakeSeconds - SeamSeconds;
        int seamSamples = Mathf.RoundToInt(SeamSeconds * FrameRate);
        float[] times = Enumerable.Range(0, Mathf.RoundToInt(seamStart * SamplesPerSecond))
            .Select(i => (float)i / SamplesPerSecond)
            .Concat(Enumerable.Range(0, seamSamples + 1).Select(i => seamStart + (float)i / FrameRate)).ToArray();
        if (smooth) return MakeSmoothPlayClip(root, clone, clip);
        if (Cfg.StartPoseSeam) return MakeStartPosePlayClip(root, clone, clip);
        int playBanks = Cfg.SmoothToggle ? 1 : Banks.Length;
        var relayCurves = Banks.Select((slots, bank) =>
        {
            var weights = times.Select(t => RelayWeights(bank, t, playBanks)).ToArray();
            return slots.Select((_, i) => LinearKeys(times, weights.Select(row => row[i]).ToArray())).ToArray();
        }).ToArray();
        var switchList = new List<float> { 0f };
        var selectorList = new List<int> { 0 };
        for (int k = 1; k < playBanks; k++)
        {
            float at = (float)BankStarts[k] / SamplesPerSecond;
            switchList.Add(at - RelayHandoff); selectorList.Add(k - 1);
            switchList.Add(at); selectorList.Add(k);
        }
        switchList.Add(TakeSeconds - RelayHandoff); selectorList.Add(playBanks - 1);
        switchList.Add(TakeSeconds); selectorList.Add(playBanks - 1);
        float[] switchTimes = switchList.ToArray();
        var selector = selectorList.ToArray();
        var topCurves = Banks.Select((_, bank) => LinearKeys(switchTimes,
            selector.Select(selected => selected == bank ? 1f : 0f).ToArray())).ToArray();
        for (int bone = 0; bone < clone.Output.Length; bone++)
        for (int bank = 0; bank < Banks.Length; bank++)
        {
            SetWeight(root, clip, clone.Output[bone], bank, topCurves[bank]);
            for (int i = 0; i < Banks[bank].Length; i++)
                SetWeight(root, clip, clone.Relay[bank, bone], i, relayCurves[bank][i]);
        }
        return clip;
    }

    static AnimationClip MakeStartPosePlayClip(Transform root, EchoClone clone, AnimationClip clip)
    {
        int banks = Cfg.SmoothToggle ? 1 : Banks.Length;
        float[] marks = Enumerable.Range(0, Slots + 1).Select(i => (float)i / SamplesPerSecond).ToArray();
        var relayCurves = Banks.Select((slots, bank) =>
        {
            var weights = marks.Select(t => bank < banks ? GroupWeights(bank, t) : Idle(slots.Length)).ToArray();
            return slots.Select((_, i) => LinearKeys(marks, weights.Select(row => row[i]).ToArray())).ToArray();
        }).ToArray();
        var switchTimes = new List<float> { 0f };
        var selected = new List<int> { 0 };
        for (int k = 1; k < banks; k++)
        {
            float at = (float)BankStarts[k] / SamplesPerSecond;
            switchTimes.Add(at - RelayHandoff); selected.Add(k - 1);
            switchTimes.Add(at); selected.Add(k);
        }
        switchTimes.Add(TakeSeconds); selected.Add(banks - 1);
        var selector = Enumerable.Range(0, banks).Select(bank => new AnimationCurve(LinearKeys(switchTimes.ToArray(),
            selected.Select(x => x == bank ? 1f : 0f).ToArray()))).ToArray();
        float lastStep = (float)(Slots - 1) / SamplesPerSecond;
        float blendFrom = Mathf.Min(lastStep, TakeSeconds - SeamSeconds);
        var times = switchTimes.Concat(new[] { lastStep, blendFrom })
            .Concat(Enumerable.Range(0, Mathf.CeilToInt((TakeSeconds - blendFrom) * FrameRate) + 1).Select(i => blendFrom + (float)i / FrameRate))
            .Where(t => t >= 0f && t <= TakeSeconds).Concat(new[] { TakeSeconds }).OrderBy(t => t).ToList();
        var unique = new List<float>();
        foreach (float t in times) if (unique.Count == 0 || t - unique[unique.Count - 1] > 0.0001f) unique.Add(t); else unique[unique.Count - 1] = Mathf.Max(unique[unique.Count - 1], t);
        float[] at2 = unique.ToArray();
        float StartWeight(float t)
        {
            float f = Mathf.Clamp01((t - lastStep) * SamplesPerSecond);
            float s = SeamSeconds > 0f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TakeSeconds - SeamSeconds, TakeSeconds, t)) : 0f;
            return 1f - (1f - f) * (1f - s);
        }
        float[] start = at2.Select(StartWeight).ToArray();
        var groupCurves = Enumerable.Range(0, Banks.Length).Select(bank => bank < banks
            ? LinearKeys(at2, at2.Select((t, i) => selector[bank].Evaluate(t) * (1f - start[i])).ToArray())
            : LinearKeys(new[] { 0f, TakeSeconds }, new[] { 0f, 0f })).ToArray();
        var startCurve = LinearKeys(at2, start);
        for (int bone = 0; bone < clone.Output.Length; bone++)
        {
            for (int bank = 0; bank < Banks.Length; bank++)
            {
                SetWeight(root, clip, clone.Output[bone], bank, groupCurves[bank]);
                for (int i = 0; i < Banks[bank].Length; i++)
                    SetWeight(root, clip, clone.Relay[bank, bone], i, relayCurves[bank][i]);
            }
            SetWeight(root, clip, clone.Output[bone], Banks.Length, startCurve);
        }
        return clip;
    }

    static float[] Idle(int width) { var w = new float[width]; w[0] = 1f; return w; }

    static float[] GroupWeights(int bank, float time)
    {
        var slots = Banks[bank];
        int start = slots[0], last = slots[slots.Length - 1];
        float sample = Mathf.Clamp(time * SamplesPerSecond, start, last);
        int a = Mathf.FloorToInt(sample), b = Mathf.Min(a + 1, last);
        float blend = sample - a;
        var weights = new float[slots.Length];
        weights[a - start] = 1f - blend;
        weights[b - start] += blend;
        return weights;
    }

    static float[] RelayWeights(int bank, float time, int playBanks)
    {
        var slots = Banks[bank];
        if (bank >= playBanks) { var idle = new float[slots.Length]; idle[0] = 1f; return idle; }
        bool lastBank = bank == playBanks - 1;
        int start = slots[0], last = lastBank ? Slots : slots[slots.Length - 1];
        float sample = Mathf.Clamp(time * SamplesPerSecond, start, last);
        int a = Mathf.FloorToInt(sample);
        int b = Mathf.Min(a + 1, last);
        float blend = sample - a;
        float seam = lastBank ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TakeSeconds - SeamSeconds, TakeSeconds, time)) : 0f;
        var weights = new float[slots.Length];
        weights[a - start] = (1f - blend) * (1f - seam);
        weights[b - start] += blend * (1f - seam);
        if (lastBank) weights[slots.Length - 1] += seam;
        return weights;
    }

    const float SmoothEdge = 0.0005f;

    static AnimationClip MakeSmoothPlayClip(Transform root, EchoClone clone, AnimationClip clip)
    {
        if (Banks.Length != 2 || !Cfg.SmoothToggle) throw Failed("the smooth clip needs the two Smooth relays (R0, R1)");
        var samples = new List<(float time, int i, float f)> { (0f, 0, 0.5f) };
        for (int j = 1; j <= Slots; j++)
        {
            float edge = (j - 0.5f) / SamplesPerSecond;
            samples.Add((edge - SmoothEdge, j - 1, 1f));
            samples.Add((edge, j, 0f));
        }
        samples.Add((TakeSeconds, Slots, 0.5f));
        float[] times = samples.Select(x => x.time).ToArray();
        int width = Banks[0].Length;
        var r0 = samples.Select(x => PairWeights(width, x.i - 1, x.i, (x.f + 1f) / 2f)).ToArray();
        var r1 = samples.Select(x => PairWeights(width, x.i, x.i + 1, x.f / 2f)).ToArray();
        var relayCurves = new[] { r0, r1 }.Select(rows =>
            Enumerable.Range(0, width).Select(k => LinearKeys(times, rows.Select(row => row[k]).ToArray())).ToArray()).ToArray();
        var outCurves = new[] { samples.Select(x => 1f - x.f).ToArray(), samples.Select(x => x.f).ToArray() }
            .Select(values => LinearKeys(times, values)).ToArray();
        for (int bone = 0; bone < clone.Output.Length; bone++)
        {
            for (int bank = 0; bank < 2; bank++)
            {
                SetWeight(root, clip, clone.Output[bone], bank, outCurves[bank]);
                for (int k = 0; k < width; k++)
                    SetWeight(root, clip, clone.Relay[bank, bone], k, relayCurves[bank][k]);
            }
            if (Cfg.StartPoseSeam) SetWeight(root, clip, clone.Output[bone], 2, LinearKeys(new[] { 0f, TakeSeconds }, new[] { 0f, 0f }));
        }
        return clip;
    }

    static float[] PairWeights(int width, int a, int b, float toB)
    {
        var weights = new float[width];
        weights[((a % Slots) + Slots) % Slots] += 1f - toB;
        weights[((b % Slots) + Slots) % Slots] += toB;
        return weights;
    }

    static Keyframe[] LinearKeys(float[] times, float[] values)
    {
        var keys = new List<Keyframe> { new Keyframe(times[0], values[0]) };
        for (int i = 1; i < times.Length - 1; i++)
            if (values[i - 1] != values[i] || values[i] != values[i + 1])
                keys.Add(new Keyframe(times[i], values[i]));
        keys.Add(new Keyframe(times[times.Length - 1], values[values.Length - 1]));
        for (int i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            if (i > 0) key.inTangent = (key.value - keys[i - 1].value) / (key.time - keys[i - 1].time);
            if (i + 1 < keys.Count) key.outTangent = (keys[i + 1].value - key.value) / (keys[i + 1].time - key.time);
            keys[i] = key;
        }
        return keys.ToArray();
    }

    static AnimationClip ViewClip(Transform root, EchoClone clone, string phase, bool frozen, bool show, float length = PrimeSeconds)
    {
        var clip = NewClip(clone.Id + "_" + phase);
        SetConstant(clip, Property(root, clone.Anchor, nameof(VRCConstraintBase.FreezeToWorld)), frozen ? 1f : 0f, length);
        foreach (var skin in clone.Skins)
            SetConstant(clip, EditorCurveBinding.FloatCurve(PathOf(root, skin.transform), typeof(SkinnedMeshRenderer), "m_Enabled"),
                show ? 1f : 0f, length);
        return clip;
    }

    static AnimatorStateMachine AddLayer(AnimatorController controller, string name)
    {
        if (controller.layers.Length != 1 || controller.layers[0].stateMachine.states.Length != 0)
            controller.AddLayer(name);
        var layers = controller.layers;
        layers[layers.Length - 1].name = name;
        layers[layers.Length - 1].defaultWeight = 1f;
        controller.layers = layers;
        return layers[layers.Length - 1].stateMachine;
    }

    static AnimatorState State(AnimatorStateMachine machine, string name, Motion motion)
    {
        var state = machine.AddState(name);
        state.motion = motion;
        state.writeDefaultValues = false;
        return state;
    }

    static void Transition(AnimatorState from, AnimatorState to, bool timed, params (string name, bool on)[] conditions)
    {
        var transition = from.AddTransition(to);
        transition.hasExitTime = timed;
        transition.exitTime = timed ? 1f : 0f;
        transition.hasFixedDuration = true;
        transition.duration = 0f;
        foreach (var condition in conditions)
            transition.AddCondition(condition.on ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, condition.name);
    }

    static void Drive(AnimatorState state, bool localOnly, params (string name, bool on)[] values)
    {
        var driver = state.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
        driver.localOnly = localOnly;
        driver.parameters = values.Select(v => new VRC_AvatarParameterDriver.Parameter
        {
            name = v.name, value = v.on ? 1f : 0f, type = VRC_AvatarParameterDriver.ChangeType.Set
        }).ToList();
    }

    static VRCExpressionParameters.Parameter ExpressionBool(string name, bool synced) => new VRCExpressionParameters.Parameter
    {
        name = name, valueType = VRCExpressionParameters.ValueType.Bool, networkSynced = synced, saved = false, defaultValue = 0f
    };

    static AnimationClip NewClip(string name) => new AnimationClip { name = name, frameRate = FrameRate };

    static AnimationClip SaveClip(string folder, AnimationClip clip)
    {
        AssetDatabase.CreateAsset(clip, folder + "/" + clip.name + ".anim");
        return clip;
    }

    static EditorCurveBinding Property(Transform root, Component target, string property) =>
        EditorCurveBinding.FloatCurve(PathOf(root, target.transform), target.GetType(), property);

    internal static string WeightName(int source) => WeightPrefix + source + ".Weight";

    static void SetWeight(Transform root, AnimationClip clip, VRCConstraintBase target, int source, Keyframe[] keys) =>
        AnimationUtility.SetEditorCurve(clip, Property(root, target, WeightName(source)), new AnimationCurve(keys));

    static EditorCurveBinding ActiveBinding(Transform root, Transform target) =>
        EditorCurveBinding.FloatCurve(PathOf(root, target), typeof(GameObject), "m_IsActive");

    static void SetActive(Transform root, AnimationClip clip, Transform target, bool active, float length) =>
        SetConstant(clip, ActiveBinding(root, target), active ? 1f : 0f, length);

    static void SetConstant(AnimationClip clip, EditorCurveBinding binding, float value, float length) =>
        AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(0f, length, value));

    static void SetStep(AnimationClip clip, EditorCurveBinding binding, params Keyframe[] keys)
    {
        var curve = new AnimationCurve(keys);
        for (int i = 0; i < keys.Length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
        }
        AnimationUtility.SetEditorCurve(clip, binding, curve);
    }

    static Texture2D CreateIcon(string folder, EchoClone clone)
    {
        if (Cfg.Ids.Length > 2 || char.IsDigit(clone.Id[0])) return NumberIcon(folder, clone);
        string id = clone.Id;
        const int size = 128;
        bool black = id == "A";
        var circle = black ? Color.black : Color.white;
        var letter = black ? Color.white : Color.black;
        var strokes = black ? new[]
        {
            new Vector2(42, 37), new Vector2(64, 91), new Vector2(86, 37),
            new Vector2(80, 54), new Vector2(48, 54)
        } : new[]
        {
            new Vector2(46, 37), new Vector2(46, 91), new Vector2(68, 91), new Vector2(80, 86),
            new Vector2(83, 77), new Vector2(78, 68), new Vector2(66, 64), new Vector2(46, 64),
            new Vector2(68, 64), new Vector2(83, 60), new Vector2(87, 50), new Vector2(82, 41),
            new Vector2(70, 37), new Vector2(46, 37)
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var point = new Vector2(x + 0.5f, y + 0.5f);
            float alpha = Mathf.Clamp01(58.5f - Vector2.Distance(point, Vector2.one * 64f));
            float ink = 0f;
            for (int i = 1; i < strokes.Length; i++)
            {
                if (black && i == 3) continue;
                var start = strokes[i - 1];
                var segment = strokes[i] - start;
                float fraction = Mathf.Clamp01(Vector2.Dot(point - start, segment) / segment.sqrMagnitude);
                ink = Mathf.Max(ink, Mathf.Clamp01(4.5f - Vector2.Distance(point, start + fraction * segment)));
            }
            var color = Color.Lerp(circle, letter, ink);
            color.a = alpha;
            pixels[y * size + x] = color;
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        string path = folder + "/Clone" + id + ".png";
        texture.SetPixels32(pixels);
        texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (!asset) throw Failed("could not import menu icon " + path);
        return asset;
    }

    static Texture2D NumberIcon(string folder, EchoClone clone) =>
        DigitIcon(folder, "Clone" + clone.Id, (clone.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Color.HSVToRGB(clone.Index / (float)Cfg.Ids.Length, 0.75f, 0.85f));

    static Texture2D DigitIcon(string folder, string fileName, string text, Color disc)
    {
        const int size = 128;
        var seg = new[]
        {
            new Vector4(0, 1, 1, 1), new Vector4(1, 1, 1, 0.5f), new Vector4(1, 0.5f, 1, 0), new Vector4(0, 0, 1, 0),
            new Vector4(0, 0.5f, 0, 0), new Vector4(0, 1, 0, 0.5f), new Vector4(0, 0.5f, 1, 0.5f)
        };
        var digits = new[] { "abcdef", "bc", "abged", "abgcd", "fgbc", "afgcd", "afgedc", "abc", "abcdefg", "abcdfg" };
        float digitW = 24f, digitH = 46f, gap = 12f;
        float total = text.Length * digitW + (text.Length - 1) * gap;
        var strokes = new List<(Vector2 a, Vector2 b)>();
        for (int d = 0; d < text.Length; d++)
        {
            float x0 = 64f - total / 2f + d * (digitW + gap), y0 = 64f - digitH / 2f;
            foreach (char c in digits[text[d] - '0'])
            {
                var v = seg[c - 'a'];
                strokes.Add((new Vector2(x0 + v.x * digitW, y0 + v.y * digitH), new Vector2(x0 + v.z * digitW, y0 + v.w * digitH)));
            }
        }
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var point = new Vector2(x + 0.5f, y + 0.5f);
            float alpha = Mathf.Clamp01(58.5f - Vector2.Distance(point, Vector2.one * 64f));
            float ink = 0f;
            foreach (var (a, b) in strokes)
            {
                var segment = b - a;
                float fraction = Mathf.Clamp01(Vector2.Dot(point - a, segment) / segment.sqrMagnitude);
                ink = Mathf.Max(ink, Mathf.Clamp01(5f - Vector2.Distance(point, a + fraction * segment)));
            }
            var color = Color.Lerp(disc, Color.white, ink);
            color.a = alpha;
            pixels[y * size + x] = color;
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        string path = folder + "/" + fileName + ".png";
        texture.SetPixels32(pixels);
        texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (!asset) throw Failed("could not import menu icon " + path);
        return asset;
    }
}
