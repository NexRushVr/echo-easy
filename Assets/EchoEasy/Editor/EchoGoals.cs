using System.Linq;

internal sealed class EchoLimits
{
    public int ConstraintCap = 2000, ContactCap = 256, PhysBoneCap = 256, Buttons = 8, SpsClones = 4;
    public int BuildConstraints, BuildConstraintsPerClone, BuildMinimum;
    public int ContactsBase, ContactsPerClone, PhysBonesBase, PhysBonesPerClone;
    public bool Sps;
    public bool[] Swap = new bool[0];
    public float MaxSeconds = 15f;
    public int MaxBanks = 15;
}

internal sealed class EchoGoalResult
{
    public bool Ok;
    public EchoPlan Plan;
    public bool[] Swap;
    public string Why;
}

internal static class EchoGoals
{
    public const string Longest = "longest", Most = "most", Smoothest = "smoothest", Still = "still";
    public static readonly int[] Rates = { 2, 3, 4, 6, 8, 10, 12 };
    public const int MaxClones = 7;
    public const int SmoothMaxPoses = 15;
    public const int SmoothLimit = 105;

    public static bool[] SwapFor(EchoLimits l, int clones) => Enumerable.Range(0, clones)
        .Select(i => i < l.Swap.Length ? l.Swap[i] : l.Swap.Length > 0 && l.Swap[l.Swap.Length - 1]).ToArray();

    public static string Blocker(EchoPlan p, EchoLimits l)
    {
        if (p.Clones < 1) return "at least one clone";
        if (p.Kind == EchoKind.Loop)
        {
            if (p.Poses / (float)p.Rate > l.MaxSeconds + 0.0001f) return $"loops are {l.MaxSeconds:0} seconds at most";
            if (EchoBudget.BankCount(p.Poses) > l.MaxBanks) return $"a loop has {l.MaxBanks} relay groups at most";
            if (p.Smooth && p.Poses > SmoothLimit) return $"the smooth curve fits {SmoothLimit} poses at most";
        }
        var swap = SwapFor(l, p.Clones);
        int swaps = swap.Count(x => x);
        int buttons = p.Clones + swaps + 1;
        if (buttons > l.Buttons)
            return $"{p.Clones} clones + {swaps} swap buttons + Settings = {buttons} buttons; the game menu page holds {l.Buttons}";
        if (l.Sps && p.Clones > l.SpsClones) return $"clones that carry SPS are limited to {l.SpsClones}";
        var q = p.Copy();
        q.Swap = swaps > 0;
        var budget = EchoBudget.Compute(q);
        if (budget.Error != null) return budget.Error;
        int puppets = p.Clones + (q.Swap ? 1 : 0);
        int constraints = budget.Authored + System.Math.Max(l.BuildMinimum, l.BuildConstraints + l.BuildConstraintsPerClone * (l.Sps ? puppets : 0));
        if (constraints > l.ConstraintCap) return $"{constraints:N0} constraints; VRChat allows {l.ConstraintCap:N0}";
        int contacts = l.ContactsBase + l.ContactsPerClone * puppets;
        if (contacts > l.ContactCap) return $"{contacts} contacts; VRChat allows {l.ContactCap}";
        int physBones = l.PhysBonesBase + l.PhysBonesPerClone * puppets;
        if (physBones > l.PhysBoneCap) return $"{physBones} PhysBones; VRChat allows {l.PhysBoneCap}";
        return null;
    }

    public static EchoGoalResult Solve(string goal, EchoPlan start, EchoLimits limits)
    {
        switch (goal)
        {
            case Longest: return SolveLongest(start, limits);
            case Most: return SolveMost(start, limits, start.Kind);
            case Still: return SolveMost(start, limits, EchoKind.Still);
            case Smoothest: return SolveSmoothest(start, limits);
            default: return Fail(start, limits, "unknown goal " + goal);
        }
    }

    static EchoGoalResult Fail(EchoPlan start, EchoLimits l, string why) =>
        new EchoGoalResult { Ok = false, Plan = start.Copy(), Swap = SwapFor(l, start.Clones), Why = "Nothing fits: " + why };

    static EchoGoalResult Done(EchoPlan p, EchoLimits l, string why)
    {
        var swap = SwapFor(l, p.Clones);
        p.Swap = swap.Any(x => x);
        return new EchoGoalResult { Ok = true, Plan = p, Swap = swap, Why = why };
    }

