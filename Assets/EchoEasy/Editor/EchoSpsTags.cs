using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using VRC.SDK3.Dynamics.Contact.Components;

internal static class EchoSpsTags
{
    const string Sfx = "_SelfNotOnHips";
    static bool Spsy(string t) => t.StartsWith("TPS_", StringComparison.Ordinal) || t.StartsWith("SPSLL_", StringComparison.Ordinal) || t.StartsWith("SPS_", StringComparison.Ordinal);
    static bool Suffixed(string t) => t.EndsWith(Sfx, StringComparison.Ordinal);
    static string Bare(string t) => Suffixed(t) ? t.Substring(0, t.Length - Sfx.Length) : t;

    public static string Apply(GameObject avatar, Func<Transform, bool> isCopy)
    {
        var root = avatar.transform;
        int ws = 0, wr = 0, cs = 0;
        foreach (var s in avatar.GetComponentsInChildren<VRCContactSender>(true))
        {
            var tags = s.collisionTags ?? new List<string>();
            List<string> want;
            if (isCopy(s.transform))
                want = tags.SelectMany(t => Spsy(t) ? new[] { Bare(t), Bare(t) + Sfx } : new[] { t }).Distinct().ToList();
            else if (Has(s.transform, root, "BakedSpsPlug"))
                want = tags.Where(t => !(Spsy(t) && Suffixed(t))).Concat(tags.Where(t => Spsy(t) && Suffixed(t)).Select(Bare)).Distinct().ToList();
            else continue;
            if (want.SequenceEqual(tags)) continue;
            s.collisionTags = want;
            if (isCopy(s.transform)) cs++; else ws++;
        }
        foreach (var r in avatar.GetComponentsInChildren<VRCContactReceiver>(true))
        {
            if (isCopy(r.transform) || !Has(r.transform, root, "BakedSpsPlug") || !r.allowSelf || r.allowOthers) continue;
            var tags = r.collisionTags ?? new List<string>();
            var want = tags.Select(t => Spsy(t) && !Suffixed(t) ? t + Sfx : t).Distinct().ToList();
            if (want.SequenceEqual(tags)) continue;
            r.collisionTags = want; wr++;
        }
        return $"hip avoidance: wearer plug senders fixed {ws}, wearer plug Self receivers fixed {wr}, copy senders given bare+suffixed tags {cs}";
    }

    public static string Dump(GameObject avatar, Func<Transform, bool> isCopy)
    {
        var root = avatar.transform;
        var sb = new StringBuilder("side\tkind\tpath\ttags\tallowSelf\tallowOthers\tlocalOnly\tparameter\n");
        foreach (var r in avatar.GetComponentsInChildren<VRCContactReceiver>(true))
            sb.AppendLine(string.Join("\t", isCopy(r.transform) ? "copy" : "wearer", "receiver", PathOf(r.transform, root), string.Join(",", r.collisionTags ?? new List<string>()),
                r.allowSelf, r.allowOthers, r.localOnly, r.parameter));
        foreach (var s in avatar.GetComponentsInChildren<VRCContactSender>(true))
            sb.AppendLine(string.Join("\t", isCopy(s.transform) ? "copy" : "wearer", "sender", PathOf(s.transform, root), string.Join(",", s.collisionTags ?? new List<string>()), "", "", "", ""));
        return sb.ToString();
    }

    static bool Has(Transform t, Transform root, string name)
    {
        for (var x = t; x != null && x != root; x = x.parent) if (x.name == name) return true;
        return false;
    }
    static string PathOf(Transform t, Transform root)
    {
        var parts = new List<string>();
        for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
        parts.Reverse(); return string.Join("/", parts);
    }
}
