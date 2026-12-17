// Drive Bosher: a report on this PC, so a first run that goes wrong can be explained rather than guessed at
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

public class Look {
    public string What = "", Found = ""; public int How; // 0 fine, 1 worth knowing, 2 a problem
    public Look(string what, string found, int how) { What = what; Found = found; How = how; }
}

public static class SelfCheck {
    public static List<Look> Run(string root, string smartctl) {
        var list = new List<Look>();
        Add(list, "Windows", delegate {
            int major, build; var name = Windows(out major, out build);
            return new[] { name + (Environment.Is64BitOperatingSystem ? "  (64-bit)" : "  (32-bit)"), major >= 10 ? "0" : "1" };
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
        Add(list, "Saved results", delegate {
            var probe = Path.Combine(root, "write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "ok"); File.Delete(probe);
            return new[] { root, "0" };
        });
        return list;
    }
    // Environment.OSVersion says 6.2 (Windows 8) on Windows 10 and 11 unless the exe carries a
    // compatibility manifest, which mcs cannot embed. RtlGetVersion always tells the truth.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OsInfo {
        public int Size, Major, Minor, Build, Platform;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Service;
        public short ServiceMajor, ServiceMinor, Suite; public byte Product, Reserved;
    }
    [DllImport("ntdll.dll")] static extern int RtlGetVersion(ref OsInfo info);
    public static string Windows(out int major, out int build) {
        try {
            var v = new OsInfo { Size = Marshal.SizeOf(typeof(OsInfo)) };
            if (RtlGetVersion(ref v) == 0) { major = v.Major; build = v.Build; return Name(v.Major, v.Minor, v.Build, v.Product); }
        } catch (Exception) { }
        var os = Environment.OSVersion; major = os.Version.Major; build = os.Version.Build;
        return os.VersionString;
    }
    // Product 1 is a desktop edition; anything else is a server
    public static string Name(int major, int minor, int build, int product) {
        string name = product != 1 ? "Windows Server"
            : major >= 10 ? (build >= 22000 ? "Windows 11" : "Windows 10")
            : major == 6 && minor == 3 ? "Windows 8.1" : major == 6 && minor == 2 ? "Windows 8" : major == 6 && minor == 1 ? "Windows 7" : "Windows";
        return name + ", version " + major + "." + minor + ", build " + build;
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
