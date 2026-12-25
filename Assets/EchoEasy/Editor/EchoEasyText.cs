using UnityEngine;

internal static class EchoEasyText
{
    static GUIContent C(string label, string tip) => new GUIContent(label, tip);

    public static readonly GUIContent GoalLongest = C("Longest loop", "One clone with the longest recording that fits (up to 15 seconds).");
    public static readonly GUIContent GoalMost = C("Most clones", "As many clones as fit, with the loop length you chose.");
    public static readonly GUIContent GoalSmoothest = C("Smoothest", "The most poses per second that fit, for the clones and loop length you chose. Short loops (15 poses or fewer) also get the smooth curve.");
    public static readonly GUIContent GoalStill = C("Still poses (fast)", "Clones that freeze like a photo: your pose and face from the moment you place them. Very cheap, so you can have many.");

    public static readonly GUIContent Kind = C("Clone type", "Loop: the clone replays what you recorded, over and over.\nStill: the clone freezes with the pose and face you had when you placed it, like a photo.");
    public static readonly GUIContent Clones = C("How many clones", "Each clone is one recording you can place in the world.");
    public static readonly GUIContent Rate = C("Poses per second", "How many moments are recorded each second. The clone blends between them. More = smoother motion but shorter loops.");
    public static readonly GUIContent Seconds = C("Loop length (seconds)", "How long each recording is before it starts again.");
    public static readonly GUIContent Blend = C("Loop blend (seconds)", "At the end of the loop the clone eases back into its first pose, so the loop has no jump. 0 = only the normal step from the last pose to the first.");
    public static readonly GUIContent BlendAuto = C("Automatic blend", "Echo picks a blend of about a fifth of the loop.");
    public static readonly GUIContent Smooth = C("Smooth curve", "Rounds off the motion between poses (a curve through the poses instead of straight steps). Doubles the relay groups, so it is only offered for loops of 15 poses or fewer. The loop blend has no effect with it: the curve already joins the end to the start.");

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

    public static readonly GUIContent Add = C("Add clones to my avatar", "Builds the clones into your avatar (scene objects and an asset folder under Assets/Echo Easy Clones).");
    public static readonly GUIContent Update = C("Update clones", "Rebuilds the clones with the settings you changed.");
    public static readonly GUIContent Quick = C("Quick check", "Builds a tiny 2-pose copy of your avatar out of sight and measures exactly what your avatar's own build steps (SPS, VRCFury) add. Nothing on your avatar changes. Afterwards the numbers above say 'exact'.");
    public static readonly GUIContent Test = C("Test build", "Runs everything an upload runs, on a copy of your avatar, and reports the real numbers. Nothing is uploaded.");
    public static readonly GUIContent Remove = C("Remove clones", "Takes the clones off your avatar. Your settings stay, so you can add them again.");

    public static readonly GUIContent Reports = C("Something wrong? Open the report folder", "Echo writes a small report for every button you press. Send the folder's files along when you report a problem. They hold your avatar's name, the settings, the numbers and any error.");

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
    public const string PhoneWindow = "This project is set to Android or iOS. Clones are PC only: uploads for phones and Quest leave them out by themselves. Add and Update still work here and count for the PC version.";
    public const string PhoneQuickCheck = "Quick check measures the PC upload. Switch the project to Windows first (VRChat SDK panel or File > Build Settings), then press it again.";
    public const string PhoneNoParameters = "The clones' parameters were not found, so menu switches can act differently between the PC and the phone version of this avatar. Press Update clones, then upload both versions again.";

    public const string NotInScene = "This is the prefab, not the avatar in your scene. Close the prefab (the arrow at the top left of the Hierarchy) and pick the avatar in your scene.";
    public const string InPrefab = "The clones were saved into this avatar's prefab, so Unity will not let them be changed here. Right-click the top object of the avatar in the Hierarchy, choose Prefab > Unpack Completely, then try again.";

    public const string Exact = "exact (measured by Quick check)";
    public const string Estimated = "estimated: 90+ constraints kept free for your avatar's build steps; press Quick check for exact numbers";

    public static readonly (string term, string meaning)[] Glossary =
    {
        ("Clone", "A copy of your avatar that replays what you recorded, standing where you placed it. Everyone in the instance sees it."),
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
