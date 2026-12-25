using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal static class EchoEasyText
{
    static GUIContent C(string label, string tip) => new GUIContent(label, tip);

    public static readonly GUIContent GoalLongest = C("Longest loop", "One clone with the longest recording that fits (up to 15 seconds).");
    public static readonly GUIContent GoalMost = C("Most clones", "As many clones as fit, with the loop length you chose.");
    public static readonly GUIContent GoalSmoothest = C("Smoothest", "The most poses per second that fit, for the clones and loop length you chose. Short loops (15 poses or fewer) also get the smooth curve.");
    public static readonly GUIContent GoalStill = C("Still poses (fast)", "Clones that freeze like a photo: your pose and face from the moment you place them. Very cheap, so you can have many.");

    public static readonly GUIContent Kind = C("Clone type", "Loop: the clone replays what you recorded, over and over.\nStill: the clone freezes with the pose and face you had when you placed it, like a photo.\nShadow: a second you that does what you did a few seconds ago.\nPose reel: you strike four poses and the clone goes from one to the next.");
    public static readonly GUIContent Clones = C("How many clones", "Each clone is one recording you can place in the world.");
    public static readonly GUIContent Frozen = C("Of these, frozen", "How many of the clones freeze like a photo instead of replaying your recording, counted from the last one. A frozen clone costs far less, so one dancing clone and a few frozen ones fit where a second dancing one does not.");
    public static readonly GUIContent Rate = C("Poses per second", "How many moments are recorded each second. The clone blends between them. More = smoother motion but shorter loops.");
    public static readonly GUIContent Seconds = C("Loop length (seconds)", "How long each recording is before it starts again.");
    public static readonly GUIContent Blend = C("Loop blend (seconds)", "At the end of the loop the clone eases back into its first pose, so the loop has no jump. 0 = only the normal step from the last pose to the first.");
    public static readonly GUIContent BlendAuto = C("Automatic blend", "Echo picks a blend of about a fifth of the loop.");
    public static readonly GUIContent Smooth = C("Smooth curve", "Rounds off the motion between poses (a curve through the poses instead of straight steps). Costs twice the relay groups, so the loop can be a little shorter. Up to 15 poses the curve also joins the end to the start by itself; a longer loop still uses the loop blend for that.");

    public static readonly GUIContent Hands = C("Hands", "What the clone's fingers do. Fixed shapes cost nothing; recording fingers costs constraints for every pose.");
    public static readonly string[] HandLabels = { "Cupped (free)", "Relaxed (free)", "Flat (free)", "Fist (free)", "Snapshot: hold my hand shape", "Per finger: finger bases move", "Every joint: full finger motion" };
    public static readonly string[] HandTips =
    {
        "A loosely closed hand. Free: no constraints.",
        "A slightly open hand. Free.",
        "Straight fingers. Free.",
        "A closed fist. Free.",
        "The clone keeps the hand shape you had when the recording started. One constraint per finger joint, not per pose.",
        "Each finger's base joint is recorded like a body bone; the middle and tip joints follow it. About a third of 'Every joint'.",
        "Every finger joint is recorded like a body bone. The most expensive choice: 30 more bones for every pose."
    };
    public static readonly GUIContent SkipBones = C("Leave out bones", "Bones the clones do not record (they keep their rest pose). Each bone left out saves constraints for every pose.");
    public static readonly GUIContent Toes = C("Record toes", "Also record the toe bones (2 more bones for every pose). Useful for heels and dancing.");

    public static readonly GUIContent Body = C("Clone body", "Empty = the clones look like you. Or drag another avatar (in the scene or a model file): your recording plays on that body. Its size stays relative to yours (a stand-in twice your height stays twice your height).");

    public static readonly GUIContent CloneSize = C("Clone size", "How big the clones are next to you: 1 = your size, 0.5 = half, 2 = double. They stand on the floor at any size. The body you wear while you swap places keeps your size. Press Update after changing it.");

    public static readonly GUIContent Arrival = C("How clones appear", "What you and everyone else see when a clone shows up after you recorded it. Press Update after changing it.");
    public static readonly string[] ArrivalLabels = { "At once", "Pop up", "Grow from the floor", "Drop in from above" };
    public static readonly GUIContent SlowChange = C("Slow change", "A placed clone changes so slowly that people only notice it later. It starts over when you place the clone again. Someone who looks away for a while can see it a little less far along. Press Update after changing it.");
    public static readonly string[] SlowChangeLabels = { "None", "Grows to 1.5x in 3 minutes", "Turns once in 3 minutes", "Creeps 1 metre in a minute" };

    public static readonly GUIContent ShadowSeconds = C("Seconds behind you", "How far the shadow runs behind. Longer costs more constraints.");
    public static readonly GUIContent ShadowRate = C("Poses per second", "How many moments of you are copied each second. More = smoother.");
    public static readonly GUIContent ShadowSide = C("Beside you (metres)", "The shadow walks this far beside your path, so it does not end up inside you when you stop. A second shadow walks on your other side.");
    public const string ShadowNote = "Switch it on in the game menu and after a few seconds a second you does what you just did, for as long as you leave it on. People who join later see it too. It has no swap, it is always your size, and it runs as long as VRChat plays your avatar for the person looking.";
    public const string ShadowBody = "a shadow needs your own body: clear Clone body, or pick another clone type";

    public static readonly GUIContent HeadsTurn = C("Heads: they look at you, or at a spot", "Adds Settings > Heads to the clones menu. Look at me: every clone's head follows you around. Look here: they all look at the spot where you stand when you press it, also after you walk away. (For someone who joins after that, the spot is where you stand when they join.) When you walk behind a clone its head comes round to the other side. Press Update after changing it.");

    public static readonly GUIContent ReelHold = C("Seconds per pose", "How long the clone holds each pose before it goes to the next one.");
    public const string ReelNote = "Press Place and strike four poses. Each one takes 2 seconds, and the pose you are in when the indicator's bar runs empty is the one that is kept. Stay in it for one more second, so everyone else gets the same pose. The clone then goes through them, over and over. With hands on Snapshot all four poses share the hand shape of the first one; Every joint records the fingers for each pose.";

    public static readonly GUIContent Bubble = C("Speech bubble: people read a line over each clone", "A small bubble over each clone. Everyone reads the line that fits how close they are to it, also strangers, and nobody has to allow anything. Someone who blocks your shaders sees no bubble. Press Update after changing it.");
    public static readonly GUIContent BubbleFar = C("From across the room", "What people more than 4 metres away read. Beyond 15 metres there is no bubble.");
    public static readonly GUIContent BubbleMiddle = C("Closer (under 4 m)", "What people read when they come closer.");
    public static readonly GUIContent BubbleNear = C("Near (under 1.5 m)", "What people read at arm's length.");

    public const string SelfBody = "the clone body is this avatar or inside it. For clones that look like you, leave Clone body empty; for a different avatar, pick one that is not inside yours";

    public const string SpsClones = "clones that carry SPS are limited to 4: use 4 clones or fewer, or turn off Clones carry SPS";

    public static readonly GUIContent EveryOutfit = C("Clones wear every outfit", "The clones get every outfit on your avatar, also the ones that are off now, and follow your toggles: outfits, colors and body shapes. Off: the clones only wear what is on when you add them (fewer meshes on each clone). Press Update after changing it.");

    public static readonly GUIContent StopIfCantWear = C("Stop the upload if a clone can't wear something", "Off: a piece of clothing the clones can't wear (it would stay behind in its rest pose) is left off the clones (and off your body while you swap with one), and the test build says which one. On: the upload stops instead, so you can fix it first.");

    public static readonly GUIContent SpsCarry = C("Clones carry SPS", "Off = the clones are just copies of you, with no plugs or sockets. Saves contacts and lifts the 4-clone SPS limit. Your own SPS is not touched.");
    public static readonly GUIContent SpsStart = C("Clones start with SPS on", "On: a placed clone shows its plug and takes any plug right away, whatever your own toggle says. Off: you turn it on per clone in the game menu.");
    public static readonly GUIContent SpsPieces = C("SPS pieces on the clones", "Each plug and socket you tick is copied onto every clone. Each copy costs contacts (VRChat allows 256 per avatar), so untick what the clones do not need.");

    public static readonly GUIContent Menu = C("Menu folder", "Where the Clones menu goes in your Action Menu. Pick one of your folders, the top page, or type a new folder name.");
    public static readonly GUIContent Swap = C("Can swap", "Swap places with this clone: you show at the clone's spot and the clone keeps looping at yours. One menu button per clone that can swap.");
    public static readonly GUIContent Hide = C("Hide on clones", "Clothes or props the clones should never wear (also makes the upload smaller).");

    public static string MenuPath(string folder) => "Action Menu > " + (string.IsNullOrEmpty(folder) ? "" : folder.Replace("/", " > ") + " > ") + "Clones";
    public static string HowTo(EchoSetup setup, string folder) => "In VRChat: " + string.Format(setup.How, MenuPath(folder));

    public const string MoreTricks = "More tricks";
    public const string TricksIntro = "All off unless you tick them. Hover over a line to read more. Heads costs 3 constraints per clone and 1 more, the rest none. Press Update after a change.";
    public const string TricksShadow = "A shadow is always walking behind you, so it can only turn its head and have a speech bubble.";
    public const string TricksHop = "Hop and Reveal needs two clones or more.";
    public const string TricksSpeed = "Freeze and speed is for looping clones only.";
    public const string TricksSlowHop = "With Hop, Reveal or Pocket the slow change starts over each time a clone comes back.";
    public static readonly GUIContent Pocket = C("Pocket: hide a clone, put it down somewhere else", "Record once, then use the clone anywhere. Pocket hides a clone but keeps its recording, and it comes along with you. Press Pocket again and it stands where you are. Stand still for the first second when you record and when you put it down, so everyone sees it in the same place. While you are swapped with a clone, Pocket waits until you swap back.");

    public static readonly GUIContent Speed = C("Freeze and speed: stop, slow down, play backwards", "Adds a Speed page: Freeze stops every looping clone in the middle of its move, Half speed slows them down, Backwards plays them in reverse. For looping clones only. 2 synced bits.");

    public static readonly GUIContent Vanish = C("Vanish: you are gone for 8 seconds, the clone stays", "Adds a Vanish button: your own body is gone for up to 8 seconds while your clone keeps standing there. Press again to come back sooner. Your name tag and voice stay with you. Someone who can't see the clone keeps seeing you. It needs a clone in view: in the first seconds of Reveal all of them are hidden, and the button goes back. 1 synced bit.");

    public static readonly GUIContent Hop = C("Hop and Reveal: take turns, or appear one by one", "Place two or more clones first. Hop: only one of them shows, and every few seconds it is another one. Reveal: they all hide and then appear one after another. The clones keep their spots. Swap or Vanish ends it. 1 synced bit.");

    public static readonly GUIContent TestCopy = C("Make a test copy", "Puts a copy of your avatar next to it. The copy uploads as a new avatar; your avatar stays exactly as it is. Ctrl+Z takes the copy away.");
    public const string Replaces = "This avatar is on VRChat already: uploading it again replaces that one. To try clones first, make a test copy. It uploads as a new avatar.";
    public static string Copied(string name, bool picked) => "You are now working on the copy, \"" + name + "\". Your avatar was not changed; hide it if it is in the way.\n"
        + "Before you upload, check the avatar picked in the VRChat SDK window: it must be \"" + name + "\"" + (picked ? " (Echo Easy has picked it there)" : "") + ". If your old avatar is picked there, that one is replaced.";

    public static string ResultTitle(EchoEasyReport r) => r.kind == "quick" ? (r.ok ? "Last quick check: fine" : "Last quick check: a problem")
        : r.kind == "make" ? "What stopped it" : r.ok ? "Last test build: passed" : "Last test build: a problem";

    public static readonly GUIContent Make = C("Make my clones", "Does every step for you: measures your avatar, sets what you picked above as well as it fits, adds the clones and runs a test build. Nothing is uploaded. Unity is busy for a while.");
    public const string Steps = "Or one step at a time:";
    public static readonly GUIContent Add = C("Add clones to my avatar", "Builds the clones into your avatar (scene objects and an asset folder under Assets/Echo Easy Clones).");
    public static readonly GUIContent Update = C("Update clones", "Rebuilds the clones with the settings you changed.");
    public static readonly GUIContent Quick = C("Quick check", "Builds a tiny 2-pose copy of your avatar out of sight and measures exactly what your avatar's own build steps (SPS, VRCFury) add. Nothing on your avatar changes. Afterwards the numbers above say 'exact'.");
    public static readonly GUIContent Test = C("Test build", "Runs everything an upload runs, on a copy of your avatar, and reports the real numbers. Nothing is uploaded.");
    public static readonly GUIContent Remove = C("Remove clones", "Takes the clones off your avatar. Your settings stay, so you can add them again.");

    public static readonly GUIContent Reports = C("Open the raw report files (with names and PC paths)", "To report a problem, use Copy for support instead: that text has names and PC paths taken out. These files do not. They can hold your avatar's name, PC paths with your Windows name in them, the settings, the numbers and every error of a button or an upload. Look through one before you send it to anybody.");

    public static readonly GUIContent Support = C("Copy for support", "Makes a short text about this problem that you can post. Names and PC paths it finds are replaced, but one can still slip through: read it before you post it. Nothing is sent.");
    public const string SupportCheck = "Read all of it before you paste it anywhere. The names and PC paths Echo Easy found are replaced, but one can still be left. You can change the text here. Nothing is sent: it only goes where you paste it.";
    public const string NextEcho = "Fix that, press Test build to check, then upload again.";
    public static string NextOther(string tool) => tool == EchoToolNames.Unknown
        ? "Echo Easy did not stop it. Look at the red lines in the Unity Console (Window > General > Console), the last ones first."
        : "The build stopped in a step of " + tool + ", not of Echo Easy. Look there first, then upload again.";
    public const string OnlyWithClones = "Not sure if the clones have to do with it? On a copy of your avatar, press Remove clones and upload that.";
    public static string UploadStopped(string avatar) => "Your last upload stopped" + (string.IsNullOrEmpty(avatar) ? "" : " (" + avatar + ")");

    const string Page = "https://github.com/NexRushVr/echo-easy";
    public static readonly GUIContent GuideLink = C("Guide", "Opens the page with every step in your browser.");
    public static readonly GUIContent ReleasesLink = C("What's new", "Opens the list of versions and what changed in each.");
    public static readonly GUIContent ProblemLink = C("Report a problem", "Opens a new, empty report on GitHub in your browser. Press Copy for support first and paste that text there. What you write there is public. You need a GitHub account.");
    public const string GuideUrl = Page + "#use-it", ReleasesUrl = Page + "/releases";
    public const string ProblemUrl = Page + "/issues/new";

    public static string Rank(int constraints) => "With clones your avatar " + (constraints > 350 ? "is ranked" : "will most likely be ranked") + " Very Poor, so friends may have to press Show Avatar to see it.";

    public static string NotCopied(string[] names) => "Not on the clones: " + string.Join(", ", System.Linq.Enumerable.Take(names, 6)) + (names.Length > 6 ? $" and {names.Length - 6} more" : "")
        + ". Echo copies skinned meshes only; plain mesh props stay on you.";

    public static string TooManyPhysBones(int count, int each) => $"Too many PhysBones for VRChat: {count} of {OCEcho.PhysBoneCap}. Each clone gets a copy of your avatar's {each}, and so does the body you swap into. "
        + "Use fewer clones, turn Swap off, or remove PhysBones your avatar does not need.";
    static string Some(string[] names) => string.Join(", ", System.Linq.Enumerable.Take(names, 6)) + (names.Length > 6 ? $" and {names.Length - 6} more" : "");
    public static string SameName(string[] names) => "Two meshes have the same name in the same place: " + Some(names) + ". The clones show only the first one. Rename one of them, then press Update clones.";
    public static string AddedLater(string[] names) => "Added to your avatar after the clones: " + Some(names) + ". The clones do not wear " + (names.Length == 1 ? "it" : "them") + " yet: press Update clones.";
    public const string SettingsGone = "This avatar has clones, but its Echo Easy settings were reset or replaced, so an upload would leave the clones unfinished. Press Add or Update in Tools > Echo Easy to make them again, or Remove to take them off.";
    public const string InPlayMode = "Leave play mode first: Unity does not keep what is added or removed while it plays.";

    public const string PhoneLeftOut = "This upload is for phones and Quest: it goes without the clones. Friends on PC still see them, as soon as you upload the PC version too.";
    public const string PhoneWindow = "This project is set to Android or iOS. Clones are PC only: uploads for phones and Quest leave them out by themselves. Add and Update still work here and count for the PC version. Make my clones and Quick check need the Windows setting.";
    public const string PhoneQuickCheck = "Quick check measures the PC upload. Switch the project to Windows first (VRChat SDK panel or File > Build Settings), then press it again.";
    public const string PhoneNoParameters = "The clones' parameters were not found, so menu switches can act differently between the PC and the phone version of this avatar. Press Update clones, then upload both versions again.";

    public const string NotInScene = "This is the prefab, not the avatar in your scene. Close the prefab (the arrow at the top left of the Hierarchy) and pick the avatar in your scene.";
    public const string InPrefab = "The clones were saved into this avatar's prefab, so Unity will not let them be changed here. Right-click the top object of the avatar in the Hierarchy, choose Prefab > Unpack Completely, then try again.";

    public const string Exact = "exact (measured by Quick check)";
    public const string Estimated = "estimated: 90+ constraints kept free for your avatar's build steps; press Quick check for exact numbers";

    public static readonly (string term, string meaning)[] Glossary =
    {
        ("Clone", "A copy of your avatar that replays what you recorded, standing where you placed it. Everybody who is there when you place it sees it. People who join later see it once you place it again."),
        ("Pose", "One recorded moment. A clone moves by blending from one pose to the next."),
        ("Poses per second", "How many poses are recorded each second. 8 a second looks smooth for most dancing; 4 is fine for slow moves."),
        ("Loop length", "Poses divided by poses per second. 80 poses at 8 a second = a 10-second loop."),
        ("Loop blend", "The end of the loop eases back into the first pose so the restart has no jump."),
        ("Smooth curve", "Plays the poses along a rounded curve instead of straight steps. Costs twice the relay groups."),
        ("Still clone", "Freezes your pose and face, like a photo. Costs about one constraint per bone, so it is the cheapest clone."),
        ("Constraint", "A VRChat component that moves one bone to follow something. VRChat allows 2,000 per avatar. Echo uses them to record each bone in each pose and to play the poses back. This is the number that limits loop length."),
        ("Recorded bone", "A bone the clones copy from you: hips, spine, chest, neck, head, arms, legs (and fingers or toes if you choose). Every recorded bone costs one constraint per pose."),
        ("Relay group", "VRChat blends at most 16 sources per constraint, so poses are blended in groups of 15. Each group costs one constraint per recorded bone."),
        ("Hands", "Fixed shapes (Cupped, Relaxed, Flat, Fist) are free. Snapshot holds your hand shape from the start of the recording. Per finger and Every joint record finger motion and cost constraints for every pose."),
        ("Clone body / stand-in", "Another avatar that plays your recording. Echo measures both bodies and keeps the stand-in's size relative to yours, so a bigger stand-in stays bigger."),
        ("Contacts", "SPS plugs and sockets are made of contacts. VRChat allows 256 per avatar, and every SPS piece copied onto a clone adds some."),
        ("PhysBones", "Hair, tail and clothing physics. Each clone copies yours. VRChat allows 256."),
        ("Swap", "You and a clone trade places: you appear where the clone was and the clone keeps looping where you stood."),
        ("Build steps", "When you upload, tools like VRCFury and SPS add a few more constraints and contacts. Until a Quick check measures them, Echo keeps 90 constraints free for them."),
        ("Estimated / exact", "Estimated numbers include that reserve. After a Quick check they are exact for your current choices (pose count and loop length can still change)."),
        ("Synced bits", "Each clone uses a few synced parameter bits so others see the same clones you do. VRChat allows 256."),
    };
}

