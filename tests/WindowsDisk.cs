// Runs only on a GitHub Actions Windows machine, against a small virtual disk (VHD) that the workflow
// creates and attaches for it. It drives the app's real disk code on real Windows: the drive list,
// diskpart, the erase passes and the read-back, with real kernel32 underneath instead of the Linux shim.
// It refuses to touch any disk that is not a file-backed virtual disk of the size it was told.
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

static class WindowsDisk {
    static int failed, total;
    static void Check(bool ok, string what) { total++; if (!ok) failed++; Console.WriteLine((ok ? "  pass  " : "  FAIL  ") + what); }
    static bool Throws<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } }

    static int disk; static long size;

    static int Main(string[] args) {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" || args.Length != 2) {
            Console.WriteLine("This writes to a disk. It only runs on a GitHub Actions machine, against the VHD the workflow made.");
            return 2;
        }
        disk = int.Parse(args[0]); size = long.Parse(args[1]);
        Guard();

        Console.WriteLine("Check this PC");
        var root = Path.Combine(Path.GetTempPath(), "DriveBosher");
        Directory.CreateDirectory(root);
        foreach (var look in SelfCheck.Run(root, null)) {
            Console.WriteLine("        " + look.What + ": " + look.Found);
            if (look.How == 2) Check(false, look.What + " is reported as a problem");
        }
        Check(true, "the self-check runs to the end on real Windows");
        var win = SelfCheck.Run(root, null).Find(l => l.What == "Windows");
        Check(win != null && win.How == 0 && win.Found.Contains(", version 10.0, build "), "Check this PC gives the real Windows version, not 6.2");

        Console.WriteLine("Drive list");
        var query = typeof(MainForm).GetMethod("Query", BindingFlags.Static | BindingFlags.NonPublic);
        Func<System.Collections.Generic.List<Disk>> list = () => (System.Collections.Generic.List<Disk>)Invoke(query);
        var all = list();
        foreach (var d in all)
            Console.WriteLine("        disk " + d.Number + ": " + d.Model + ", serial " + Text_.Mask(d.Serial) + ", " + Text_.Big(d.Size)
                + ", bus " + d.Bus + ", " + d.Partitions + " partition(s), letters " + (d.Letters == "" ? "none" : d.Letters.Trim()) + ", " + (d.Why == "" ? "free" : "locked: " + d.Why));
        var windows = all.Find(d => d.Letters.Contains(Environment.SystemDirectory.Substring(0, 1).ToUpper() + ":"));
        Check(windows != null && windows.Why != "", "the disk Windows runs from is locked");
        var vhd = all.Find(d => d.Number == disk);
        Check(vhd != null && vhd.Size == size && vhd.Partitions > 0 && vhd.Letters != "", "the test disk is listed with its partition and drive letter");

        Console.WriteLine("Read-back finds data, and a wrong size is refused");
        Check(Throws<DataFound>(() => Pass(Raw.Verify)), "a formatted disk with a file on it is caught as data found");
        Guard();
        Check(Throws<Exception>(() => Raw.Pass(disk, size + (2L << 30), Raw.Zeros, () => false, (a, b) => { })), "a size that does not match the disk is refused");
        Check(Throws<DataFound>(() => Pass(Raw.Verify)), "and nothing was written");

        Console.WriteLine("Removing partitions with diskpart, as an erase does");
        Guard();
        var diskpart = typeof(MainForm).GetMethod("DiskPart", BindingFlags.Static | BindingFlags.NonPublic);
        var said = (string)Invoke(diskpart, new object[] { new[] { "select disk " + disk, "attributes disk clear readonly", "clean", "exit" } });
        System.Threading.Thread.Sleep(3000);
        var after = list().Find(d => d.Number == disk);
        Check(after != null && after.Partitions == 0, "diskpart clean leaves no partitions");
        if (after == null || after.Partitions != 0) Console.WriteLine(said);
        Check(Throws<DataFound>(() => Pass(Raw.Verify)), "removing partitions alone leaves the data there to be found");

        Console.WriteLine("Clear: write zeros, then read back");
        Guard();
        Check(Throws<OperationCanceledException>(() => Raw.Pass(disk, size, Raw.Zeros, () => true, (a, b) => { })), "Stop cancels the pass");
        long last = 0;
        Check(Raw.Pass(disk, size, Raw.Zeros, () => false, (done, all_) => last = done) == size && last == size, "the zeros pass covers the whole disk");
        Check(Read().All(x => x == 0), "read separately, every byte of the disk is zero");
        Check(Pass(Raw.Verify) == size, "the read-back passes and covers the whole disk");

        Console.WriteLine("A single stray byte is caught");
        foreach (var at in new[] { 0L, size / 2 + 12345, size - 1 }) {
            Poke(at, 0x5A);
            Check(Throws<DataFound>(() => Pass(Raw.Verify)), "a stray byte at " + at + " is caught");
            Poke(at, 0);
        }
        Check(Pass(Raw.Verify) == size, "and once it is gone the disk reads back clean");

        Console.WriteLine("Three-pass: random, random, zeros, then read back");
        Guard();
        Pass(Raw.Random);
        var messy = Read();
        Check(messy.Count(x => x != 0) > messy.Length / 3, "a random pass really does write random data");
        Check(Throws<DataFound>(() => Pass(Raw.Verify)), "random data does not pass the read-back");
        Pass(Raw.Random); Pass(Raw.Zeros);
        Check(Pass(Raw.Verify) == size && Read().All(x => x == 0), "the last pass leaves the disk zeroed");

        Console.WriteLine((total - failed) + " of " + total + " passed");
        return failed == 0 ? 0 : 1;
    }

    static long Pass(int mode) { Guard(); return Raw.Pass(disk, size, mode, () => false, (a, b) => { }); }

    static object Invoke(MethodInfo m, object[] args = null) {
        try { return m.Invoke(null, args); } catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    // Before every write: the disk must still be the workflow's VHD, and nothing else
    static void Guard() {
        var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage"); scope.Connect();
        foreach (ManagementObject d in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_Disk WHERE Number = " + disk)).Get()) {
            bool virtualDisk = Convert.ToInt32(d["BusType"]) == 15; // File Backed Virtual
            bool small = Convert.ToInt64(d["Size"]) == size && size < (1L << 30);
            bool spare = !(bool)d["IsSystem"] && !(bool)d["IsBoot"];
            if (virtualDisk && small && spare) return;
            throw new Exception("Disk " + disk + " is not the test VHD (bus " + d["BusType"] + ", size " + d["Size"] + "). Stopping before anything is written.");
        }
        throw new Exception("Disk " + disk + " is not there. Stopping.");
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    static FileStream Open(bool write) {
        Guard();
        // Write-through, so a byte poked here is on the disk before Raw reads it back
        var h = CreateFile(@"\\.\PhysicalDrive" + disk, write ? 0xC0000000u : 0x80000000u, 3, IntPtr.Zero, 3, 0x80000000u, IntPtr.Zero);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new FileStream(h, write ? FileAccess.ReadWrite : FileAccess.Read, 4096);
    }
    // The whole disk, read without going through Raw, so Raw's own read-back is not marking its own work
    static byte[] Read() {
        var all = new byte[size];
        using (var f = Open(false)) for (int at = 0; at < size; ) { int n = f.Read(all, at, (int)Math.Min(1 << 20, size - at)); if (n <= 0) throw new IOException("Short read at " + at); at += n; }
        return all;
    }
    // Sets one byte, rewriting the whole sector around it
    static void Poke(long at, byte value) {
        const int sector = 4096;
        long start = at / sector * sector; var block = new byte[sector];
        using (var f = Open(true)) {
            f.Position = start; f.Read(block, 0, sector);
            block[at - start] = value;
            f.Position = start; f.Write(block, 0, sector); f.Flush(true);
        }
    }
}
