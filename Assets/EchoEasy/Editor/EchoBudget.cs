using System.Collections.Generic;
using System.Linq;

internal enum EchoKind { Loop, Still, Shadow, Reel }
internal enum EchoHands { Cupped, Relaxed, Flat, Fist, Snapshot, PerFinger, EveryJoint }

internal sealed class EchoPlan
{
    public EchoKind Kind;
    public int Clones, Poses, Rate;
    public int StillClones;
    public int BodyChannels;
    public EchoHands Hands;
    public int FingerJoints = 30;
    public int FingerProximals = -1;
    public int DrivenBones = -1;
    public bool Smooth, Swap, ForeignBody;
    public bool Sized;
    public bool Heads;
    public int LiveBones;
    public int Existing;
    public float SeamSeconds;

    public EchoPlan Copy() => (EchoPlan)MemberwiseClone();
}

[System.Serializable]
internal sealed class EchoBudgetLine
{
    public string Part, Formula;
    public int Count;
    public override string ToString() => $"{Part}: {Formula} = {Count:N0}";
}

internal sealed class EchoBudgetResult
{
    public int RecordedChannels, Banks, PerClone, Live, Authored;
    public List<EchoBudgetLine> Lines = new List<EchoBudgetLine>();
    public string Error;
}

internal static class EchoBudget
{
    const string SpotPart = "Spot to look at";
    public const int ConstraintsPerBoneSecondAt8 = 9;
    public const int PosesPerGroup = 15;
    public const int FingersPerHandPair = 10;

    public static int BankCount(int poses)
    {
        int banks = 1;
        for (int start = 0; start + PosesPerGroup < poses; start += PosesPerGroup) banks++;
        return banks;
    }

    static bool FingerPreset(EchoHands h) => h == EchoHands.Cupped || h == EchoHands.Relaxed || h == EchoHands.Flat || h == EchoHands.Fist;

    static EchoHands Effective(EchoPlan p) => p.Kind == EchoKind.Still && p.Hands == EchoHands.Snapshot ? EchoHands.EveryJoint : p.Hands;

    static int ProximalJoints(EchoPlan p) => p.FingerProximals >= 0 ? p.FingerProximals
        : System.Math.Min(FingersPerHandPair, System.Math.Max(0, p.FingerJoints / 3));

    public static int RecordedChannels(EchoPlan p)
    {
        switch (Effective(p))
        {
            case EchoHands.PerFinger: return p.BodyChannels + ProximalJoints(p);
            case EchoHands.EveryJoint: return p.BodyChannels + p.FingerJoints;
            default: return p.BodyChannels;
        }
    }

