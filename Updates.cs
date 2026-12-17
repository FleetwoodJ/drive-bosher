using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

// Asks GitHub, once per launch, whether a newer version has been released.
// It only ever reads a version number: nothing is downloaded or installed, and nothing about the PC or its drives is sent.
static class Updates {
    // Where releases are published. It must be readable without signing in, or the check never finds anything.
    public const string Repo = "FleetwoodJ/drive-bosher";
    public const string Page = "https://github.com/" + Repo + "/releases/latest";
    const string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";

    // Calls back with the newer version, on a background thread, or not at all
    public static void Check(Action<string> found) {
        var t = new Thread(() => {
            try { var v = Newer(Fetch(), Text_.Version); if (v != null) found(v); }
            catch { } // offline, blocked, rate limited or anything else: say nothing
        }) { IsBackground = true, Name = "Update check" };
        t.Start();
    }

    static string Fetch() {
        // Windows 7 and 8 builds of .NET 4.8 can still default to TLS 1.0, which GitHub refuses
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var req = (HttpWebRequest)WebRequest.Create(Api);
        req.Method = "GET"; req.Timeout = req.ReadWriteTimeout = 8000;
        req.UserAgent = "DriveBosher/" + Text_.Version; // GitHub refuses requests without one
        req.Accept = "application/vnd.github+json";
        req.AllowAutoRedirect = true; req.MaximumAutomaticRedirections = 3;
        using (var res = (HttpWebResponse)req.GetResponse())
        using (var s = new StreamReader(res.GetResponseStream())) {
            var buf = new char[64 * 1024]; // a release is a few kilobytes; never read an unbounded answer
            int n = s.ReadBlock(buf, 0, buf.Length);
            return new string(buf, 0, n);
        }
    }

    // The released version if it is newer than this one, otherwise null. Only a plain tag like v1.3 counts.
    public static string Newer(string json, string mine) {
        var all = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
        if (all == null) return null;
        object o;
        if (all.TryGetValue("draft", out o) && o is bool && (bool)o) return null;
        if (all.TryGetValue("prerelease", out o) && o is bool && (bool)o) return null;
        var tag = all.TryGetValue("tag_name", out o) ? o as string : null;
        if (tag == null) return null;
        var m = Regex.Match(tag.Trim(), @"^v?(\d{1,4}(\.\d{1,4}){1,3})$");
        if (!m.Success) return null;
        Version theirs, ours;
        if (!Version.TryParse(m.Groups[1].Value, out theirs) || !Version.TryParse(mine, out ours)) return null;
        return Same(theirs) > Same(ours) ? m.Groups[1].Value : null;
    }
    // 1.3 and 1.3.0 are the same release
    static Version Same(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); }
}
