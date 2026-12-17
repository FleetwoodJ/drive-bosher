using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

static class Tests {
    static int failed, total;
    static void Check(bool ok, string what) { total++; if (!ok) failed++; Console.WriteLine((ok ? "  pass  " : "  FAIL  ") + what); }
    static byte[] Flip(byte[] b, int at) { b[at] ^= 0x10; return b; }
    static bool Throws<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } }

    static string Json(string serial, int realloc = 0, bool passed = true, int value = 100) {
        return "{\"model_name\":\"ST10000NE0008-2PL103\",\"serial_number\":\"" + serial + "\",\"rotation_rate\":7200,\"form_factor\":{\"name\":\"3.5 inches\"},\"logical_block_size\":512," +
            "\"smart_status\":{\"passed\":" + (passed ? "true" : "false") + "},\"power_on_time\":{\"hours\":171},\"ata_smart_data\":{\"self_test\":{\"status\":{\"value\":249,\"remaining_percent\":90}}}," +
            "\"ata_smart_attributes\":{\"table\":[{\"id\":5,\"name\":\"Reallocated_Sector_Ct\",\"value\":" + value + ",\"worst\":100,\"thresh\":10,\"raw\":{\"value\":" + realloc + "}}," +
            "{\"id\":241,\"name\":\"Total_LBAs_Written\",\"value\":100,\"worst\":253,\"thresh\":0,\"raw\":{\"value\":2000000000}}]}}";
    }

    static int Main() {
        Console.WriteLine("SMART parsing and health");
        var s = Smart.Parse(Json("SERIAL-ABCD"));
        Check(s.TestStatus >> 4 == 15 && s.TestRemaining == 90, "running self-test is detected");
        Check(s.Hours == 171 && s.Reallocated == 0, "hours and reallocated read");
        Check(Health.Parse(Json("x")).Status == "Good", "healthy drive is Good");
        Check(Health.Parse(Json("x", 8)).Status == "Caution", "reallocated sectors give Caution");
        Check(Health.Parse(Json("x", 0, false)).Status == "Bad", "failed SMART gives Bad");
        Check(Health.Parse(Json("x", 0, true, 5)).Status == "Bad", "attribute under threshold gives Bad");
        Check(Health.Parse(Json("x")).Writes == "1.02 TB", "host writes converted");
        Check(Health.Parse("{}").Status == "Unknown", "no data is Unknown, not Good");

        Check(Text_.TempLevel(null) == 0 && Text_.TempLevel(49) == 0 && Text_.TempLevel(50) == 1 && Text_.TempLevel(60) == 2, "temperature warning levels");

        Console.WriteLine("Hidden area warning");
        Check(MainForm.Hidden("{\"model_name\":\"WDC WD40EFRX\",\"serial_number\":\"WD-WCAHPA123456\",\"firmware_version\":\"DCO1\"}") == null, "HPA or DCO inside the serial or firmware is not a hidden area");
        Check(MainForm.Hidden("{\"smartctl\":{\"messages\":[{\"string\":\"Host Protected Area is enabled\"}]}}") == "HPA", "a reported Host Protected Area is still caught");
        Check(MainForm.Hidden("not json, but mentions a Device Configuration Overlay") == "DCO", "plain text is still searched");

        Console.WriteLine("Hidden areas, asked of the drive itself");
        Func<long, ushort, ushort, ushort, byte[]> identify = (sectors, w82, w83, w119) => {
            var id = new byte[512];
            Action<int, ushort> put = (w, v) => { id[w * 2] = (byte)v; id[w * 2 + 1] = (byte)(v >> 8); };
            put(82, w82); put(83, w83); put(119, w119);
            put(60, (ushort)Math.Min(sectors, 0x0FFFFFFF)); put(61, (ushort)(Math.Min(sectors, 0x0FFFFFFF) >> 16));
            for (int i = 0; i < 4; i++) put(100 + i, (ushort)(sectors >> (16 * i)));
            return id;
        };
        var big = Ata.ReadIdentity(identify(19532873728L, 0x0400, 0x4400 | 0x0800, 0x4100));
        Check(big.Wide && big.Sectors == 19532873728L, "a 10 TB drive's size is read from the 48-bit words");
        Check(big.Hpa && big.Dco && big.Amac, "HPA, DCO and accessible-max support are read");
        var old_ = Ata.ReadIdentity(identify(78165360, 0x0400, 0x4000, 0));
        Check(!old_.Wide && old_.Sectors == 78165360 && !old_.Amac, "an old 28-bit drive's size is read from words 60-61");
        Check(!Ata.ReadIdentity(identify(1000, 0xFFFF, 0xFFFF, 0xFFFF)).Hpa, "a blank feature word is not taken as support");
        Check(Ata.Lba(new byte[] { 0, 0, 0xFF, 0x3F, 0x8A, 0x40, 0x50, 0 }, new byte[] { 0, 0, 0x8C, 0x04, 0, 0, 0, 0 }, true) == 0x048C8A3FFFL, "48-bit native max is put back together from both register sets");
        Check(Ata.Lba(new byte[] { 0, 0, 0x6F, 0xBB, 0xA8, 0x44, 0x50, 0 }, new byte[8], false) == 0x4A8BB6FL, "28-bit native max takes its top bits from the device register");
        Check(Ata.Judge(1000, 1000, 1000) == "", "a drive that shows every sector has no hidden area");
        Check(Ata.Judge(900, 1000, 1000) == "HPA", "fewer sectors than the native size is an HPA");
        Check(Ata.Judge(1000, 1000, 1200) == "DCO", "a native size below the factory size is a DCO");
        var unasked = new Record { EraseResult = "Passed", Healthy = true, Mode = Erasure.Clear, Reallocated = 0, Pending = 0, Rpm = 7200 };
        Check(Safety.Why(unasked).Contains("could not be asked"), "an erase where the drive was never asked says hidden areas were not checked");
        unasked.HiddenChecked = true;
        Check(Safety.Why(unasked).Contains("no hidden area"), "and only claims no hidden area once the drive has answered");
        var asked = new Record { Model = "m", Serial = "s", EraseResult = "Passed" }; var notAsked = new Record { Model = "m", Serial = "s", EraseResult = "Passed" };
        asked.HiddenChecked = true;
        Check(Pdf.Fingerprint(asked) != Pdf.Fingerprint(notAsked), "the fingerprint covers whether hidden areas were checked");

        Console.WriteLine("A drive that comes back after its erase");
        var back = new Record { EraseResult = "Passed", EraseDate = "1 Dec 2026 10:00", Healthy = true, Mode = Erasure.Clear, Reallocated = 0, Pending = 0, Rpm = 7200, HiddenChecked = true, Cycles = 14 };
        back.Vouch();
        var same = Smart.Parse(Json("x")); same.Cycles = 14; back.Apply(same);
        Check(!back.Unplugged && Safety.Of(back) == Safety.Clean, "still plugged in since the erase, it stays Safe to pass on");
        var cycled = Smart.Parse(Json("x")); cycled.Cycles = 15; back.Apply(cycled);
        Check(back.Unplugged && Safety.Of(back) == Safety.Unknown && Safety.Why(back).Contains("unplugged"), "switched off since the erase, it cannot say for certain until checked");
        back.Vouch();
        Check(!back.Unplugged && Safety.Of(back) == Safety.Clean && back.EraseCycles == 15, "Check it is empty vouches for it again from the new count");
        var sanitised = new Record { EraseResult = "Passed", Mode = Erasure.Purge, Cycles = 3 }; sanitised.Vouch();
        var later = Smart.Parse(Json("x")); later.Cycles = 4; sanitised.Apply(later);
        Check(Safety.Of(sanitised) == Safety.Unknown, "a sanitised drive switched off since is not vouched for either");
        var ssdBack = new Record { EraseResult = "Passed", Mode = Erasure.Clear, Rpm = 0, Unplugged = true };
        Check(Safety.Of(ssdBack) == Safety.Risk, "an SSD stays Not fully cleared, the stronger warning, when also unplugged");
        var noErase = new Record { Cycles = 3 }; noErase.Vouch(); noErase.Apply(later);
        Check(!noErase.Unplugged, "a drive that was never erased is not flagged");
        var forgot = new Record { EraseResult = "Passed", Unplugged = true, EraseCycles = 4 }; forgot.ForgetResults();
        Check(!forgot.Unplugged && forgot.EraseCycles == null, "a different drive in the dock starts clean");

        Console.WriteLine("ATA sanitise command, built without a drive");
        byte[] cur, prev;
        Ata.TaskFiles(Ata.OverwriteExt, Ata.OverwriteCount(1), Ata.OverwriteLba(0), Ata.SanitizeCommand, out cur, out prev);
        Check(cur[6] == 0xB4, "the command byte is SANITIZE DEVICE");
        Check(cur[0] == 0x14 && prev[0] == 0x00, "the feature is OVERWRITE EXT");
        Check(cur[1] == 0x01, "one pass, with the failure-mode and invert bits left clear");
        Check(cur[5] == 0x40, "LBA mode is set");
        Check(prev[3] == 0x57 && prev[4] == 0x4F, "the drive's required key sits in LBA 47:32");
        Ata.TaskFiles(Ata.StatusExt, 0, 0, Ata.SanitizeCommand, out cur, out prev);
        Check(cur[0] == 0 && cur[1] == 0 && cur[6] == 0xB4, "the status command asks for nothing and changes nothing");
        Check(Ata.OverwriteCount(3) == 0x03 && Ata.OverwriteLba(0xDEADBEEF) == 0x4F57DEADBEEFUL, "pass count and pattern are packed where the drive looks for them");
        int progress = 0;
        // A SANITIZE STATUS EXT reply: current task file (error, count, LBA low, mid, high, device, status) and previous (count high is [1])
        Func<byte, byte, byte, byte, int> state = (countHigh, lbaLow, lbaMid, status) =>
            Ata.State(new byte[] { 0, 0, lbaLow, lbaMid, 0, 0x40, status, 0 }, new byte[] { 0, countHigh, 0, 0, 0, 0, 0, 0 }, out progress);
        Check(state(0x40, 0x00, 0x80, 0x50) == Ata.Working && progress == 0x8000, "in progress is read from the count high byte, progress from LBA 15:0");
        Check(state(0x40, 0x00, 0x00, 0x50) == Ata.Working, "a progress figure ending in zero is not taken as finished");
        Check(state(0x80, 0xFF, 0xFF, 0x50) == Ata.Done, "finished without error is Done, whatever the progress figure says");
        Check(state(0x00, 0xFF, 0xFF, 0x50) == Ata.Failed, "not running and not finished cleanly is Failed");
        Check(state(0xC0, 0x00, 0x10, 0x51) == Ata.Failed, "an aborted status command is Failed");

        Console.WriteLine("Through a USB adapter (SCSI/ATA Translation), with a pretend bridge");
        var cdb = Ata.Cdb(new Ata.Command { Feature = Ata.OverwriteExt, Count = 1, Lba = Ata.OverwriteLba(0), Code = Ata.SanitizeCommand });
        Check(cdb.Length == 16 && cdb[0] == 0x85 && cdb[1] == 0x07 && cdb[2] == 0x20, "SANITIZE goes as ATA PASS-THROUGH (16), 48-bit, non-data, asking for the registers back");
        Check(cdb[4] == 0x14 && cdb[6] == 0x01 && cdb[14] == 0xB4 && cdb[13] == 0x40, "feature, count, command and LBA mode sit where the bridge looks for them");
        Check(cdb[9] == 0x57 && cdb[11] == 0x4F, "the drive's required key reaches LBA 47:32");
        var idCdb = Ata.Cdb(new Ata.Command { Count = 1, Code = Ata.IdentifyCommand, Wide = false, Read = true });
        Check(idCdb[1] == 0x08 && idCdb[2] == 0x2E && idCdb[6] == 1 && idCdb[14] == 0xEC, "IDENTIFY goes 28-bit, PIO in, one 512-byte block");
        var nmCdb = Ata.Cdb(new Ata.Command { Lba = 0x0ABCDEF, Code = Ata.ReadNativeMax, Wide = false });
        Check(nmCdb[13] == 0x40 && nmCdb[7] == 0 && nmCdb[9] == 0, "a 28-bit command leaves the upper bytes empty");
        Check(Ata.Changes(new Ata.Command { Code = Ata.SanitizeCommand, Feature = Ata.OverwriteExt }) && !Ata.Changes(new Ata.Command { Code = Ata.SanitizeCommand, Feature = Ata.StatusExt })
            && !Ata.Changes(new Ata.Command { Code = Ata.IdentifyCommand }), "only starting a sanitise counts as changing the drive");

        // Builds the sense data a bridge sends back: descriptor format, ATA Status Return descriptor
        Func<byte[], byte[], bool, byte[]> sense = (c, p, extend) => new byte[] { 0x72, 0x01, 0x00, 0x1D, 0, 0, 0, 14,
            0x09, 0x0C, (byte)(extend ? 1 : 0), c[0], p[1], c[1], p[2], c[2], p[3], c[3], p[4], c[4], c[5], c[6] };
        byte[] rc, rp;
        Check(Ata.Registers(sense(new byte[] { 0, 0, 0xFF, 0x3F, 0x8A, 0x40, 0x50, 0 }, new byte[] { 0, 0x80, 0x8C, 0x04, 0, 0, 0, 0 }, true), out rc, out rp)
            && Ata.Lba(rc, rp, true) == 0x048C8A3FFFL && rp[1] == 0x80, "the registers are read back from the sense data, upper bytes included");
        Check(Ata.Registers(sense(new byte[] { 0, 0, 1, 2, 3, 0x40, 0x50, 0 }, new byte[8], false), out rc, out rp) && rp == null, "without the extend flag the upper bytes are not trusted");
        Check(!Ata.Registers(new byte[] { 0x70, 0, 0x05, 0, 0, 0, 0, 10, 0, 0, 0, 0, 0x20, 0 }, out rc, out rp), "fixed-format sense, which loses the upper bytes, is not read as registers");
        Check(!Ata.Registers(new byte[] { 0x72, 0x05, 0x24, 0x00, 0, 0, 0, 0 }, out rc, out rp), "a refusal with no descriptor has no registers");

        var wide = new Ata.Command { Code = Ata.SanitizeCommand };
        var good = Ata.Bridge(wide, new Ata.ScsiReply { Ok = true, Status = 2, Sense = sense(new byte[] { 0, 0, 0, 0x80, 0, 0x40, 0x50, 0 }, new byte[] { 0, 0x40, 0, 0, 0, 0, 0, 0 }, true) });
        int prog;
        Check(good.Ok && good.Task != null && Ata.State(good.Task, good.Previous, out prog) == Ata.Working && prog == 0x8000, "sanitise progress can be followed through the bridge");
        var refused = Ata.Bridge(wide, new Ata.ScsiReply { Ok = true, Status = 2, Sense = new byte[] { 0x72, 0x05, 0x24, 0x00, 0, 0, 0, 0 } });
        Check(!refused.Ok && refused.Why.Contains("does not pass"), "a bridge that blocks the command is a refusal, with the reason");
        var silent = Ata.Bridge(wide, new Ata.ScsiReply { Ok = true, Status = 0 });
        Check(silent.Ok && silent.Task == null, "a bridge that ignores the request for registers gives none, rather than empty ones");
        var zeros = Ata.Bridge(wide, new Ata.ScsiReply { Ok = true, Status = 2, Sense = sense(new byte[8], new byte[8], true) });
        Check(zeros.Task == null, "registers of all zeros, from a drive that is not even ready, are thrown away");
        var short48 = Ata.Bridge(wide, new Ata.ScsiReply { Ok = true, Status = 2, Sense = sense(new byte[] { 0, 0, 0, 0, 0, 0x40, 0x50, 0 }, new byte[8], false) });
        Check(short48.Task == null, "a 48-bit reply without its upper bytes is thrown away");
        var dead = Ata.Bridge(wide, new Ata.ScsiReply { Ok = false, Error = 1167 });
        Check(!dead.Ok && dead.Why.Contains("adapter"), "an unplugged adapter is a failure");

        // A pretend drive: 1000 sectors shown, with an HPA hiding 100 more, behind a bridge that does or does not cooperate
        Func<long, byte[]> ident = sectors => {
            var id = identify(sectors, 0x0400, 0x4400, 0x4000);
            id[510] = 0xA5; int sum = 0; for (int i = 0; i < 511; i++) sum += id[i]; id[511] = (byte)(-sum & 0xFF);
            return id;
        };
        string mode = "good";
        Ata.DirectHook = (disk, c) => new Ata.Reply { Ok = false, Error = 1 }; // Windows will not send ATA commands over USB
        Ata.ScsiHook = (disk, block, read, seconds) => {
            byte code = block[14];
            if (mode == "blocks" && code != Ata.IdentifyCommand) return new Ata.ScsiReply { Ok = true, Status = 2, Sense = new byte[] { 0x72, 0x05, 0x24, 0x00, 0, 0, 0, 0 } };
            if (code == Ata.IdentifyCommand) return new Ata.ScsiReply { Ok = true, Status = mode == "garbled" ? (byte)0 : (byte)2, Data = mode == "garbled" ? Flip(ident(1000), 200) : ident(1000),
                Sense = sense(new byte[] { 0, 0, 0, 0, 0, 0x40, 0x50, 0 }, new byte[8], false) };
            long max = mode == "zeros" ? 0 : 1099; // the bridge says it worked but hands back nothing
            return new Ata.ScsiReply { Ok = true, Status = 2, Sense = sense(new byte[] { 0, 0, (byte)max, (byte)(max >> 8), (byte)(max >> 16), 0x40, mode == "zeros" ? (byte)0x40 : (byte)0x50, 0 },
                new byte[] { 0, 0, (byte)(max >> 24), (byte)(max >> 32), (byte)(max >> 40), 0, 0, 0 }, true) };
        };
        try {
            string why;
            Check(Ata.HiddenArea(1, 512000, out why) == "HPA", "an HPA is found through a cooperative USB adapter");
            mode = "blocks";
            Check(Ata.HiddenArea(1, 512000, out why) == null && why.Contains("native size"), "a bridge that blocks READ NATIVE MAX leaves it Not checked");
            mode = "zeros";
            Check(Ata.HiddenArea(1, 512000, out why) == null, "a bridge that answers with empty registers leaves it Not checked, never None found");
            mode = "garbled";
            Check(Ata.HiddenArea(1, 512000, out why) == null && why.Contains("garbled"), "IDENTIFY with a broken checksum is not trusted");
            mode = "good";
            Check(Ata.HiddenArea(1, 999 * 512, out why) == null, "nor is one that does not match the size Windows sees");
            Check(Ata.Supported(1, out why), "a cooperative bridge lets the drive be sanitised");
            mode = "blocks";
            Check(!Ata.Supported(1, out why) && why.Contains("does not pass"), "a bridge that blocks SANITIZE means no Drive sanitise, with the reason");
            Ata.ScsiHook = (disk, block, read, seconds) => new Ata.ScsiReply { Ok = true, Status = 0 };
            Check(!Ata.Supported(1, out why) && why.Contains("could not be followed"), "nor when the bridge cannot hand back the drive's progress");
            int seen;
            Check(Ata.Status(1, out seen) == Ata.NoAnswer, "and a progress check with no registers is no answer, never finished");
            Ata.DirectHook = (disk, c) => new Ata.Reply { Ok = true, Task = new byte[8], Previous = new byte[8] }; // Windows passed it, but the registers are blank
            Check(!Ata.Supported(1, out why), "blank registers on the direct route are no answer either");
            int sent = 0;
            Ata.DirectHook = (disk, c) => new Ata.Reply { Ok = false, Error = 1117 }; // a real I/O error, not "cannot do ATA"
            Ata.ScsiHook = (disk, block, read, seconds) => { sent++; return new Ata.ScsiReply { Ok = true, Status = 0 }; };
            Check(Throws<Exception>(() => Ata.Start(1, 0)) && sent == 0, "a sanitise that failed on the direct route is never sent a second time");
            Ata.DirectHook = (disk, c) => new Ata.Reply { Ok = false, Error = 1 };
            Check(Throws<Exception>(() => Ata.Start(1, 0)) && sent == 1, "and one the bridge took without a reply counts as failed, not started");
        } finally { Ata.DirectHook = null; Ata.ScsiHook = null; }

        Console.WriteLine("What each method is");
        foreach (var m in Erasure.All) {
            Check(Erasure.What(m).Length > 40 && Erasure.Points(m, 12000000000000L).Length >= 3, m + ": explained before it is chosen");
            Check(Erasure.Method(m) != "" && Erasure.Technique(m) != "", m + ": named on the certificate");
        }
        Check(Erasure.Long_(Erasure.Clear3, 12000000000000L).Contains("hours") && Erasure.Risky(Erasure.Purge) && !Erasure.Risky(Erasure.Clear),
            "the slow one says so and the risky one is flagged");
        var purged = new Record { EraseResult = "Passed", TestResult = "Passed", Healthy = true, Mode = Erasure.Purge, Reallocated = 9, Hidden = "HPA" };
        Check(Safety.Of(purged) == Safety.Clean, "a sanitised drive is clean even with retired sectors");
        var wiped = new Record { EraseResult = "Passed", TestResult = "Passed", Healthy = true, Mode = Erasure.Clear, Reallocated = 9 };
        Check(Safety.Of(wiped) == Safety.Risk, "an overwritten drive with retired sectors is not");
        var ssd = new Record { EraseResult = "Passed", Healthy = true, Mode = Erasure.Clear, Reallocated = 0, Pending = 0, Rpm = 0 };
        Check(Safety.Of(ssd) == Safety.Risk && Safety.Why(ssd).Contains("solid state"), "an overwritten SSD is never Safe to pass on");
        var nvme = new Record { EraseResult = "Passed", Healthy = true, Mode = Erasure.Clear, Reallocated = 0, Link = "NVMe" };
        Check(Safety.Of(nvme) == Safety.Risk, "nor is an overwritten NVMe drive");
        var blind = new Record { EraseResult = "Passed", Healthy = true, Mode = Erasure.Clear, Rpm = 7200 };
        Check(Safety.Of(blind) == Safety.Unknown, "SMART with no retired-sector count cannot say for certain");
        blind.Pending = 2; Check(Safety.Of(blind) == Safety.Risk, "but pending sectors still mean not fully cleared");
        var hdd = new Record { EraseResult = "Passed", Healthy = true, Mode = Erasure.Clear, Reallocated = 0, Pending = 0, Rpm = 7200 };
        Check(Safety.Of(hdd) == Safety.Clean, "a clean hard drive is Safe to pass on");

        Console.WriteLine("Windows version in Check this PC");
        Check(SelfCheck.Name(10, 0, 26100, 1) == "Windows 11, version 10.0, build 26100", "build 22000 and up is Windows 11");
        Check(SelfCheck.Name(10, 0, 19045, 1).StartsWith("Windows 10,"), "an earlier build is Windows 10");
        Check(SelfCheck.Name(10, 0, 26100, 3).StartsWith("Windows Server,"), "a server is not called Windows 11");
        Check(SelfCheck.Name(6, 1, 7601, 1).StartsWith("Windows 7,"), "Windows 7 is named");

        Console.WriteLine("Accent colours");
        Check(Accents.Names.Length == Accents.All.GetLength(0), "every tone has a name and a colour");
        Check(Accents.Names[0] == "Indigo" && Accents.All[0, 0] == 0x7C7CFF, "indigo is the default");
        for (int i = 0; i < Accents.Names.Length; i++)
            Check(Accents.All[i, 0] != Accents.All[i, 1], Accents.Names[i] + ": a different shade for light mode");

        Check(Theme.On(Color.FromArgb(0xDC, 0xE2, 0xEC)).R < 60 && Theme.On(Color.FromArgb(0x43, 0x38, 0xCA)).R > 200, "button text flips to stay readable on any accent");

        Console.WriteLine("Restart blocking and theme");
        Motion.Still = true; var form = new MainForm(true); var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(MainForm).GetField("running", flags).SetValue(form, 1);
        var message = new object[] { System.Windows.Forms.Message.Create(form.Handle, 0x11, IntPtr.Zero, IntPtr.Zero) };
        ((System.Windows.Forms.Message)message[0]).ToString();
        typeof(MainForm).GetMethod("WndProc", flags).Invoke(form, message);
        Check(((System.Windows.Forms.Message)message[0]).Result == IntPtr.Zero, "Windows restart is refused while a job runs");
        var file = Path.Combine(Path.GetTempPath(), "db-theme.txt"); Theme.Dark = false; Theme.Save(file); Theme.Dark = true; Theme.Load(file);
        Check(!Theme.Dark, "light or dark choice is remembered"); Theme.Dark = true;

        Console.WriteLine("New version check");
        Func<string, string> rel = tag => "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://example.com/\"}";
        Check(Updates.Newer(rel("v1.3"), "1.2") == "1.3", "a newer release is offered");
        Check(Updates.Newer(rel("v1.10"), "1.9") == "1.10", "1.10 counts as newer than 1.9");
        Check(Updates.Newer(rel("v1.2"), "1.2") == null && Updates.Newer(rel("v1.2.0"), "1.2") == null, "the same version is not offered");
        Check(Updates.Newer(rel("v1.1"), "1.2") == null, "an older release is not offered");
        Check(Updates.Newer(rel("v2.0-beta"), "1.2") == null && Updates.Newer(rel("latest"), "1.2") == null, "a tag that is not a plain version is ignored");
        Check(Updates.Newer(rel("v1.3").Replace("\"prerelease\":false", "\"prerelease\":true"), "1.2") == null, "a pre-release is not offered");
        Check(Throws<Exception>(() => Updates.Newer("<html>", "1.2")) && Updates.Newer("{}", "1.2") == null, "an unexpected answer offers nothing");
        Check(Updates.Page.StartsWith("https://github.com/") && !Updates.Page.Contains("?"), "the link opened is fixed, not taken from the answer");
        var pf = Path.Combine(Path.GetTempPath(), "db-prefs.txt"); var pr = Prefs.Load(pf); pr.CheckUpdates = false; pr.Save();
        Check(!Prefs.Load(pf).CheckUpdates, "turning the check off is remembered"); File.Delete(pf);
        Check(Prefs.Load(pf).CheckUpdates, "the check is on unless turned off");

        Console.WriteLine("Results, listing and report");
        var r = new Record { Tb = 10 }; r.Apply(s); r.TestType = "Full"; r.TestResult = "Passed"; r.EraseResult = "Passed";
        Check(Pdf.Verdict(r) == "PASS", "tested and erased is PASS");
        Check(Text_.Title(r).Length <= 80 && Text_.Title(r).Contains("IronWolf Pro 10TB"), "title fits eBay's 80 characters");
        Check(Text_.Description(r, "").Contains("Tested and working"), "passed drive is called working");
        r.Pending = 8; Check(Pdf.Verdict(r) == "FAIL", "pending sectors are FAIL"); r.Pending = 0;
        r.Reallocated = 3; Check(Pdf.Verdict(r) == "NOT FULLY CLEARED", "retired sectors never get a PASS badge"); r.Reallocated = 0;
        r.Reallocated = null; Check(Pdf.Verdict(r) == "NOT CONFIRMED", "no count of retired sectors never gets a PASS badge"); r.Reallocated = 0;
        r.Reallocated = 3; Check(!Text_.Description(r, "").Contains("Fully erased"), "the listing never calls a drive fully erased"); r.Reallocated = 0;
        r.TestResult = "Failed";
        Check(!Text_.Description(r, "").Contains("Tested and working") && Pdf.Verdict(r) == "FAIL", "failed drive is not called working");
        r.TestResult = "Passed"; r.EraseResult = "Failed"; Check(Pdf.Verdict(r) == "FAIL", "failed or stopped erase is FAIL");
        r.EraseResult = "Not run"; Check(Pdf.Verdict(r) == "NOT ERASED", "unerased drive never shows PASS");
        r.EraseResult = "Passed";
        Check(r.IsOtherDrive(Smart.Parse(Json("SERIAL-WXYZ"))), "a different drive in the same dock is noticed");
        var other = new Record(); other.Apply(s); other.EraseResult = "Passed"; other.Verified = 512; other.CheckedDate = "1 Dec 2026 09:00"; other.Mode = Erasure.Purge; other.ForgetResults();
        Check(!other.Erased && other.SmartSerial == "", "its old results are cleared");
        Check(other.Verified == 0 && other.CheckedDate == "" && other.Mode == "", "including the bytes read back and the last check");

        var pdf = Path.Combine(Path.GetTempPath(), "db-report.pdf"); Pdf.Write(pdf, new[] { r, r });
        var raw = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(pdf));
        Check(raw.StartsWith("%PDF-1.4") && raw.Contains("/Count 3"), "PDF has a summary page then one per drive");
        Pdf.Write(pdf, new[] { r });
        var one = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(pdf));
        Check(one.Contains("/Count 1") && !one.Contains("(Summary)"), "a single drive gets a single page");
        Check(one.Contains("Page 1 of 1") && raw.Contains("Page 3 of 3"), "pages are numbered");
        // A certificate has to name the drive, so the full serial belongs on it
        Check(raw.Contains("SERIAL-ABCD"), "the certificate carries the full serial number");
        Check(raw.Contains("Certificate of Erasure") && raw.Contains("NIST SP 800-88 Clear") && raw.Contains(Text_.Tool), "it names the method and the tool");
        Check(Pdf.Number_(r).StartsWith("DB-") && Pdf.Fingerprint(r).Length == 32, "every certificate has a number and a fingerprint");
        var changed = new Record { Model = r.Model, Serial = r.Serial, Size = r.Size, EraseResult = "Passed", TestResult = "Passed", Verified = 1 };
        Check(Pdf.Fingerprint(changed) != Pdf.Fingerprint(r), "the fingerprint changes when the record does");
        Check(!raw.Contains("(?)") && !raw.Contains("?  "), "no character the PDF fonts cannot print");
        Check(Throws<InvalidOperationException>(() => Pdf.Write(pdf + ".x", new Record[0])), "empty export is refused");
        Pdf.Write(pdf, Enumerable.Repeat(r, 40).ToArray());
        Check(File.ReadAllText(pdf, Encoding.GetEncoding(28591)).Contains("more, each on its own page"), "a long summary says how many drives it could not fit");

        // Raw.Pass opens \\.\PhysicalDrive1. Only tests/run.sh points that at a disk image, through the
        // Linux shim. Anywhere else (a Windows build machine) it would be a real disk, so the section is skipped.
        if (Environment.OSVersion.Platform == PlatformID.Unix) Erase();
        else Console.WriteLine("Erase and read-back: skipped, it needs the Linux disk-image shim (tests/run.sh)");

        Console.WriteLine((total - failed) + " of " + total + " passed");
        return failed == 0 ? 0 : 1;
    }

    static void Erase() {
        Console.WriteLine("Erase and read-back (real code, image file in place of a disk)");
        const int size = (9 << 20) + 512; // deliberately not a whole number of 4 MiB chunks
        var image = Path.Combine(Path.GetTempPath(), "db-disk.img"); var junk = new byte[size]; new Random(1).NextBytes(junk); File.WriteAllBytes(image, junk);
        Environment.SetEnvironmentVariable("DB_IMAGE", image);
        Check(Throws<DataFound>(() => Raw.Pass(1, size, Raw.Verify, () => false, (a, b) => { })), "read-back rejects a disk with data on it, as data found");
        Check(Throws<Exception>(() => Raw.Pass(1, 2000L << 30, Raw.Zeros, () => false, (a, b) => { })) && File.ReadAllBytes(image).SequenceEqual(junk), "wrong size: refused, nothing written");
        Check(Throws<OperationCanceledException>(() => Raw.Pass(1, size, Raw.Zeros, () => true, (a, b) => { })), "Stop cancels the pass");
        long last = 0; Raw.Pass(1, size, Raw.Zeros, () => false, (done, all) => last = done);
        var after = File.ReadAllBytes(image);
        Check(last == size && after.Length == size && after.All(x => x == 0), "every byte is zero, including the final part chunk");
        Raw.Pass(1, size, Raw.Verify, () => false, (a, b) => { }); Check(true, "read-back passes on the erased disk");
        using (var f = File.OpenWrite(image)) { f.Position = size - 1; f.WriteByte(1); }
        Check(Throws<Exception>(() => Raw.Pass(1, size, Raw.Verify, () => false, (a, b) => { })), "one stray byte in the last sector is caught");

        // A length that is not a whole number of 8-byte words, to prove the last few bytes are covered
        const int odd = (4 << 20) + 5;
        var ragged = new byte[odd]; new Random(2).NextBytes(ragged); File.WriteAllBytes(image, ragged);
        Check(Raw.Pass(1, odd, Raw.Zeros, () => false, (a, b) => { }) == odd, "the pass reports the whole device length");
        Check(File.ReadAllBytes(image).All(x => x == 0), "an odd-sized device is zeroed to the last byte");
        Raw.Pass(1, odd, Raw.Verify, () => false, (a, b) => { });
        for (int at = odd - 5; at < odd; at++) {
            var spoilt = new byte[odd]; spoilt[at] = 0x5A; File.WriteAllBytes(image, spoilt);
            if (!Throws<Exception>(() => Raw.Pass(1, odd, Raw.Verify, () => false, (a, b) => { }))) { Check(false, "stray byte at " + at + " is caught"); break; }
            if (at == odd - 1) Check(true, "a stray byte anywhere in the ragged tail is caught");
        }
        // Three-pass: random data first, zeros last, and the read-back only accepts zeros
        var three = new byte[odd]; File.WriteAllBytes(image, three);
        Raw.Pass(1, odd, Raw.Random, () => false, (a, b) => { });
        var messy = File.ReadAllBytes(image);
        Check(messy.Length == odd && messy.Count(x => x != 0) > odd / 3, "a random pass really does write random data");
        Check(Throws<Exception>(() => Raw.Pass(1, odd, Raw.Verify, () => false, (a, b) => { })), "random data does not pass the read-back");
        Raw.Pass(1, odd, Raw.Zeros, () => false, (a, b) => { });
        Raw.Pass(1, odd, Raw.Verify, () => false, (a, b) => { });
        Check(File.ReadAllBytes(image).All(x => x == 0), "the last pass leaves the drive zeroed");
        File.Delete(image);
    }
}
