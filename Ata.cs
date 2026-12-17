// Drive Bosher: ATA SANITIZE and the hidden-area check, sent straight to the drive or through a USB adapter (SAT)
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
    struct AtaDirect {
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
    // so a failed sanitise leaves the drive locked in its failed state rather than letting it be used again.
    public static ushort OverwriteCount(int passes) { return (ushort)(passes & 0x0F); }
    public static ulong OverwriteLba(uint pattern) { return (OverwriteKey << 32) | pattern; }

    // What came back from one command. Task and Previous are the drive's registers, or null when the route could not
    // return them (a USB adapter that ignored the request for them, or mangled them). Null registers never count as success.
    public class Reply { public byte[] Task, Previous, Data; public bool Ok; public int Error; public string Why = ""; }
    public class Command { public ushort Feature, Count; public ulong Lba; public byte Code; public int Seconds; public bool Wide = true, Read; }
    static bool Erred(Reply r) { return r.Task != null && (r.Task[6] & 0x01) != 0; }
    public static bool Changes(Command c) { return c.Code == SanitizeCommand && c.Feature != StatusExt; }
    public static bool Unsupported(int error) { return error == 1 || error == 50 || error == 87; } // invalid function, not supported, invalid parameter
    static string Why(Reply r) { return r.Why != "" ? r.Why : new Win32Exception(r.Error).Message.Trim(); }

    // Stand-ins for the two routes, so tests can play the part of a drive or a USB adapter. Never set in the app.
    public static Func<int, Command, Reply> DirectHook;
    public static Func<int, byte[], bool, int, ScsiReply> ScsiHook;

    // A 48-bit command with no data unless told otherwise. With read set, one 512-byte block comes back in Data.
    // Tries the drive directly first. When Windows will not take an ATA command for this disk at all, as with USB adapters,
    // the same command goes again wrapped for the adapter's bridge chip to unwrap, which is how smartctl reads SMART over USB.
    static Reply Send(int disk, ushort feature, ushort count, ulong lba, byte command, int seconds, bool wide = true, bool read = false) {
        var c = new Command { Feature = feature, Count = count, Lba = lba, Code = command, Seconds = seconds, Wide = wide, Read = read };
        var r = DirectHook != null ? DirectHook(disk, c) : Direct(disk, c);
        // Every command here only reads, except the one that starts a sanitise. That one goes the other way only when Windows
        // said it cannot send ATA commands to this disk at all, so it never reached the drive and cannot be sent twice.
        if (r.Ok && r.Task != null && (r.Task[6] & 0xC0) != 0x40) { r.Task = r.Previous = null; r.Why = "the drive's answer came back incomplete"; } // a drive that answered is ready, not busy
        if (r.Ok || (Changes(c) && !Unsupported(r.Error))) return r;
        return Bridge(c, ScsiHook != null ? ScsiHook(disk, Cdb(c), read, seconds) : Scsi(disk, Cdb(c), read, seconds));
    }

    static Reply Direct(int disk, Command c) {
        using (var h = CreateFile(@"\\.\PhysicalDrive" + disk, 0xC0000000u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            bool wide = c.Wide, read = c.Read;
            byte[] current, previous;
            TaskFiles(c.Feature, c.Count, c.Lba, c.Code, out current, out previous);
            if (!wide) { current[5] |= (byte)((c.Lba >> 24) & 0x0F); previous = new byte[8]; } // 28-bit: LBA 27:24 sits in the device register
            var data = read ? VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x04) : IntPtr.Zero; // page aligned, whatever the controller asks for
            if (read && data == IntPtr.Zero) throw new Exception("Out of memory.");
            var block = new AtaDirect {
                Length = (ushort)Marshal.SizeOf(typeof(AtaDirect)), Flags = (ushort)(DrdyRequired | (wide ? Bits48 : 0) | (read ? DataIn : 0)),
                DataLength = read ? 512u : 0, Timeout = (uint)c.Seconds, Buffer = data, Current = current, Previous = previous
            };
            int size = Marshal.SizeOf(typeof(AtaDirect));
            var mem = Marshal.AllocHGlobal(size);
            try {
                Marshal.StructureToPtr(block, mem, false);
                int got;
                bool ok = DeviceIoControl(h, PassThroughDirect, mem, size, mem, size, out got, IntPtr.Zero);
                int error = ok ? 0 : Marshal.GetLastWin32Error();
                var back = (AtaDirect)Marshal.PtrToStructure(mem, typeof(AtaDirect));
                var reply = new Reply { Ok = ok, Error = error, Task = back.Current, Previous = back.Previous };
                if (read && ok) { reply.Data = new byte[512]; Marshal.Copy(data, reply.Data, 0, 512); }
                return reply;
            } finally {
                Marshal.FreeHGlobal(mem);
                if (data != IntPtr.Zero) VirtualFree(data, UIntPtr.Zero, 0x8000);
            }
        }
    }

    // ---- Through a USB adapter: SCSI/ATA Translation (SAT) ----
    // The ATA command is wrapped in an ATA PASS-THROUGH (16) SCSI command. The adapter's bridge chip unwraps it and sends it
    // to the drive. CK_COND asks the bridge to hand back the drive's registers in the sense data, whether the command worked or not.
    public class ScsiReply { public bool Ok; public int Error; public byte Status; public byte[] Sense = new byte[0], Data; }
    const uint ScsiPassThroughDirect = 0x0004D014;

    [StructLayout(LayoutKind.Sequential)]
    struct ScsiDirect {
        public ushort Length; public byte ScsiStatus, Path, Target, Lun, CdbLength, SenseLength, DataIn;
        public uint DataLength, Timeout;
        public IntPtr Buffer;
        public uint SenseOffset;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] Cdb;
    }

    // The 16-byte command block. Kept separate so it can be checked without a drive.
    public static byte[] Cdb(Command c) {
        byte[] cur, prev;
        TaskFiles(c.Feature, c.Count, c.Lba, c.Code, out cur, out prev);
        if (!c.Wide) prev = new byte[8];
        byte device = (byte)(0x40 | (c.Wide ? 0 : (int)((c.Lba >> 24) & 0x0F)));
        int protocol = c.Read ? 4 : 3; // PIO data-in, or non-data
        return new byte[] {
            0x85, (byte)((protocol << 1) | (c.Wide ? 1 : 0)),
            (byte)(0x20 | (c.Read ? 0x0E : 0)), // CK_COND; for a read, from the drive, counted in 512-byte blocks given in the count field
            prev[0], cur[0], prev[1], cur[1], prev[2], cur[2], prev[3], cur[3], prev[4], cur[4],
            device, c.Code, 0 };
    }

    // Turns what the adapter sent back into the drive's own registers. Anything but a well-formed ATA status return,
    // in descriptor-format sense data, from a drive that says it is ready, leaves the registers null: unknown, never assumed good.
    public static Reply Bridge(Command c, ScsiReply s) {
        var r = new Reply { Ok = s.Ok, Error = s.Error };
        if (!s.Ok) { r.Why = "the USB adapter would not take the command (" + new Win32Exception(s.Error).Message.Trim() + ")"; return r; }
        var sense = s.Sense ?? new byte[0];
        int key = sense.Length > 1 && (sense[0] & 0x7E) == 0x72 ? sense[1] & 0x0F : sense.Length > 2 && (sense[0] & 0x7E) == 0x70 ? sense[2] & 0x0F : -1;
        if (s.Status == 0) { // it worked, but the adapter did not pass the drive's registers back
            if (c.Read) r.Data = s.Data;
            return r;
        }
        byte[] cur, prev;
        if (s.Status != 2 || !Registers(sense, out cur, out prev)) {
            r.Ok = false;
            r.Why = key == 5 ? "the USB adapter does not pass this command through to the drive" : "the USB adapter sent back an answer the app cannot read";
            return r;
        }
        bool mangled = (cur[6] & 0xC0) != 0x40 || (c.Wide && prev == null); // a drive that has answered is ready and not busy
        if (mangled) { r.Why = "the USB adapter sent back the drive's answer incomplete"; return r; }
        r.Task = cur; r.Previous = prev ?? new byte[8];
        if (c.Read && (cur[6] & 0x01) == 0) r.Data = s.Data;
        return r;
    }

    // Finds the ATA Status Return descriptor (09h) in descriptor-format sense data and lays it out as the two task files.
    // previous is null when the adapter did not say it included the upper bytes of a 48-bit reply.
    public static bool Registers(byte[] sense, out byte[] current, out byte[] previous) {
        current = previous = null;
        if (sense == null || sense.Length < 8 || (sense[0] & 0x7E) != 0x72) return false;
        int end = Math.Min(sense.Length, 8 + sense[7]);
        for (int i = 8; i + 1 < end; i += 2 + sense[i + 1]) {
            if (sense[i] != 0x09) continue;
            if (sense[i + 1] < 0x0C || i + 14 > end) return false;
            var d = sense;
            current = new byte[] { d[i + 3], d[i + 5], d[i + 7], d[i + 9], d[i + 11], d[i + 12], d[i + 13], 0 };
            if ((d[i + 2] & 0x01) != 0) previous = new byte[] { 0, d[i + 4], d[i + 6], d[i + 8], d[i + 10], 0, 0, 0 };
            return true;
        }
        return false;
    }

    static ScsiReply Scsi(int disk, byte[] cdb, bool read, int seconds) {
        using (var h = CreateFile(@"\\.\PhysicalDrive" + disk, 0xC0000000u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var data = read ? VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x04) : IntPtr.Zero;
            if (read && data == IntPtr.Zero) throw new Exception("Out of memory.");
            int head = Marshal.SizeOf(typeof(ScsiDirect)), size = head + 64; // sense data follows the block
            var block = new ScsiDirect {
                Length = (ushort)head, CdbLength = 16, SenseLength = 64, DataIn = (byte)(read ? 1 : 2),
                DataLength = read ? 512u : 0, Timeout = (uint)seconds, Buffer = data, SenseOffset = (uint)head, Cdb = cdb
            };
            var mem = Marshal.AllocHGlobal(size);
            try {
                for (int i = 0; i < size; i++) Marshal.WriteByte(mem, i, 0);
                Marshal.StructureToPtr(block, mem, false);
                int got;
                bool ok = DeviceIoControl(h, ScsiPassThroughDirect, mem, size, mem, size, out got, IntPtr.Zero);
                var reply = new ScsiReply { Ok = ok, Error = ok ? 0 : Marshal.GetLastWin32Error() };
                if (ok) {
                    var back = (ScsiDirect)Marshal.PtrToStructure(mem, typeof(ScsiDirect));
                    reply.Status = back.ScsiStatus;
                    reply.Sense = new byte[Math.Min((int)back.SenseLength, 64)];
                    Marshal.Copy(IntPtr.Add(mem, head), reply.Sense, 0, reply.Sense.Length);
                    if (read) { reply.Data = new byte[512]; Marshal.Copy(data, reply.Data, 0, 512); }
                }
                return reply;
            } finally {
                Marshal.FreeHGlobal(mem);
                if (data != IntPtr.Zero) VirtualFree(data, UIntPtr.Zero, 0x8000);
            }
        }
    }

    // Status is harmless, so it doubles as the test of whether this drive can be sanitised at all
    public static bool Supported(int disk, out string why) {
        try {
            var r = Send(disk, StatusExt, 0, 0, SanitizeCommand, 10);
            if (!r.Ok) { why = "the drive or its adapter refused the SANITIZE command (" + Why(r) + ")"; return false; }
            // Without the drive's registers its progress could not be followed, nor could it say when it had finished
            if (r.Task == null) { why = (r.Why != "" ? r.Why : "the USB adapter did not pass the drive's answer back") + ", so the sanitise could not be followed"; return false; }
            if (Erred(r)) { why = "the drive reported an error for SANITIZE STATUS"; return false; }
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
            if (!r.Ok || r.Task == null) return NoAnswer;
            return State(r.Task, r.Previous, out progress);
        } catch (Exception) { return NoAnswer; }
    }

    public static void Start(int disk, uint pattern) {
        var r = Send(disk, OverwriteExt, OverwriteCount(1), OverwriteLba(pattern), SanitizeCommand, 30);
        if (!r.Ok) throw new Exception("The drive would not start SANITIZE: " + Why(r)
            + ". If it is in a USB adapter, connect it straight to SATA instead.");
        if (r.Task == null) throw new Exception("The USB adapter did not pass back the drive's answer, so it is not known whether the sanitise started."
            + " Leave the drive powered on for a few hours, then run Check it is empty.");
        if (Erred(r)) throw new Exception("The drive refused SANITIZE. It may be frozen by the BIOS, which a sleep and wake usually clears.");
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

    // IDENTIFY data that has been through a USB bridge chip is only trusted if it is whole. Word 255 carries a checksum when
    // its low byte is A5h, and the sectors it reports must match the size Windows sees, in 512 or 4096-byte sectors.
    public static bool Believable(byte[] id, long sectors, long bytes) {
        if (id == null || id.Length < 512 || sectors <= 0) return false;
        if (id[510] == 0xA5) { int sum = 0; foreach (var b in id) sum += b; if ((sum & 0xFF) != 0) return false; }
        return bytes <= 0 || sectors * 512 == bytes || sectors * 4096 == bytes;
    }

    // Returns "HPA", "DCO" or "" when the drive answered, and null with the reason when it could not be asked
    // (NVMe and SAS drives, and USB adapters that will not pass the commands through). Null means not checked, never "none".
    // bytes is the size Windows reports, to catch an answer garbled on the way back.
    public static string HiddenArea(int disk, long bytes, out string why) {
        why = "";
        try {
            var r = Send(disk, 0, 1, 0, IdentifyCommand, 10, false, true);
            if (!r.Ok || Erred(r) || r.Data == null) { why = "the drive or its adapter did not answer IDENTIFY" + (r.Why != "" ? " (" + r.Why + ")" : ""); return null; }
            var id = ReadIdentity(r.Data);
            if (id.Sectors <= 0) { why = "the drive did not report its size"; return null; }
            if (!Believable(r.Data, id.Sectors, bytes)) { why = "the drive's answer did not match the size Windows sees, so it may have been garbled by an adapter"; return null; }

            // Every reply from here on must carry the drive's registers: a size can only be read from them
            long native = id.Sectors;
            if (id.Amac) {
                r = Send(disk, GetNativeMaxExt, 0, 0, AccessibleMax, 10);
                if (!r.Ok || r.Task == null || Erred(r)) { why = Native(r); return null; }
                native = Lba(r.Task, r.Previous, true) + 1;
            } else if (id.Hpa) {
                r = id.Wide ? Send(disk, 0, 0, 0, ReadNativeMaxExt, 10) : Send(disk, 0, 0, 0, ReadNativeMax, 10, false);
                if (!r.Ok || r.Task == null || Erred(r)) { why = Native(r); return null; }
                native = Lba(r.Task, r.Previous, id.Wide) + 1;
            } // with neither feature set there is no way to hide sectors, so the native size is the reported size

            long factory = native;
            if (id.Dco && !id.Amac) { // newer drives replaced the overlay with the accessible max address feature
                r = Send(disk, DcoIdentify, 0, 0, DcoCommand, 10, false, true);
                if (r.Ok && !Erred(r) && r.Data != null) factory = Words(r.Data, 3, 4) + 1;
                else { why = "the drive would not report its factory size" + (r.Why != "" ? " (" + r.Why + ")" : ""); return null; }
            }
            // A drive cannot have fewer sectors than it shows Windows. If it seems to, the answer was garbled, not reassuring.
            if (native < id.Sectors || factory < native) { why = "the drive's answers about its size did not add up, so they may have been garbled by an adapter"; return null; }
            return Judge(id.Sectors, native, factory);
        } catch (Exception ex) { why = ex.Message; return null; }
    }
    static string Native(Reply r) { return "the drive would not report its native size" + (r.Why != "" ? " (" + r.Why + ")" : ""); }
}
