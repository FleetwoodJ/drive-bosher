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

    const uint PassThroughDirect = 0x0004D030;
    const ushort DrdyRequired = 0x01, Bits48 = 0x08;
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

    class Reply { public byte[] Task, Previous; public bool Ok; public int Error; }

    static Reply Send(int disk, ushort feature, ushort count, ulong lba, byte command, int seconds) {
        using (var h = CreateFile(@"\\.\PhysicalDrive" + disk, 0xC0000000u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            byte[] current, previous;
            TaskFiles(feature, count, lba, command, out current, out previous);
            var block = new Direct {
                Length = (ushort)Marshal.SizeOf(typeof(Direct)), Flags = DrdyRequired | Bits48,
                DataLength = 0, Timeout = (uint)seconds, Buffer = IntPtr.Zero, Current = current, Previous = previous
            };
            int size = Marshal.SizeOf(typeof(Direct));
            var mem = Marshal.AllocHGlobal(size);
            try {
                Marshal.StructureToPtr(block, mem, false);
                int got;
                bool ok = DeviceIoControl(h, PassThroughDirect, mem, size, mem, size, out got, IntPtr.Zero);
                int error = ok ? 0 : Marshal.GetLastWin32Error();
                var back = (Direct)Marshal.PtrToStructure(mem, typeof(Direct));
                return new Reply { Ok = ok, Error = error, Task = back.Current, Previous = back.Previous };
            } finally { Marshal.FreeHGlobal(mem); }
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
}
