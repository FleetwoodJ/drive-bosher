// Drive Bosher: a report on this PC, so a first run that goes wrong can be explained rather than guessed at
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

public class Look {
    public string What = "", Found = ""; public int How; // 0 fine, 1 worth knowing, 2 a problem
    public Look(string what, string found, int how) { What = what; Found = found; How = how; }
}

public static class SelfCheck {
    public static List<Look> Run(string root, string smartctl, bool wingetOk) {
        var list = new List<Look>();
        Add(list, "Windows", delegate {
            var os = Environment.OSVersion;
            bool modern = os.Version.Major >= 10;
            return new[] { os.VersionString + (Environment.Is64BitOperatingSystem ? "  (64-bit)" : "  (32-bit)"), modern ? "0" : "1" };
        });
        Add(list, "Runtime", delegate { return new[] { "CLR " + Environment.Version + (Environment.Is64BitProcess ? ", 64-bit process" : ", 32-bit process"), "0" }; });
        Add(list, "Administrator", delegate {
            bool admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            return new[] { admin ? "Yes" : "No: the app cannot touch drives", admin ? "0" : "2" };
        });
        Add(list, "Display scale", delegate {
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                return new[] { (int)Math.Round(g.DpiX / 96f * 100) + "%  (" + g.DpiX + " dpi)", "0" };
        });
        Add(list, "Drive list (WMI)", delegate {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage"); scope.Connect();
            int n = 0;
            foreach (ManagementObject x in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Number FROM MSFT_Disk")).Get()) { n++; x.Dispose(); }
            return new[] { n + " disk(s) visible to Windows", n == 0 ? "2" : "0" };
        });
        Add(list, "smartmontools", delegate {
            if (smartctl == null) return new[] { "Not installed: erasing works, SMART does not", "1" };
            return new[] { smartctl, "0" };
        });
        Add(list, "Package manager", delegate { return new[] { wingetOk ? "winget found and signed by Microsoft" : "Not usable: install smartmontools by hand", wingetOk ? "0" : "1" }; });
        Add(list, "Saved results", delegate {
            var probe = Path.Combine(root, "write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "ok"); File.Delete(probe);
            return new[] { root, "0" };
        });
        return list;
    }
    static void Add(List<Look> list, string what, Func<string[]> look) {
        try { var r = look(); list.Add(new Look(what, r[0], int.Parse(r[1]))); }
        catch (Exception ex) { list.Add(new Look(what, "Failed: " + ex.Message, 2)); }
    }
    public static string AsText(List<Look> list) {
        var b = new StringBuilder();
        b.AppendLine("Drive Bosher check  ·  " + DateTime.Now.ToString("d MMM yyyy HH:mm"));
        foreach (var l in list) b.AppendLine((l.How == 0 ? "[ ok ] " : l.How == 1 ? "[note] " : "[FAIL] ") + l.What + ": " + l.Found);
        return b.ToString();
    }
}