    public static EchoBudgetResult Compute(EchoPlan p)
    {
        var r = new EchoBudgetResult();
        if (p.Clones < 1) { r.Error = "at least one clone"; return r; }
        if (p.Kind != EchoKind.Still && p.Poses < 1) { r.Error = "a loop needs at least one pose"; return r; }
        if (p.Kind == EchoKind.Loop && p.StillClones > 0)
        {
            if (p.StillClones >= p.Clones) { r.Error = "at least one looping clone"; return r; }
            var loops = p.Copy(); loops.Clones -= p.StillClones; loops.StillClones = 0;
            var still = p.Copy(); still.Kind = EchoKind.Still; still.Clones = p.StillClones; still.StillClones = 0; still.Existing = 0; still.Swap = false; still.Smooth = false;
            r = Compute(loops);
            var frozen = Compute(still);
            if (r.Error != null) return r;
            var once = frozen.Lines.FirstOrDefault(l => l.Part == SpotPart);
            if (once != null) { frozen.Lines.Remove(once); frozen.Authored -= once.Count; }
            foreach (var line in frozen.Lines) { line.Part = "Frozen clones: " + line.Part; r.Lines.Add(line); }
            r.Authored += frozen.Authored;
            return r;
        }
        var hands = Effective(p);
        int ch = r.RecordedChannels = RecordedChannels(p);
        int n = p.Clones;
        string each = n == 1 ? "" : $" x {n} clones";
        if (p.Existing > 0) r.Lines.Add(new EchoBudgetLine { Part = "Your avatar", Formula = "already on the avatar", Count = p.Existing });

        int perClone;
        if (p.Kind == EchoKind.Still)
        {
            r.Banks = 0;
            r.Lines.Add(new EchoBudgetLine { Part = "Pose", Formula = $"{ch} bones held{each}", Count = ch * n });
            r.Lines.Add(new EchoBudgetLine { Part = "Placement", Formula = $"1 anchor{each}", Count = n });
            perClone = ch + 1;
        }
        else
        {
            int banks = r.Banks = BankCount(p.Poses) * (p.Smooth ? 2 : 1);
            r.Lines.Add(new EchoBudgetLine { Part = "Poses", Formula = $"{p.Poses} poses x {ch} bones{each}", Count = p.Poses * ch * n });
            r.Lines.Add(new EchoBudgetLine { Part = "Relay groups", Formula = $"{banks} groups x {ch} bones{each}" + (p.Smooth ? " (smooth curve doubles them)" : ""), Count = banks * ch * n });
            r.Lines.Add(new EchoBudgetLine { Part = "Output", Formula = $"{ch} bones{each}", Count = ch * n });
            r.Lines.Add(new EchoBudgetLine { Part = "Placement", Formula = $"anchor + hips{each}", Count = 2 * n });
            perClone = (p.Poses + banks + 1) * ch + 2;
            if (p.Kind == EchoKind.Shadow) { r.Lines.Add(new EchoBudgetLine { Part = "Beside you", Formula = $"1 helper{each}", Count = n }); perClone++; }
        }

        int snapshot = p.Kind != EchoKind.Still && hands == EchoHands.Snapshot ? p.FingerJoints : 0;
        if (snapshot > 0)
            r.Lines.Add(new EchoBudgetLine { Part = "Hands (snapshot)", Formula = $"{snapshot} finger joints held{each}", Count = snapshot * n });
        int follows = hands == EchoHands.PerFinger ? p.FingerJoints - ProximalJoints(p) : 0;
        if (follows > 0)
            r.Lines.Add(new EchoBudgetLine { Part = "Hands (per finger)", Formula = $"{follows} middle/tip joints x 2 (helper + joint){each}", Count = 2 * follows * n });
        int driven = !p.ForeignBody ? 0 : p.DrivenBones >= 0 ? p.DrivenBones : ch + snapshot + follows;
        if (driven > 0)
            r.Lines.Add(new EchoBudgetLine { Part = "Other body", Formula = $"{driven} body bones follow the recording{each}", Count = driven * n });
        int stillHips = p.Kind == EchoKind.Still && (p.ForeignBody || p.Sized) ? 2 : 0;
        if (stillHips > 0)
            r.Lines.Add(new EchoBudgetLine { Part = p.ForeignBody ? "Other body size" : "Clone size", Formula = $"scaled hips placement{each}", Count = stillHips * n });
        int heads = p.Heads ? 3 : 0;
        if (heads > 0)
        {
            r.Lines.Add(new EchoBudgetLine { Part = "Turning heads", Formula = $"{heads} helpers{each}", Count = heads * n });
            r.Lines.Add(new EchoBudgetLine { Part = SpotPart, Formula = "1, once", Count = 1 });
        }
        perClone += snapshot + 2 * follows + driven + stillHips + heads;
        r.PerClone = perClone;

        r.Live = p.Swap ? p.LiveBones + 1 : 0;
        if (r.Live > 0) r.Lines.Add(new EchoBudgetLine { Part = "Swap places", Formula = $"live body {p.LiveBones} bones + 1, once", Count = r.Live });
        r.Authored = p.Existing + n * perClone + r.Live + (p.Heads ? 1 : 0);
        return r;
    }

    public static string Explain(EchoBudgetResult r) => string.Join("\n", r.Lines.Select(l => l.ToString()))
        + $"\nTotal: {r.Authored:N0}";
}