internal static class EchoResultText
{
    const string Tag = "[OCEcho] FAILED: ";

    internal static List<string> Own(EchoEasyReport r)
    {
        string Plain(string error) { int at = error.IndexOf(Tag, StringComparison.Ordinal); return at < 0 ? error : error.Substring(at + Tag.Length); }
        bool FromOther(string error) => r.others.Any(o => o.EndsWith(": " + error, StringComparison.Ordinal));
        var own = r.errors.Where(e => EchoUploadLog.IsError(e) && !FromOther(e)).Select(Plain).Distinct().ToList();
        if (own.Count > 0 || r.ok) return own;
        string tool = r.stoppedBy.Length > 0 ? r.stoppedBy : EchoToolNames.Unknown;
        string last = r.others.LastOrDefault(o => r.reason.Length > 0 ? o.EndsWith(": " + r.reason, StringComparison.Ordinal) : o.StartsWith(tool + ": ", StringComparison.Ordinal));
        return new List<string> { last ?? (r.reason.Length > 0 ? r.reason : EchoUploadLog.NoError) };
    }

    internal static List<string> OthersToShow(EchoEasyReport r)
    {
        var own = r.ok ? new List<string>() : Own(r);
        return r.others.Where(o => !own.Contains(o)).Take(20).ToList();
    }

