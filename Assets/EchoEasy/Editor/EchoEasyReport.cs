using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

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