    static EchoGoalResult SolveLongest(EchoPlan start, EchoLimits l)
    {
        var p = start.Copy();
        p.Kind = EchoKind.Loop; p.Clones = 1; p.StillClones = 0; p.Smooth = false;
        int max = (int)(l.MaxSeconds * p.Rate + 0.0001f);
        for (int poses = max; poses >= 2; poses--)
        {
            p.Poses = poses;
            if (Blocker(p, l) != null) continue;
            if (poses == max) return Done(p, l, $"the longest loop Echo makes: {l.MaxSeconds:0} seconds at {p.Rate} poses a second");
            var next = p.Copy(); next.Poses = poses + 1;
            return Done(p, l, $"{poses / (float)p.Rate:0.#} seconds at {p.Rate} poses a second; one pose more would be {Blocker(next, l)}");
        }
        p.Poses = 2;
        return Fail(start, l, Blocker(p, l));
    }

    static EchoGoalResult SolveMost(EchoPlan start, EchoLimits l, EchoKind kind)
    {
        var p = start.Copy();
        p.Kind = kind;
        string stop = null;
        int best = 0;
        for (int clones = 1; clones <= MaxClones; clones++)
        {
            p.Clones = clones;
            p.StillClones = kind == EchoKind.Still ? 0 : System.Math.Min(start.StillClones, clones - 1);
            stop = Blocker(p, l);
            if (stop != null) break;
            best = clones;
        }
        if (best == 0) { p.Clones = 1; return Fail(start, l, Blocker(p, l)); }
        p.Clones = best;
        p.StillClones = kind == EchoKind.Still ? 0 : System.Math.Min(start.StillClones, best - 1);
        return Done(p, l, best == MaxClones ? $"{MaxClones} clones is Echo's maximum" : $"{best} clone{(best == 1 ? "" : "s")}; one more: {stop}");
    }

    static EchoGoalResult SolveSmoothest(EchoPlan start, EchoLimits l)
    {
        float seconds = start.Poses / (float)System.Math.Max(1, start.Rate);
        string stop = null;
        foreach (int rate in Rates.OrderByDescending(r => r))
        {
            var p = start.Copy();
            p.Kind = EchoKind.Loop; p.Rate = rate;
            p.Poses = System.Math.Max(2, (int)System.Math.Round(seconds * rate));
            p.Smooth = p.Poses <= SmoothMaxPoses;
            string blocked = Blocker(p, l);
            if (blocked != null && p.Smooth) { p.Smooth = false; blocked = Blocker(p, l); }
            if (blocked == null)
                return Done(p, l, rate == Rates.Max()
                    ? $"the smoothest rate, {rate} poses a second" + (p.Smooth ? ", with the smooth curve" : "")
                    : $"{rate} poses a second; faster would be {stop}");
            stop = stop ?? blocked;
        }
        return Fail(start, l, stop);
    }
}

internal sealed class EchoSetup
{
    public string Key, Label, Tip, How;
    public EchoKind Kind;
    public string Goal;
    public float Size = 1f;
    public bool Swap;

    public static readonly EchoSetup[] All =
    {
        new EchoSetup { Key = "decoy", Label = "Decoy", Kind = EchoKind.Still, Swap = true,
            Tip = "One still clone you can swap places with.",
            How = "{0} > Place 01 leaves a still you behind. Walk away, then press Swap 01: people see you standing there, and the still one where you really are." },
        new EchoSetup { Key = "group", Label = "Group photo", Kind = EchoKind.Still, Goal = EchoGoals.Still,
            Tip = "As many still clones as fit, each with its own pose and face.",
            How = "{0} > Place 01, take a pose, wait for the countdown. Move over and do the same with the next ones." },
        new EchoSetup { Key = "crowd", Label = "Tiny crowd", Kind = EchoKind.Still, Goal = EchoGoals.Still, Size = 0.3f,
            Tip = "As many small still clones as fit, about knee high.",
            How = "{0} > Place 01, 02 and so on. They stand on the floor where you stood." },
        new EchoSetup { Key = "giant", Label = "Giant me", Kind = EchoKind.Loop, Goal = EchoGoals.Longest, Size = 3f,
            Tip = "One looping clone, three times your size.",
            How = "{0} > Place 01, then move until the recording ends. It needs a high ceiling." },
        new EchoSetup { Key = "dance", Label = "Dance loop", Kind = EchoKind.Loop, Goal = EchoGoals.Longest,
            Tip = "One clone your size with the longest recording that fits.",
            How = "{0} > Place 01, wait for the countdown, then dance until the recording ends. The clone starts over by itself." },
    };

    public static EchoSetup Find(string key) => All.FirstOrDefault(s => s.Key == key);
}
