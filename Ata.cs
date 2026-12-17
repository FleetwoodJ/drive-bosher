// Drive Bosher: ATA SANITIZE, so the drive erases itself from its own firmware
// NEVER TESTED ON REAL HARDWARE. Every call checks support first and gives up cleanly.
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public static class Ata {
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int ret, IntPtr ov);

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr a, UIntPtr size, uint type);

    const uint PassThroughDirect = 0x0004D030;
    const ushort DrdyRequired = 0x01, DataIn = 0x02, Bits48 = 0x08;
    public const byte SanitizeCommand = 0xB4;
    public const ushort StatusExt = 0x0000, OverwriteExt = 0x0014, FreezeLock = 0x0020;
    public const ulong OverwriteKey = 0x4F57; // "OW", required in LBA bits 47:32 or the drive refuses

    [StructLayout(LayoutKind.Sequential)]
    struct Direct {
        public ushort Length, Flags;
        public byte Path, Target, Lun, Spare;
        public uint DataLength, Timeout, Spare2;
        public IntPtr Buffer;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Previous;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Current;
    }

    // The two register sets a 48-bit command needs. Kept separate so it can be checked without a drive.
    public static void TaskFiles(ushort feature, ushort count, ulong lba, byte command, out byte[] current, out byte[] previous) {
        current = new byte[] { (byte)feature, (byte)count, (byte)lba, (byte)(lba >> 8), (byte)(lba >> 16), 0x40, command, 0 };
        previous = new byte[] { (byte)(feature >> 8), (byte)(count >> 8), (byte)(lba >> 24), (byte)(lba >> 32), (byte)(lba >> 40), 0, 0, 0 };
    }
    // Count for OVERWRITE EXT: passes in bits 3:0. Bit 4 (AUSE) and bit 7 (invert between passes) stay clear,
    // so a failed sanitize leaves the drive locked in its failed state rather than letting it be used again.
    public static ushort OverwriteCount(int passes) { return (ushort)(passes & 0x0F); }
    public static ulong OverwriteLba(uint pattern) { return (OverwriteKey << 32) | pattern; }

    class Reply { public byte[] Task, Previous, Data; public bool Ok; public int Error; }

    // A 48-bit command with no data unless told otherwise. With read set, one 512-byte block comes back in Data.
    static Reply Send(int disk, ushort feature, ushort count, ulong lba, byte command, int seconds, bool wide = true, bool read = false) {
        using (var h = CreateFile(@"\\.\PhysicalDrive" + disk, 0xC0000000u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            byte[] current, previous;
            TaskFiles(feature, count, lba, command, out current, out previous);
            if (!wide) { current[5] |= (byte)((lba >> 24) & 0x0F); previous = new byte[8]; } // 28-bit: LBA 27:24 sits in the device register
            var data = read ? VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x04) : IntPtr.Zero; // page aligned, whatever the controller asks for
            if (read && data == IntPtr.Zero) throw new Exception("Out of memory.");
            var block = new Direct {
                Length = (ushort)Marshal.SizeOf(typeof(Direct)), Flags = (ushort)(DrdyRequired | (wide ? Bits48 : 0) | (read ? DataIn : 0)),
                DataLength = read ? 512u : 0, Timeout = (uint)seconds, Buffer = data, Current = current, Previous = previous
            };
            int size = Marshal.SizeOf(typeof(Direct));
            var mem = Marshal.AllocHGlobal(size);
            try {
                Marshal.StructureToPtr(block, mem, false);
                int got;
                bool ok = DeviceIoControl(h, PassThroughDirect, mem, size, mem, size, out got, IntPtr.Zero);
                int error = ok ? 0 : Marshal.GetLastWin32Error();
                var back = (Direct)Marshal.PtrToStructure(mem, typeof(Direct));
                var reply = new Reply { Ok = ok, Error = error, Task = back.Current, Previous = back.Previous };
                if (read && ok) { reply.Data = new byte[512]; Marshal.Copy(data, reply.Data, 0, 512); }
                return reply;
            } finally {
                Marshal.FreeHGlobal(mem);
                if (data != IntPtr.Zero) VirtualFree(data, UIntPtr.Zero, 0x8000);
            }
        }
    }

    // Status is harmless, so it doubles as the test of whether this drive can be sanitized at all
    public static bool Supported(int disk, out string why) {
        try {
            var r = Send(disk, StatusExt, 0, 0, SanitizeCommand, 10);
            if (!r.Ok) { why = "the drive or its adapter refused the SANITIZE command (" + new Win32Exception(r.Error).Message.Trim() + ")"; return false; }
            if ((r.Task[6] & 0x01) != 0) { why = "the drive reported an error for SANITIZE STATUS"; return false; }
            why = ""; return true;
        } catch (Exception ex) { why = ex.Message; return false; }
    }

    public const int Working = 0, Done = 1, Failed = 2, NoAnswer = 3;

    // Reads a SANITIZE STATUS EXT reply. The state is in the high byte of the count (bit 14 in progress,
    // bit 15 finished without error), which comes back in the previous task file. Progress, 0 to 65535,
    // is in LBA 15:0. Kept separate so it can be checked without a drive.
    public static int State(byte[] current, byte[] previous, out int progress) {
        progress = current[2] | (current[3] << 8);
        if ((current[6] & 0x01) != 0) return Failed;   // the drive aborted the status command: it is in its failed state
        if ((previous[1] & 0x40) != 0) return Working;
        if ((previous[1] & 0x80) != 0) return Done;
        return Failed;                                  // not running and not finished cleanly
    }

    public static int Status(int disk, out int progress) {
        progress = -1;
        try {
            var r = Send(disk, StatusExt, 0, 0, SanitizeCommand, 10);
            if (!r.Ok) return NoAnswer;
            return State(r.Task, r.Previous, out progress);
        } catch (Exception) { return NoAnswer; }
    }

    public static void Start(int disk, uint pattern) {
        var r = Send(disk, OverwriteExt, OverwriteCount(1), OverwriteLba(pattern), SanitizeCommand, 30);
        if (!r.Ok) throw new Exception("The drive would not start SANITIZE: " + new Win32Exception(r.Error).Message.Trim()
            + ". A USB adapter will not pass this command through; connect the drive straight to SATA.");
        if ((r.Task[6] & 0x01) != 0) throw new Exception("The drive refused SANITIZE. It may be frozen by the BIOS, which a sleep and wake usually clears.");
    }

    // ---- Hidden areas ----
    // A Host Protected Area (HPA) or Device Configuration Overlay (DCO) makes a drive report fewer sectors than it has,
    // so Windows, and any overwrite, never sees the rest. The drive is asked three things, all read-only:
    // the size it tells Windows (IDENTIFY DEVICE), its true native size (READ NATIVE MAX ADDRESS, or GET NATIVE MAX
    // ADDRESS EXT on newer drives), and the factory size before any overlay (DEVICE CONFIGURATION IDENTIFY).
    public const byte IdentifyCommand = 0xEC, ReadNativeMax = 0xF8, ReadNativeMaxExt = 0x27, AccessibleMax = 0x78, DcoCommand = 0xB1;
    public const ushort DcoIdentify = 0xC2, GetNativeMaxExt = 0x0000;

    static ushort Word(byte[] b, int w) { return (ushort)(b[w * 2] | (b[w * 2 + 1] << 8)); }
    static long Words(byte[] b, int first, int count) { long v = 0; for (int i = count - 1; i >= 0; i--) v = (v << 16) | Word(b, first + i); return v; }

    // What the drive's IDENTIFY data says it supports. Kept separate so it can be checked without a drive.
    public class Identity { public long Sectors; public bool Wide, Hpa, Amac, Dco; }
    public static Identity ReadIdentity(byte[] id) {
        ushort w83 = Word(id, 83), w82 = Word(id, 82), w119 = Word(id, 119);
        bool valid83 = (w83 & 0xC000) == 0x4000, valid119 = (w119 & 0xC000) == 0x4000;
        var x = new Identity {
            Wide = valid83 && (w83 & 0x0400) != 0,
            Hpa = w82 != 0xFFFF && (w82 & 0x0400) != 0,
            Amac = valid119 && (w119 & 0x0100) != 0,
            Dco = valid83 && (w83 & 0x0800) != 0
        };
        x.Sectors = x.Wide ? Words(id, 100, 4) : Words(id, 60, 2);
        return x;
    }
    // The maximum LBA in a reply's registers, for a 48-bit or a 28-bit command
    public static long Lba(byte[] current, byte[] previous, bool wide) {
        long low = current[2] | (current[3] << 8) | (current[4] << 16);
        return wide ? low | ((long)previous[2] << 24) | ((long)previous[3] << 32) | ((long)previous[4] << 40)
                    : low | ((long)(current[5] & 0x0F) << 24);
    }
    // "HPA", "DCO", or "" when the drive shows Windows everything it has
    public static string Judge(long reported, long native, long factory) {
        if (native > reported) return "HPA";
        if (factory > native) return "DCO";
        return "";
    }

    // Returns "HPA", "DCO" or "" when the drive answered, and null with the reason when it could not be asked
    // (most USB adapters, NVMe and SAS drives). Null means not checked, never "none".
    public static string HiddenArea(int disk, out string why) {
        why = "";
        try {
            var r = Send(disk, 0, 1, 0, IdentifyCommand, 10, false, true);
            if (!r.Ok || (r.Task[6] & 0x01) != 0 || r.Data == null) { why = "the drive or its adapter did not answer IDENTIFY"; return null; }
            var id = ReadIdentity(r.Data);
            if (id.Sectors <= 0) { why = "the drive did not report its size"; return null; }

            long native = id.Sectors;
            if (id.Amac) {
                r = Send(disk, GetNativeMaxExt, 0, 0, AccessibleMax, 10);
                if (!r.Ok || (r.Task[6] & 0x01) != 0) { why = "the drive would not report its native size"; return null; }
                native = Lba(r.Task, r.Previous, true) + 1;
            } else if (id.Hpa) {
                r = id.Wide ? Send(disk, 0, 0, 0, ReadNativeMaxExt, 10) : Send(disk, 0, 0, 0, ReadNativeMax, 10, false);
                if (!r.Ok || (r.Task[6] & 0x01) != 0) { why = "the drive would not report its native size"; return null; }
                native = Lba(r.Task, r.Previous, id.Wide) + 1;
            } // with neither feature set there is no way to hide sectors, so the native size is the reported size

            long factory = native;
            if (id.Dco && !id.Amac) { // newer drives replaced the overlay with the accessible max address feature
                r = Send(disk, DcoIdentify, 0, 0, DcoCommand, 10, false, true);
                if (r.Ok && (r.Task[6] & 0x01) == 0 && r.Data != null) factory = Words(r.Data, 3, 4) + 1;
                else { why = "the drive would not report its factory size"; return null; }
            }
            return Judge(id.Sectors, native, factory);
        } catch (Exception ex) { why = ex.Message; return null; }
    }
}