    internal static string OthersTitle(EchoEasyReport r, int count) =>
        (count == 1 ? "1 message" : count + " messages") + " from other tools" + (r.ok ? " (the test still passed)" : " during this build");

    internal static string Done(EchoEasyReport r, EchoEasySettings.Choices built) =>
        r.lines.Any(l => l.StartsWith(OCEcho.PhoneTag, StringComparison.Ordinal)) ? EchoEasyText.PhoneLeftOut : built == null ? null : Passed(built, r.avatar);

    internal static string Passed(EchoEasySettings.Choices c, string avatar = null)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        bool still = c.kind == EchoEasySettings.CloneKind.Still;
        string seconds = (c.poses / (float)Math.Max(1, c.posesPerSecond)).ToString("0.#", inv);
        bool shadow = c.kind == EchoEasySettings.CloneKind.Shadow, reel = c.kind == EchoEasySettings.CloneKind.Reel;
        int frozen = EchoEasySettings.StillAmong(c.kind, c.clones, c.stillClones), moving = c.clones - frozen;
        string what = moving + (still ? " still clone" : shadow ? " shadow" : reel ? " pose reel" : " looping clone") + (moving == 1 ? "" : "s")
            + (still || reel ? "" : shadow ? ", " + OCEcho.ShadowDelay(c.poses, Math.Max(1, c.posesPerSecond)).ToString("0.#", inv) + " seconds behind you" : " of " + seconds + " seconds")
            + (frozen == 0 ? "" : " and " + frozen + " frozen one" + (frozen == 1 ? "" : "s"))
            + (shadow || Math.Abs(c.cloneSize - 1f) < 0.001f ? "" : ", " + c.cloneSize.ToString("0.##", inv) + " times your size");
        int swap = shadow ? -1 : c.swap.FindIndex(x => x);
        string button = shadow ? "Shadow 01" : "Place 01";
        return "Your avatar has " + what + ".\n"
            + "In VRChat: " + EchoEasyText.MenuPath(c.menuFolder) + " > " + button + ". "
            + (still ? "When the countdown ends, the clone keeps the pose you are in." : shadow ? "After a few seconds a second you walks beside your path."
                : reel ? "After the countdown, strike four poses of 2 seconds each; the clone then goes through them." : "After the countdown, move for " + seconds + " seconds; the clone then repeats it.")
            + " Turn " + button + " off to remove it."
            + (swap < 0 ? "" : " Swap " + (swap + 1).ToString("00", inv) + " trades places with that clone; press it again to go back.") + "\n"
            + "Next: save the scene. In the VRChat SDK window, check that " + (string.IsNullOrEmpty(avatar) ? "this avatar" : "\"" + avatar + "\"") + " is the avatar picked there, then upload as usual (Build and Publish).";
    }
}
