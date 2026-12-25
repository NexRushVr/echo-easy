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
using VRC.SDK3.Dynamics.PhysBone.Components;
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
          .Concat(Cfg.Swap ? SwapParams() : new VRCExpressionParameters.Parameter[0])
          .Concat(TrickParams(clones)).ToArray();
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
            if (Cfg.Pocket) controller.AddParameter(clone.Param(Away), AnimatorControllerParameterType.Bool);
            var page = more != null && clone.Index >= 6 ? more : submenu;
            page.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "Clone " + clone.Id,
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = clone.Param("Menu") },
                value = 1f,
                icon = CreateIcon(folder, clone)
            });
            ForClone(clone.Id, () => AddCloneLayers(root.transform, clone, controller, folder, report));
            AddMotionLayer(root.transform, clone, controller, folder);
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
        if (Cfg.Kind != EchoKind.Shadow) lastPage.controls.Add(new VRCExpressionsMenu.Control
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
            AddSwapSleepLayer(root.transform, controller, folder, clones);
        }
        AddHeads(root.transform, clones, controller, expression, lastPage, folder);
        if (Cfg.Speeds) AddSpeedLayers(controller);
        if (Cfg.Vanish) AddVanishLayer(root.transform, controller, folder, clones);
        if (Cfg.Hop) AddHopLayer(root.transform, controller, folder, clones);
        if (Cfg.Tricks) AddTricksPage(submenu, expression, folder, clones);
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
    static string PlaceLabel => Cfg.Kind == EchoKind.Shadow ? "Shadow " : "Place ";
    static void MakeEasyMenu(VRCExpressionsMenu page, VRCExpressionParameters expression, string folder, EchoClone[] clones)
    {
        if (page.controls.Any(c => c.name == "More")) throw Failed("the Easy menu fits clones on one page only");
        int topCount = EasyTopCount(clones.Select(c => c.Index));
        if (topCount > 8) throw Failed($"the Easy top page would hold {topCount} buttons (8 max): fewer clones or fewer Swap clones");
        var settings = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        settings.Parameters = expression;
        foreach (string name in new[] { "Countdown", "Indicator", "Clone SPS", "Smooth", HeadsPage, "Clear all", TricksOnTop ? null : TricksPage })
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
            place.name = PlaceLabel + clone.Id;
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
        if (TricksOnTop) top.Add(page.controls.First(c => c.name == TricksPage));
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
        if (Cfg.Kind == EchoKind.Shadow) { AddShadowLayers(root, clone, controller, folder, report); return; }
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
        if (Cfg.Speeds) foreach (var state in new[] { replay, replaySmooth }.Where(x => x)) { state.speedParameterActive = true; state.speedParameter = SpeedNow; }
        if (Cfg.CanHide) AddHiding(root, clone, folder, command, idle, playing, view, captured, new[] { replay, replaySmooth }.Where(x => x).ToArray(), clear, hud[HudPhase.Idle]);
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
        var (start, stop) = CaptureWindow(slot);
        var keys = new List<Keyframe>();
        if (start > 0f) keys.Add(new Keyframe(0f, 0f));
        keys.Add(new Keyframe(start, 1f));
        keys.Add(new Keyframe(stop, 0f));
        if (stop < TakeSeconds) keys.Add(new Keyframe(TakeSeconds, 0f));
        keys.Add(new Keyframe(end, 0f));
        return keys.ToArray();
    }

    static AnimationClip MakePlayClip(Transform root, EchoClone clone, bool smooth = false)
    {
        var clip = ViewClip(root, clone, smooth ? "PlaySmooth" : "Play", true, true, PlaySeconds);
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        if (Cfg.Kind == EchoKind.Still) return clip;
        if (Cfg.Kind == EchoKind.Reel) return MakeReelPlayClip(root, clone, clip);

        float seamStart = TakeSeconds - SeamSeconds;
        int seamSamples = Mathf.RoundToInt(SeamSeconds * FrameRate);
        float[] times = Enumerable.Range(0, Mathf.RoundToInt(seamStart * SamplesPerSecond))
            .Select(i => (float)i / SamplesPerSecond)
            .Concat(Enumerable.Range(0, seamSamples + 1).Select(i => seamStart + (float)i / FrameRate)).ToArray();
        if (smooth && Banks.Length > 2) return MakeLongSmoothPlayClip(root, clone, clip);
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
        int banks = Cfg.SmoothToggle ? Banks.Length / 2 : Banks.Length;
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

    static float StartWeight(float t)
    {
        float lastStep = (float)((float)(Slots - 1) / SamplesPerSecond);
        float f = Mathf.Clamp01((t - lastStep) * SamplesPerSecond);
        float s = SeamSeconds > 0f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TakeSeconds - SeamSeconds, TakeSeconds, t)) : 0f;
        return 1f - (1f - f) * (1f - s);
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

    static AnimationClip MakeLongSmoothPlayClip(Transform root, EchoClone clone, AnimationClip clip)
    {
        int groups = Banks.Length / 2, startSource = Banks.Length;
        float Edge(int j) => (j - 0.5f) / SamplesPerSecond;
        int last = Mathf.Min(Slots - 1, Mathf.FloorToInt((TakeSeconds - SeamSeconds) * SamplesPerSecond + 0.5f + 0.0001f));
        if (last < 2) return MakeStartPosePlayClip(root, clone, clip);
        int GroupOf(int pose) => Mathf.Clamp(pose / 15, 0, groups - 1);
        var times = new List<float>();
        var outputs = new List<float[]>();
        var relays = new List<float[][]>();
        void Add(float time, float[] output, Func<int, float[]> relay)
        {
            if (times.Count > 0 && time - times[times.Count - 1] < 0.0001f) return;
            times.Add(time); outputs.Add(output); relays.Add(Enumerable.Range(0, Banks.Length).Select(relay).ToArray());
        }
        float[] Output(int a, float wa, int b, float wb) { var w = new float[startSource + 1]; w[a] = wa; w[b] += wb; return w; }
        void Straight(float t, int group) { float w = StartWeight(t); Add(t, Output(group, 1f - w, startSource, w), bank => GroupWeights(bank, t)); }
        void Round(float t, int j, float f) => Add(t, Output(GroupOf(j - 1), 1f - f, groups + GroupOf(j), f),
            bank => bank < groups ? GroupPair(bank, j - 1, j, (f + 1f) / 2f) : GroupPair(bank, j, j + 1, f / 2f));

        Straight(0f, 0);
        for (int j = 1; j < last; j++) { Round(Edge(j), j, 0f); Round(Edge(j + 1) - SmoothEdge, j, 1f); }
        float roundTo = Edge(last), blendFrom = Mathf.Min((float)(Slots - 1) / SamplesPerSecond, TakeSeconds - SeamSeconds);
        var rest = Enumerable.Range(0, Slots).Select(i => (float)i / SamplesPerSecond).Where(t => t > roundTo)
            .Concat(Enumerable.Range(1, groups - 1).Select(k => (float)BankStarts[k] / SamplesPerSecond - RelayHandoff).Where(t => t > roundTo))
            .Concat(Enumerable.Range(0, Mathf.CeilToInt((TakeSeconds - blendFrom) * FrameRate) + 1).Select(i => blendFrom + (float)i / FrameRate)
                .Where(t => t > roundTo + 0.0001f && t < TakeSeconds - 0.0001f && Mathf.Abs(t * SamplesPerSecond - Mathf.Round(t * SamplesPerSecond)) > 0.01f))
            .OrderBy(t => t);
        Round(roundTo, last, 0f);
        foreach (float t in rest) Straight(t, GroupOf(Mathf.FloorToInt(t * SamplesPerSecond + 0.0001f)));
        Straight(TakeSeconds, groups - 1);

        float[] at = times.ToArray();
        var outCurves = Enumerable.Range(0, startSource + 1).Select(s => LinearKeys(at, outputs.Select(w => w[s]).ToArray())).ToArray();
        var relayCurves = Banks.Select((slots, bank) => slots.Select((_, i) => LinearKeys(at, relays.Select(r => r[bank][i]).ToArray())).ToArray()).ToArray();
        for (int bone = 0; bone < clone.Output.Length; bone++)
        {
            for (int s = 0; s <= startSource; s++) SetWeight(root, clip, clone.Output[bone], s, outCurves[s]);
            for (int bank = 0; bank < Banks.Length; bank++)
            for (int i = 0; i < Banks[bank].Length; i++)
                SetWeight(root, clip, clone.Relay[bank, bone], i, relayCurves[bank][i]);
        }
        return clip;
    }

    static float[] GroupPair(int bank, int a, int b, float toB)
    {
        var slots = Banks[bank];
        var weights = new float[slots.Length];
        weights[Mathf.Clamp(a - slots[0], 0, slots.Length - 1)] += 1f - toB;
        weights[Mathf.Clamp(b - slots[0], 0, slots.Length - 1)] += toB;
        return weights;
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
        ShowBubble(root, clone, clip, show, length);
        SetAwake(root, clip, clone.Anchor.transform, phase != "Idle", length);
        return clip;
    }

    static void SetAwake(Transform root, AnimationClip clip, Transform anchor, bool awake, float length)
    {
        var bindings = Sleepers(anchor).Select(part => Property(root, part, part is VRCPhysBone ? "m_Enabled" : nameof(VRCConstraintBase.IsActive))).ToArray();
        AnimationUtility.SetEditorCurves(clip, bindings, bindings.Select(_ => AnimationCurve.Constant(0f, length, awake ? 1f : 0f)).ToArray());
    }

    internal static IEnumerable<Component> Sleepers(Transform anchor)
    {
        foreach (var chain in anchor.GetComponentsInChildren<VRCPhysBone>(true))
            if (chain.enabled && chain.GetComponent<VRCPhysBone>() == chain) yield return chain;
        if (Cfg.Kind == EchoKind.Still && !anchor.name.StartsWith(Prefix(LiveId), StringComparison.Ordinal)) yield break;
        foreach (var constraint in anchor.GetComponentsInChildren<VRCConstraintBase>(true))
            if (constraint.IsActive && constraint.transform != anchor && constraint.GetComponent(constraint.GetType()) == constraint) yield return constraint;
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

public static partial class OCEcho
{
    internal const float SmallestScale = 0.02f;
    internal const float PopSeconds = 0.35f, GrowSeconds = 1.2f, DropSeconds = 0.6f, DropHeight = 3f;
    internal const float BiggerFactor = 1.5f, BiggerSeconds = 180f, TurnSeconds = 180f, CreepMetres = 1f, CreepSeconds = 60f;

    static bool MotionOn => Cfg.Kind != EchoKind.Shadow && (Cfg.Arrival != EchoEasySettings.Arrival.None || Cfg.Slow != EchoEasySettings.SlowChange.None);

    internal static (float size, float height) ArrivalAt(EchoEasySettings.Arrival arrival, float t)
    {
        switch (arrival)
        {
            case EchoEasySettings.Arrival.Pop:
            {
                float up = PopSeconds * 0.65f;
                return (t < up ? Mathf.SmoothStep(SmallestScale, 1.12f, t / up) : Mathf.SmoothStep(1.12f, 1f, (t - up) / (PopSeconds - up)), 0f);
            }
            case EchoEasySettings.Arrival.Grow: return (Mathf.SmoothStep(SmallestScale, 1f, t / GrowSeconds), 0f);
            case EchoEasySettings.Arrival.DropIn: { float f = Mathf.Clamp01(t / DropSeconds); return (1f, DropHeight * (1f - f * f)); }
            default: return (1f, 0f);
        }
    }

    internal static float ArrivalSeconds(EchoEasySettings.Arrival arrival) => arrival == EchoEasySettings.Arrival.Pop ? PopSeconds
        : arrival == EchoEasySettings.Arrival.Grow ? GrowSeconds : arrival == EchoEasySettings.Arrival.DropIn ? DropSeconds : 0f;

    internal static float SlowBiggest(float size) => Mathf.Max(size, Mathf.Min(size * BiggerFactor, EchoEasySettings.MaxSize));

    static void AddMotionLayer(Transform root, EchoClone clone, AnimatorController controller, string folder)
    {
        if (!MotionOn) return;
        string play = clone.Param("Play"), rec = clone.Param("Rec"), latch = clone.Param("Captured");
        bool arrives = Cfg.Arrival != EchoEasySettings.Arrival.None;
        var layer = AddLayer(controller, "OCEcho " + clone.Id + " Motion");
        AnimatorState Hold(string name, float at) => State(layer, name, SaveClip(folder, MotionClip(root, clone, name, new[] { 0f, PrimeSeconds }, _ => ArrivalAt(Cfg.Arrival, at))));
        float length = ArrivalSeconds(Cfg.Arrival);
        var rest = Hold("Rest", length);
        var stay = State(layer, "Stay", SaveClip(folder, SlowClip(root, clone)));
        layer.defaultState = rest;
        var shown = new[] { (play, true), (latch, true), (rec, false) };
        void Leave(AnimatorState from)
        {
            Transition(from, rest, false, (latch, false));
            Transition(from, rest, false, (play, false), (rec, false));
        }
        if (!arrives)
        {
            Transition(rest, stay, false, shown);
            Leave(stay);
            Transition(stay, rest, false, (rec, true));
            return;
        }
        var wait = Hold("Wait", 0f);
        int steps = Mathf.CeilToInt(length * 60f);
        var arrive = State(layer, "Arrive", SaveClip(folder, MotionClip(root, clone, "Arrive",
            Enumerable.Range(0, steps + 1).Select(i => length * i / steps).ToArray(), t => ArrivalAt(Cfg.Arrival, t))));
        Transition(rest, wait, false, (latch, true));
        Transition(wait, rest, false, (latch, false));
        Transition(wait, arrive, false, shown);
        foreach (var state in new[] { arrive, stay })
        {
            Leave(state);
            Transition(state, wait, false, (rec, true));
        }
        Transition(arrive, stay, true);
    }

    static AnimationClip MotionClip(Transform root, EchoClone clone, string name, float[] times, Func<float, (float size, float height)> at)
    {
        var clip = NewClip(clone.Id + "_Motion" + name);
        var values = times.Select(at).ToArray();
        WriteMotion(root, clone, clip, times, values.Select(v => v.size * Cfg.Size).ToArray(), values.Select(v => v.height).ToArray(), null, null);
        return clip;
    }

    static AnimationClip SlowClip(Transform root, EchoClone clone)
    {
        var clip = NewClip(clone.Id + "_MotionStay");
        float[] One(params float[] v) => v;
        switch (Cfg.Slow)
        {
            case EchoEasySettings.SlowChange.Bigger:
                WriteMotion(root, clone, clip, One(0f, BiggerSeconds), One(Cfg.Size, SlowBiggest(Cfg.Size)), One(0f, 0f), null, null);
                break;
            case EchoEasySettings.SlowChange.Creep:
                WriteMotion(root, clone, clip, One(0f, CreepSeconds), One(Cfg.Size, Cfg.Size), One(0f, 0f), One(0f, CreepMetres), null);
                break;
            case EchoEasySettings.SlowChange.Turn:
            {
                var times = Enumerable.Range(0, 37).Select(i => TurnSeconds * i / 36f).ToArray();
                WriteMotion(root, clone, clip, times, times.Select(_ => Cfg.Size).ToArray(), times.Select(_ => 0f).ToArray(), null, times.Select(t => 360f * t / TurnSeconds).ToArray());
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                break;
            }
            default:
                WriteMotion(root, clone, clip, One(0f, PrimeSeconds), One(Cfg.Size, Cfg.Size), One(0f, 0f), null, null);
                break;
        }
        return clip;
    }

    static void WriteMotion(Transform root, EchoClone clone, AnimationClip clip, float[] times, float[] size, float[] height, float[] ahead, float[] yaw)
    {
        var target = clone.PuppetAnchor;
        void Set(string property, float[] values) =>
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(PathOf(root, target), typeof(Transform), property), new AnimationCurve(LinearKeys(times, values)));
        foreach (string axis in new[] { "x", "y", "z" }) Set("m_LocalScale." + axis, size);
        float[] zero = times.Select(_ => 0f).ToArray();
        Set("m_LocalPosition.x", zero);
        Set("m_LocalPosition.y", height);
        Set("m_LocalPosition.z", ahead ?? zero);
        if (Cfg.Slow != EchoEasySettings.SlowChange.Turn) return;
        float[] half = (yaw ?? zero).Select(a => a * 0.5f * Mathf.Deg2Rad).ToArray();
        Set("m_LocalRotation.x", zero);
        Set("m_LocalRotation.y", half.Select(Mathf.Sin).ToArray());
        Set("m_LocalRotation.z", zero);
        Set("m_LocalRotation.w", half.Select(Mathf.Cos).ToArray());
    }

    static void ValidateMotion(Transform root, AnimatorController fx, string id)
    {
        if (!MotionOn) return;
        var layer = fx.layers.FirstOrDefault(l => l.name.EndsWith("OCEcho " + id + " Motion", StringComparison.Ordinal));
        if (layer == null) throw Failed("the entrance / slow change layer of clone " + id + " is missing from the built avatar");
        string path = PathOf(root, FindAnchor(root, id)) + "/" + Prefix(id) + "PuppetAnchor";
        foreach (var state in AllStates(layer.stateMachine))
        {
            if (state.writeDefaultValues) throw Failed("VRCFury compiled an Echo motion state with Write Defaults on: " + state.name);
            if (!(state.motion is AnimationClip clip) || !AnimationUtility.GetCurveBindings(clip).Any(b => b.path == path && b.propertyName.StartsWith("m_LocalScale", StringComparison.Ordinal)))
                throw Failed($"the entrance / slow change of clone {id} has nothing to move in state '{state.name}'");
        }
    }

    internal const int ShadowMinPoses = 4;
    internal static float ShadowDelay(int poses, int rate) => (poses - 2) / (float)rate;
    internal static int ShadowPoses(float seconds, int rate) => Mathf.Max(ShadowMinPoses, Mathf.RoundToInt(seconds * rate) + 2);
    internal static float ShadowSideOf(int index, float side) => (index % 2 == 0 ? 1f : -1f) * (index / 2 + 1) * side;
    internal const string SideSuffix = "Side_Anchor";

    static Transform BuildSide(GameObject root, string id, Transform hips)
    {
        var side = Child(RigParent(root.transform), Prefix(id) + SideSuffix);
        side.localPosition = Vector3.right * ShadowSideOf(Array.IndexOf(Cfg.Ids, id), Cfg.ShadowSide);
        var chain = new List<Transform>();
        for (var t = hips; t && t != root.transform; t = t.parent) chain.Insert(0, t);
        var at = side;
        foreach (var t in chain)
        {
            at = Child(at, "Side" + chain.IndexOf(t));
            at.localPosition = t.localPosition; at.localRotation = t.localRotation; at.localScale = t.localScale;
        }
        AddSource(NewBoneConstraint(at, true, true, true), hips, 1f);
        return at;
    }

    static void AddShadowLayers(Transform root, EchoClone clone, AnimatorController controller, string folder, StringBuilder report)
    {
        string menu = clone.Param("Menu"), rec = clone.Param("Rec"), play = clone.Param("Play"), latch = clone.Param("Captured");
        var command = AddLayer(controller, "OCEcho " + clone.Id + " Wearer");
        AnimatorState Phase(string name, HudPhase phase) => State(command, name, SaveClip(folder, BuildHudClip(root, clone, phase)));
        var idle = Phase("Idle", HudPhase.Idle);
        var filling = Phase("Filling", HudPhase.Record);
        var on = Phase("Play", HudPhase.Playing);
        command.defaultState = idle;
        Drive(idle, true, (rec, false), (play, false));
        Drive(filling, true, (rec, false), (play, true));
        Drive(on, true, (rec, false), (play, true));
        Transition(idle, filling, false, (Local, true), (menu, true));
        foreach (var state in new[] { filling, on })
        {
            Transition(state, idle, false, (menu, false));
            Transition(state, idle, false, (Local, false));
        }
        Transition(filling, on, true);

        AnimationClip View(string name, bool frozen)
        {
            var clip = NewClip(clone.Id + "_Shadow" + name);
            SetConstant(clip, Property(root, clone.Anchor, nameof(VRCConstraintBase.FreezeToWorld)), frozen ? 1f : 0f, PrimeSeconds);
            foreach (var slot in clone.Capture.Cast<VRCConstraintBase>().Concat(clone.Snapshot))
                SetConstant(clip, Property(root, slot, nameof(VRCConstraintBase.IsActive)), 0f, PrimeSeconds);
            return SaveClip(folder, clip);
        }
        var view = AddLayer(controller, "OCEcho " + clone.Id + " Capture");
        var rest = State(view, "Idle", View("Idle", false));
        var prime = State(view, "Freeze", View("Freeze", true));
        var shadowClip = MakeShadowClip(root, clone);
        VerifyShadowClip(root, clone, shadowClip, report);
        var shadow = State(view, "Shadow", SaveClip(folder, shadowClip));
        view.defaultState = rest;
        Transition(rest, prime, false, (play, true));
        Transition(prime, rest, false, (play, false));
        Transition(shadow, rest, false, (play, false));
        Transition(prime, shadow, true);

        AnimationClip Skins(string name, bool shown, float length)
        {
            var clip = NewClip(clone.Id + "_ShadowShow" + name);
            foreach (var skin in clone.Skins)
                SetConstant(clip, EditorCurveBinding.FloatCurve(PathOf(root, skin.transform), typeof(SkinnedMeshRenderer), "m_Enabled"), shown ? 1f : 0f, length);
            ShowBubble(root, clone, clip, shown, length);
            return SaveClip(folder, clip);
        }
        var show = AddLayer(controller, "OCEcho " + clone.Id + " Show");
        var hidden = State(show, "Hidden", Skins("Hidden", false, PrimeSeconds));
        var first = State(show, "FirstRound", Skins("FirstRound", false, TakeSeconds + 2f / SamplesPerSecond));
        var shown = State(show, "Shown", Skins("Shown", true, PrimeSeconds));
        show.defaultState = hidden;
        Drive(hidden, false, (latch, false));
        Drive(shown, false, (latch, true));
        Transition(hidden, first, false, (play, true));
        Transition(first, hidden, false, (play, false));
        Transition(shown, hidden, false, (play, false));
        Transition(first, shown, true);
    }

    internal static (float[][] relays, float[] output) ShadowWeights(int k, float f)
    {
        int from = (k + 1) % Slots, active = Banks.Length - 1;
        while (active > 0 && BankStarts[active] > from) active--;
        bool wraps = from == Slots - 1;
        var relays = Banks.Select((slots, bank) =>
        {
            var w = new float[slots.Length];
            int a = Mathf.Clamp(from - slots[0], 0, slots.Length - 1);
            if (bank == active && !wraps) { w[a] = 1f - f; w[a + 1] += f; }
            else w[a] = 1f;
            return w;
        }).ToArray();
        var output = new float[Banks.Length + 1];
        output[active] = wraps ? 1f - f : 1f;
        output[Banks.Length] = wraps ? f : 0f;
        return (relays, output);
    }

    static AnimationClip MakeShadowClip(Transform root, EchoClone clone)
    {
        var clip = NewClip(clone.Id + "_Shadow");
        SetConstant(clip, Property(root, clone.Anchor, nameof(VRCConstraintBase.FreezeToWorld)), 1f, TakeSeconds);
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        for (int slot = 0; slot < Slots; slot++)
        {
            var keys = ShadowCaptureKeys(slot);
            for (int bone = 0; bone < clone.Capture.GetLength(1); bone++)
                SetStep(clip, Property(root, clone.Capture[slot, bone], nameof(VRCConstraintBase.IsActive)), keys);
            if (slot == 0) foreach (var held in clone.Snapshot) SetStep(clip, Property(root, held, nameof(VRCConstraintBase.IsActive)), keys);
        }
        var starts = Enumerable.Range(0, Slots).Select(k => ShadowWeights(k, 0f)).ToArray();
        var ends = Enumerable.Range(0, Slots).Select(k => ShadowWeights(k, 1f)).ToArray();
        for (int bone = 0; bone < clone.Output.Length; bone++)
        {
            for (int bank = 0; bank < Banks.Length; bank++)
                for (int i = 0; i < Banks[bank].Length; i++)
                    SetWeight(root, clip, clone.Relay[bank, bone], i, ShadowKeys(starts.Select(s => s.relays[bank][i]).ToArray(), ends.Select(s => s.relays[bank][i]).ToArray()));
            for (int i = 0; i <= Banks.Length; i++)
                SetWeight(root, clip, clone.Output[bone], i, ShadowKeys(starts.Select(s => s.output[i]).ToArray(), ends.Select(s => s.output[i]).ToArray()));
        }
        return clip;
    }

    internal static Keyframe[] ShadowCaptureKeys(int slot)
    {
        float start = (float)slot / SamplesPerSecond, stop = (float)(slot + 1) / SamplesPerSecond;
        bool last = slot == Slots - 1;
        var keys = new List<Keyframe>();
        if (slot > 0) keys.Add(new Keyframe(0f, 0f));
        keys.Add(new Keyframe(start, 1f));
        if (!last) keys.Add(new Keyframe(stop, 0f));
        keys.Add(new Keyframe(TakeSeconds, last ? 1f : 0f));
        return keys.ToArray();
    }

    internal static Keyframe[] ShadowKeys(float[] start, float[] end)
    {
        var keys = new List<Keyframe>();
        void Add(float time, float value, bool hold)
        {
            if (keys.Count > 0)
            {
                var before = keys[keys.Count - 1];
                if (!float.IsInfinity(before.outTangent)) before.outTangent = (value - before.value) / (time - before.time);
                keys[keys.Count - 1] = before;
                keys.Add(new Keyframe(time, value, float.IsInfinity(before.outTangent) ? 0f : before.outTangent, hold ? float.PositiveInfinity : 0f));
            }
            else keys.Add(new Keyframe(time, value, 0f, hold ? float.PositiveInfinity : 0f));
        }
        for (int k = 0; k < start.Length; k++)
        {
            float from = (float)k / SamplesPerSecond, to = (float)(k + 1) / SamplesPerSecond;
            if (k == 0 || start[k] != end[k - 1]) Add(from, start[k], false);
            if (k == start.Length - 1) Add(TakeSeconds, end[k], false);
            else if (start[k + 1] != end[k]) Add(to - RelayHandoff, end[k], true);
            else if (end[k] - start[k] != end[k + 1] - start[k + 1]) Add(to, end[k], false);
        }
        return keys.ToArray();
    }

    static void VerifyShadowClip(Transform root, EchoClone clone, AnimationClip clip, StringBuilder report)
    {
        if (!clip.isLooping || Mathf.Abs(clip.length - TakeSeconds) > 0.0001f) throw Failed("the shadow clip must loop at " + TakeSeconds + " seconds");
        AnimationCurve Curve(VRCConstraintBase target, string property) => AnimationUtility.GetEditorCurve(clip, Property(root, target, property)) ?? throw Failed("missing shadow curve on " + PathOf(root, target.transform));
        var relays = Enumerable.Range(0, Banks.Length).Select(bank => Banks[bank].Select((_, i) => Curve(clone.Relay[bank, 0], WeightName(i))).ToArray()).ToArray();
        var output = Enumerable.Range(0, Banks.Length + 1).Select(i => Curve(clone.Output[0], WeightName(i))).ToArray();
        var taking = Enumerable.Range(0, Slots).Select(slot => Curve(clone.Capture[slot, 0], nameof(VRCConstraintBase.IsActive))).ToArray();
        int steps = Slots * 40;
        for (int s = 0; s < steps; s++)
        {
            float t = TakeSeconds * (s + 0.5f) / steps;
            var read = new float[Slots];
            var o = output.Select(c => c.Evaluate(t)).ToArray();
            read[0] += o[Banks.Length];
            for (int bank = 0; bank < Banks.Length; bank++)
            {
                var w = relays[bank].Select(c => c.Evaluate(t)).ToArray();
                if (Mathf.Abs(w.Sum() - 1f) > 0.003f) throw Failed($"shadow relay {bank} weights add up to {w.Sum()} at {t}");
                for (int i = 0; i < w.Length; i++) read[Banks[bank][i]] += o[bank] * w[i];
            }
            if (Mathf.Abs(o.Sum() - 1f) > 0.003f) throw Failed($"shadow output weights add up to {o.Sum()} at {t}");
            for (int slot = 0; slot < Slots; slot++)
                if (read[slot] > 0.0001f && taking[slot].Evaluate(t) > 0.5f) throw Failed($"the shadow reads pose {slot} while it is being taken, at {t}");
        }
        report.AppendLine(FormattableString.Invariant($"OCECHO_SHADOW {clone.Id} poses={Slots} rate={SamplesPerSecond}/s behind={ShadowDelay(Slots, SamplesPerSecond):0.##}s side={ShadowSideOf(clone.Index, Cfg.ShadowSide):0.##}"));
    }

    static void ValidateShadow(Transform root, AnimatorState[] states, Transform anchor, string id)
    {
        string prefix = Prefix(id);
        var slots = anchor ? anchor.Find(prefix + "Slots") : null;
        var capture = slots ? slots.GetComponentsInChildren<VRCConstraintBase>(true) : new VRCConstraintBase[0];
        if (capture.Length == 0 || capture.Length % Slots != 0 || capture.Any(c => c.IsActive)) throw Failed("compiled shadow poses are incomplete or active at rest for " + id);
        if (!RigParent(root).Find(prefix + SideSuffix)) throw Failed("compiled shadow " + id + " lost the object that keeps it beside you");
        string slotPath = PathOf(root, slots) + "/", relayPath = PathOf(root, anchor) + "/" + prefix + "Relays/", anchorPath = PathOf(root, anchor);
        int shadows = 0;
        foreach (var state in states)
        {
            if (!(state.motion is AnimationClip clip)) continue;
            var bindings = AnimationUtility.GetCurveBindings(clip);
            int taken = bindings.Count(b => b.path.StartsWith(slotPath, StringComparison.Ordinal));
            bool plays = bindings.Any(b => b.path.StartsWith(relayPath, StringComparison.Ordinal));
            if ((taken > 0 || plays || bindings.Any(b => b.path == anchorPath && b.propertyName == nameof(VRCConstraintBase.FreezeToWorld))) && state.writeDefaultValues)
                throw Failed("VRCFury compiled an Echo capture state with Write Defaults on: " + state.name);
            if (!plays) continue;
            var lost = bindings.Where(b => b.path.StartsWith(anchorPath + "/", StringComparison.Ordinal) && !IsSpsCopyPath(b.path)).FirstOrDefault(b => !root.Find(b.path) || !root.Find(b.path).GetComponent(b.type));
            if (taken != capture.Length || !clip.isLooping || Mathf.Abs(clip.length - TakeSeconds) > 0.001f || lost.path != null)
                throw Failed($"compiled shadow clip of {id} is not complete (poses {taken} of {capture.Length}, looping={clip.isLooping}, length={clip.length} vs {TakeSeconds}, missing '{lost.path}')");
            shadows++;
        }
        if (shadows != 1) throw Failed($"expected one compiled shadow clip for {id}, found {shadows}");
    }

    internal const string LookMe = "OCEcho/LookMe", LookHere = "OCEcho/LookHere";
    internal const string LookMenu = "OCEcho/LookMenu";
    internal const string LookSpotName = "EchoLook_Anchor", LookHeadName = "EchoLookHead";
    internal const float LookSide = 1.5f, LookBack = 1.35f, LookBlendSeconds = 0.6f;

    static void BuildHeads(GameObject root, Animator animator, Channel[] channels, EchoClone[] clones, StringBuilder report)
    {
        if (!Cfg.Heads) return;
        int b = Array.FindIndex(channels, c => c.Bone == HumanBodyBones.Head);
        if (b < 0) throw Failed("turning heads need the head to be recorded: do not leave out the head bone");
        var live = channels[b].Live;
        var spot = Child(RigParent(root.transform), LookSpotName);
        spot.position = live.position;
        AddSource(AddConstraint<VRCPositionConstraint>(spot, false, true), live, 1f);
        float unit = Mathf.Max(0.05f, Vector3.Distance(live.position, channels[0].Live.position)) * 0.5f;
        foreach (var clone in clones)
        {
            var head = IsStill(clone.Id) ? clone.Capture[0, b].transform : clone.Output[b].transform;
            var front = clone.Puppet.rotation;
            var frame = Child(head.parent, "EchoLookFrame");
            frame.SetPositionAndRotation(head.position, front);
            frame.localScale = Divide(new Vector3(LookSide, LookSide, 1f) * unit, head.parent.lossyScale);
            var aim = Child(frame, "EchoLookAim");
            var tip = Child(aim, "EchoLookTip");
            tip.localPosition = Vector3.forward;
            clone.LookAim = Aim(aim, Vector3.forward, Vector3.up, frame);
            AddSource(clone.LookAim, live, 1f);
            AddSource(clone.LookAim, spot, 0f);
            var turned = Child(head.parent, LookHeadName);
            turned.SetPositionAndRotation(head.position - front * Vector3.forward * (LookBack * unit), head.rotation);
            var toLocal = Quaternion.Inverse(head.rotation) * front;
            AddSource(Aim(turned, toLocal * Vector3.forward, toLocal * Vector3.up, frame), tip, 1f);
            var held = Child(head.parent, "EchoLookHeld");
            held.localPosition = head.localPosition; held.localRotation = head.localRotation;
            var recorded = IsStill(clone.Id) ? clone.Capture[0, b] : clone.Output[b];
            var moved = NewBoneConstraint(held, false, recorded.SolveInLocalSpace, recorded.IsActive);
            for (int i = 0; i < recorded.Sources.Count; i++) moved.Sources.Add(recorded.Sources[i]);
            UnityEngine.Object.DestroyImmediate(recorded);
            if (IsStill(clone.Id)) clone.Capture[0, b] = moved; else clone.Output[b] = moved;
            clone.LookOut = NewBoneConstraint(head, false, true, true);
            AddSource(clone.LookOut, held, 1f);
            AddSource(clone.LookOut, turned, 0f);
        }
        report.AppendLine($"OCECHO_LOOK {clones.Length} clones, 3 constraints each + 1");
    }

    static VRCAimConstraint Aim(Transform target, Vector3 axis, Vector3 up, Transform upFrom)
    {
        var aim = AddConstraint<VRCAimConstraint>(target, false, true);
        aim.AimAxis = axis;
        aim.UpAxis = up;
        aim.WorldUp = VRCConstraintBase.WorldUpType.ObjectRotationUp;
        aim.WorldUpTransform = upFrom;
        aim.WorldUpVector = Vector3.up;
        aim.RotationAtRest = target.localEulerAngles;
        return aim;
    }

    static void AddHeads(Transform root, EchoClone[] clones, AnimatorController controller, VRCExpressionParameters expression, VRCExpressionsMenu page, string folder)
    {
        if (!Cfg.Heads) return;
        expression.parameters = expression.parameters.Concat(new[] { ExpressionBool(LookMe, !Cfg.LocalOnly), ExpressionBool(LookHere, !Cfg.LocalOnly),
            new VRCExpressionParameters.Parameter { name = LookMenu, valueType = VRCExpressionParameters.ValueType.Int, networkSynced = false, saved = false, defaultValue = 0f } }).ToArray();
        EditorUtility.SetDirty(expression);
        controller.AddParameter(LookMe, AnimatorControllerParameterType.Bool);
        controller.AddParameter(LookHere, AnimatorControllerParameterType.Bool);
        controller.AddParameter(LookMenu, AnimatorControllerParameterType.Int);
        var heads = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
        heads.Parameters = expression;
        foreach (var (label, value) in new[] { ("Look at me", 1), ("Look here", 2) })
            heads.controls.Add(new VRCExpressionsMenu.Control
            {
                name = label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = LookMenu }, value = value
            });
        AssetDatabase.CreateAsset(heads, folder + "/Clones heads.asset");
        page.controls.Add(new VRCExpressionsMenu.Control { name = HeadsPage, type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = heads });

        var choose = AddLayer(controller, "OCEcho Look Menu");
        var choices = new[] { ("Off", false, false), ("Me", true, false), ("Here", false, true) }.Select(c =>
        {
            var state = State(choose, c.Item1, null);
            Drive(state, true, (LookMe, c.Item2), (LookHere, c.Item3));
            return state;
        }).ToArray();
        choose.defaultState = choices[0];
        foreach (var from in choices)
            for (int i = 0; i < choices.Length; i++)
                if (from != choices[i]) TransitionInt(from, choices[i], (LookMenu, AnimatorConditionMode.Equals, i));

        var spot = RigParent(root).Find(LookSpotName).GetComponent<VRCConstraintBase>();
        var place = AddLayer(controller, "OCEcho Look Spot");
        AnimatorState Spot(string name, bool frozen)
        {
            var clip = NewClip("Look_Spot" + name);
            SetConstant(clip, Property(root, spot, nameof(VRCConstraintBase.FreezeToWorld)), frozen ? 1f : 0f, PrimeSeconds);
            return State(place, name, SaveClip(folder, clip));
        }
        var follow = Spot("Follow", false);
        var stay = Spot("Stay", true);
        place.defaultState = follow;
        Transition(follow, stay, false, (LookHere, true));
        Transition(stay, follow, false, (LookHere, false));
        stay.transitions[0].hasExitTime = true;
        stay.transitions[0].exitTime = 1f;

        var look = AddLayer(controller, "OCEcho Look");
        AnimatorState Look(string name, float turned, bool here)
        {
            var clip = NewClip("Look_" + name);
            foreach (var clone in clones)
            {
                SetConstant(clip, Property(root, clone.LookOut, WeightName(0)), 1f - turned, PrimeSeconds);
                SetConstant(clip, Property(root, clone.LookOut, WeightName(1)), turned, PrimeSeconds);
                SetConstant(clip, Property(root, clone.LookAim, WeightName(0)), here ? 0f : 1f, PrimeSeconds);
                SetConstant(clip, Property(root, clone.LookAim, WeightName(1)), here ? 1f : 0f, PrimeSeconds);
            }
            return State(look, name, SaveClip(folder, clip));
        }
        var off = Look("Off", 0f, false);
        var me = Look("Me", 1f, false);
        var there = Look("Here", 1f, true);
        look.defaultState = off;
        void Blend(AnimatorState from, AnimatorState to, params (string, bool)[] conditions)
        {
            Transition(from, to, false, conditions);
            var transitions = from.transitions;
            transitions[transitions.Length - 1].duration = LookBlendSeconds;
        }
        foreach (var from in new[] { off, me, there })
        {
            if (from != there) Blend(from, there, (LookHere, true));
            if (from != me) Blend(from, me, (LookMe, true), (LookHere, false));
            if (from != off) Blend(from, off, (LookMe, false), (LookHere, false));
        }
    }

    const string HeadsPage = "Heads";

    static void ValidateHeads(Transform root, AnimatorController fx, VRCExpressionParameters.Parameter[] parameters)
    {
        if (!Cfg.Heads) return;
        foreach (string name in new[] { LookMe, LookHere })
            if (!parameters.Any(p => p.name == name && p.valueType == VRCExpressionParameters.ValueType.Bool && (p.networkSynced == !Cfg.LocalOnly || Compressed(parameters))))
                throw Failed("missing compiled heads switch " + name);
        if (!RigParent(root).Find(LookSpotName)) throw Failed("the spot the clones look at is missing from the built avatar");
        var layer = fx.layers.FirstOrDefault(l => l.name.EndsWith("OCEcho Look", StringComparison.Ordinal));
        if (layer == null) throw Failed("the layer that turns the clones' heads is missing from the built avatar");
        foreach (var state in AllStates(layer.stateMachine))
        {
            var bindings = ClipsOf(state.motion).SelectMany(AnimationUtility.GetCurveBindings).ToArray();
            if (state.writeDefaultValues || bindings.Length != 4 * Cfg.Ids.Length || bindings.Any(b => !root.Find(b.path) || !root.Find(b.path).GetComponent(b.type)))
                throw Failed($"the layer that turns the clones' heads is not complete in state '{state.name}' ({bindings.Length} curves, write defaults {state.writeDefaultValues})");
        }
    }

    internal const int ReelPoses = 4;
    internal const float ReelPoseSeconds = 2f, ReelTakeSeconds = 0.5f, ReelSnapSeconds = 0.1f;
    internal static float PlaySeconds => Cfg.Kind == EchoKind.Reel ? ReelPoses * Cfg.ReelHold : TakeSeconds;

    internal static (float start, float stop) CaptureWindow(int slot) => Cfg.Kind == EchoKind.Reel
        ? ((slot + 1) * ReelPoseSeconds - ReelTakeSeconds, (slot + 1) * ReelPoseSeconds)
        : ((float)slot / SamplesPerSecond, (float)(slot + 1) / SamplesPerSecond);

    internal static (float[] times, float[] poses) ReelKeys()
    {
        var times = Enumerable.Range(0, ReelPoses).SelectMany(p => new[] { p * Cfg.ReelHold, (p + 1) * Cfg.ReelHold - ReelSnapSeconds }).Append(PlaySeconds).ToArray();
        return (times, times.Select((_, i) => (float)((i + 1) / 2 - (i % 2 == 0 ? 0 : 1))).ToArray());
    }

    static AnimationClip MakeReelPlayClip(Transform root, EchoClone clone, AnimationClip clip)
    {
        var (times, at) = ReelKeys();
        var relay = at.Select(p =>
        {
            var w = new float[ReelPoses];
            w[Mathf.Min(ReelPoses - 1, (int)p)] = 1f;
            return w;
        }).ToArray();
        float[] start = at.Select(p => p >= ReelPoses ? 1f : 0f).ToArray();
        for (int bone = 0; bone < clone.Output.Length; bone++)
        {
            for (int i = 0; i < ReelPoses; i++) SetWeight(root, clip, clone.Relay[0, bone], i, LinearKeys(times, relay.Select(w => w[i]).ToArray()));
            SetWeight(root, clip, clone.Output[bone], 0, LinearKeys(times, start.Select(s => 1f - s).ToArray()));
            SetWeight(root, clip, clone.Output[bone], 1, LinearKeys(times, start));
        }
        return clip;
    }

    static void DrainRecord(Transform root, AnimationClip clip, Transform fill, float length)
    {
        Drain(root, clip, fill, length);
        if (Cfg.Kind != EchoKind.Reel) return;
        var keys = new List<Keyframe>();
        float full = fill.localScale.x, slope = -full / ReelPoseSeconds;
        for (int p = 0; p < ReelPoses; p++)
        {
            keys.Add(new Keyframe(p * ReelPoseSeconds, full, slope, slope));
            keys.Add(new Keyframe((p + 1) * ReelPoseSeconds - (p == ReelPoses - 1 ? 0f : 0.01f), 0f, slope, 0f));
        }
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(PathOf(root, fill), typeof(Transform), "m_LocalScale.x"), new AnimationCurve(keys.ToArray()));
    }

    internal const string BubbleName = "EchoBubble", BubbleShader = "EchoEasy/Bubble";
    const int BubbleWidth = 512, BubbleHeight = 256;

    static void BuildBubbles(Channel[] channels, EchoClone[] clones, string folder)
    {
        if (!Cfg.Bubble) return;
        int b = Array.FindIndex(channels, c => c.Bone == HumanBodyBones.Head);
        if (b < 0) throw Failed("the speech bubble needs the head to be recorded: do not leave out the head bone");
        var shader = Shader.Find(BubbleShader);
        if (!shader) throw Failed("the speech bubble's shader is missing: " + BubbleShader);
        var material = new Material(shader) { name = "Clone bubble", mainTexture = BubbleTexture(folder, Cfg.BubbleLines) };
        AssetDatabase.CreateAsset(material, folder + "/Clone bubble.mat");
        var card = new Mesh { name = "Clone bubble card" };
        float w = 0.24f, h = 0.12f;
        card.vertices = new[] { new Vector3(-w, 0, 0), new Vector3(w, 0, 0), new Vector3(w, 2 * h, 0), new Vector3(-w, 2 * h, 0) };
        card.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        card.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        card.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        AssetDatabase.AddObjectToAsset(card, material);
        foreach (var clone in clones)
        {
            var head = clone.LookOut ? clone.LookOut.transform : IsStill(clone.Id) ? clone.Capture[0, b].transform : clone.Output[b].transform;
            var bubble = Child(head, BubbleName);
            bubble.localScale = Divide(clone.PuppetAnchor.lossyScale, head.lossyScale);
            bubble.gameObject.AddComponent<MeshFilter>().sharedMesh = card;
            clone.Bubble = bubble.gameObject.AddComponent<MeshRenderer>();
            clone.Bubble.sharedMaterial = material;
            clone.Bubble.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            clone.Bubble.receiveShadows = false;
            clone.Bubble.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            clone.Bubble.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            clone.Bubble.enabled = false;
        }
    }

    static void ShowBubble(Transform root, EchoClone clone, AnimationClip clip, bool show, float length)
    {
        if (clone.Bubble) SetConstant(clip, EditorCurveBinding.FloatCurve(PathOf(root, clone.Bubble.transform), typeof(MeshRenderer), "m_Enabled"), show ? 1f : 0f, length);
    }

    static Texture2D BubbleTexture(string folder, string[] lines)
    {
        var pixels = new Color32[BubbleWidth * BubbleHeight * 3];
        for (int row = 0; row < 3; row++)
        {
            var text = BubbleText(lines[row]);
            for (int y = 0; y < BubbleHeight; y++)
            for (int x = 0; x < BubbleWidth; x++)
            {
                var p = new Vector2(x + 0.5f - BubbleWidth / 2f, y + 0.5f - 148f);
                var q = new Vector2(Mathf.Abs(p.x) - (240f - 60f), Mathf.Abs(p.y) - (96f - 60f));
                float box = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - 60f;
                float tail = Mathf.Max(Mathf.Abs(p.x) - (p.y + 140f) * 0.45f, p.y + 60f);
                float edge = Mathf.Min(box, tail);
                float alpha = Mathf.Clamp01(0.5f - edge), inside = Mathf.Clamp01(-8.5f - edge);
                float ink = 1f - inside * (1f - text[y * BubbleWidth + x].r / 255f);
                byte v = (byte)Mathf.RoundToInt(255f * (1f - ink * 0.92f));
                pixels[((2 - row) * BubbleHeight + y) * BubbleWidth + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(255f * alpha));
            }
        }
        var texture = new Texture2D(BubbleWidth, BubbleHeight * 3, TextureFormat.RGBA32, false);
        texture.SetPixels32(pixels);
        texture.Apply();
        string path = folder + "/Clone bubble.png";
        System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.streamingMipmaps = true;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Color32[] BubbleText(string line)
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var target = RenderTexture.GetTemporary(BubbleWidth, BubbleHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var was = RenderTexture.active;
        try
        {
            var words = new GameObject("Text").AddComponent<TextMesh>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(words.gameObject, scene);
            words.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            words.GetComponent<MeshRenderer>().sharedMaterial = words.font.material;
            words.fontSize = 120; words.characterSize = 1f; words.anchor = TextAnchor.MiddleCenter; words.alignment = TextAlignment.Center;
            words.color = Color.white;
            words.text = string.IsNullOrWhiteSpace(line) ? "..." : line.Trim();
            var size = words.GetComponent<MeshRenderer>().bounds.size;
            words.transform.localScale = Vector3.one * Mathf.Min(400f / Mathf.Max(1f, size.x), 130f / Mathf.Max(1f, size.y));
            words.transform.position = new Vector3(0f, 148f - BubbleHeight / 2f, 0f);
            var eye = new GameObject("Eye").AddComponent<Camera>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(eye.gameObject, scene);
            eye.scene = scene;
            eye.orthographic = true; eye.orthographicSize = BubbleHeight / 2f; eye.aspect = BubbleWidth / (float)BubbleHeight;
            eye.transform.position = new Vector3(0f, 0f, -100f); eye.nearClipPlane = 1f; eye.farClipPlane = 200f;
            eye.clearFlags = CameraClearFlags.SolidColor; eye.backgroundColor = Color.black;
            eye.targetTexture = target;
            eye.Render();
            RenderTexture.active = target;
            var read = new Texture2D(BubbleWidth, BubbleHeight, TextureFormat.RGBA32, false, true);
            read.ReadPixels(new Rect(0, 0, BubbleWidth, BubbleHeight), 0, 0);
            read.Apply();
            var pixels = read.GetPixels32();
            UnityEngine.Object.DestroyImmediate(read);
            eye.targetTexture = null;
            return pixels;
        }
        finally
        {
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(target);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    static void ValidateBubble(Transform root, AnimatorController fx, string id)
    {
        if (!Cfg.Bubble) return;
        var card = FindAnchor(root, id).GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == BubbleName);
        if (!card || card.enabled || !card.sharedMaterial || !card.sharedMaterial.shader || card.sharedMaterial.shader.name != BubbleShader) throw Failed("the speech bubble of clone " + id + " is missing from the built avatar");
        string path = PathOf(root, card.transform);
        if (!fx.animationClips.Any(c => AnimationUtility.GetCurveBindings(c).Any(b => b.path == path && b.type == typeof(MeshRenderer) && HoldsValue(AnimationUtility.GetEditorCurve(c, b), 1f))))
            throw Failed("nothing shows the speech bubble of clone " + id);
    }
}
