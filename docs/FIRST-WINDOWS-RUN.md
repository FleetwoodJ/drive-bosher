# First Windows Run

A step-by-step guide to the first time Drive Bosher runs on real Windows and real drives.
Each step only uses what the step before has proved works. Stop at the first step that goes
wrong, keep the evidence listed under it, and fix that before going on.

| Step | What it proves | Touches a drive? | Time |
|---|---|---|---|
| 1. Check this PC | The app starts, has admin rights, can see drives and save files | No | 5 minutes |
| 2. Demo mode | Every screen draws properly on this PC's display | No | 10 minutes |
| 3. Check it is empty | The app can read a whole drive, and catches data when it finds it | Reads only | Minutes to hours |
| 4. A real Clear | Writing, reading back, stopping, the verdict and the certificate | Erases one spare drive | Hours |
| 5. ATA Sanitize | The drive's own firmware erase, over direct SATA | Erases one sacrificial drive | Hours |
| 6. Your USB adapter | Whether the hidden-area check and Drive sanitise work through it | Reads, then erases the step 5 drive | Hours |


## BEFORE YOU START

- **Use v1.1 or later.** Download `DriveBosher.zip` from the v1.1 release, or run
  `sh build.sh`. v1.0 does not have the fixes to sanitise, the verdicts and serial masking.
  The window title should read **Drive Bosher 1.1**.
- **Put the exe somewhere only administrators can write to**, such as
  `C:\Program Files\DriveBosher\`. It runs elevated and is unsigned.
- **Have two spare hard drives** (not SSDs): a small one you do not mind erasing (250–500 GB
  keeps step 4 short), and for step 5 a SATA drive you are prepared to lose. Put a few ordinary files on
  the step 4 drive first so there is something to find.
- **Unplug every drive you are not testing.** The app hides the system drive, but do not rely
  on that being right on its first run.
- **Install smartmontools** if you want SMART and the verdict: `winget install -e --id
  smartmontools.smartmontools`, or use the app's own button in step 1.
- **Have CrystalDiskInfo to hand** for cross-checking the health readings in step 4.

What you will see on launch, and what it means:

- **"Windows protected your PC"** (SmartScreen). Expected, because the exe is not signed.
  Click **More info**, then **Run anyway**.
- **A UAC prompt.** Expected. The app relaunches itself as administrator. If you say No you
  get "Drive Bosher needs to run as administrator." and it closes.
- **"Before you use Drive Bosher"**, the warnings sheet. Expected once per install. Tick the
  box and press Continue.

If the app ever vanishes or shows **"Something went wrong"**, the full detail is in
`Documents\DriveBosher\crash.log`. Keep that file; it is the most useful thing you can send back.


## 1. CHECK THIS PC

**Goal:** prove the app runs and has everything it needs, before any drive is involved.

1. Unplug every spare drive, so only the system drive is connected.
2. Start `DriveBosher.exe` (not in demo mode) and accept the prompts above.
3. Press **Help** at the top right, then **Check this PC**.
4. Press **Copy report** and paste the text somewhere safe. Keep it with your notes.

**What good looks like:** every row green, or amber only where noted.

| Row | Good | Amber is fine if… | Red means |
|---|---|---|---|
| Windows | `Microsoft Windows NT 10.0…  (64-bit)` | – | Older than Windows 10 |
| Runtime | `CLR 4.0.30319.42000, 64-bit process` | – | – (a 4.0.30319 number is right for .NET 4.8) |
| Administrator | Yes | – | The app did not elevate. Nothing else will work |
| Display scale | Your scale, e.g. `125%  (120 dpi)` | – | – |
| Drive list (WMI) | `1 disk(s) visible to Windows` | – | Storage WMI is unavailable; no drives will ever be listed |
| smartmontools | `C:\Program Files\smartmontools\bin\smartctl.exe` | Not installed yet | – |
| Saved results | `C:\Users\…\Documents\DriveBosher` | – | The app cannot save results, logs or certificates |

**Also look at the main window:**

- The drive list should say **No drive plugged in**, and the subtitle under the title should
  read something like `0 plugged in, 1 locked`. The 1 locked is your system drive, hidden
  on purpose. If the system drive appears as a card, **stop**: the drive safety filter is not
  working on this PC.
- If smartmontools is missing, press **Install Smart Monitoring Tools**. It opens the
  smartmontools download page rather than installing anything itself, because the app runs as
  administrator. Install it, choose **Refresh**, then run Check this PC again.

**What failure looks like:**

- A row reading `Failed: …` in red. The text after `Failed:` is the Windows error. Copy the
  report.
- The subtitle says `Could not list drives: …`. The drive query itself failed.
- A crash on launch. Look in `crash.log`.


## 2. DEMO MODE

**Goal:** see every screen on this PC's real display and fonts, with no hardware involved.

Close the app, then run from a command prompt in the exe's folder:

```
DriveBosher.exe --demo
```

The title should read **Drive Bosher 1.1 (demo data)**. Demo mode does not ask for admin.

Go through each of these and compare it with the renders you have already approved:

- Click each drive card in turn: the detail pane, the verdict line and the ring.
- **Full erase** on any card: the confirmation sheet and the three methods. (In demo it goes
  no further.)
- **Health details**, **PDF report**, **Write listing**, the settings sheet, the help sheet.
- Toggle light and dark.
- Close and run again with `--scale=1.5` and with `--light`.

**What good looks like:** it matches the Linux renders. Text is crisp, nothing is clipped,
spacing is the same as on the renders.

**What failure looks like:**

- Text cut off or overlapping. Most likely at your real display scale, because Windows
  measures fonts slightly differently from Mono. Take a screenshot (Win + Shift + S) and note
  the scale from step 1.
- Blurry text. Windows is stretching the window instead of the app scaling itself.
- Pressing a button gives an error rather than "Demo mode: no drives are touched."

None of these stop you going on to step 3, but note them.


## 3. CHECK IT IS EMPTY, ON A SPARE DRIVE

**Goal:** prove the app can read a whole real drive, and that it catches data. This step
writes nothing.

1. Plug in the step 4 drive, the one with a few files on it. A USB dock is fine here.
2. Press **Refresh**. It should appear as a card, showing `Disk N` and the serial
   masked as `****1234`. Its letter (e.g. `E:`) should show in the detail line.
3. If smartmontools is installed, wait for the card to finish **READING**, then open
   **Health details** and compare model, hours, temperature, reallocated and pending sectors with
   CrystalDiskInfo. They should agree.
4. Press **Check it is empty**, and confirm.

**What good looks like:** it fails almost at once. The drive has files on it, so the
activity log should say `ERROR: Data still present near byte …` and a red **Something went
wrong** note appears. **That is the right answer.** It proves the read works and the check
catches data.

**What failure looks like:**

- **It runs on and reports "Drive is empty".** The drive genuinely had files on it, so the
  check is not reading what it should. **Stop here.** Do not erase anything until this is
  understood.
- `ERROR: Disk size does not match the selected drive.` Windows reports two different sizes
  for the same drive. Note the drive model and whether it was on USB or SATA.
- `ERROR: Read error at byte 0: …`. The raw read was refused. Note the Windows message.
- `ERROR: This disk has changed or is locked. Click Refresh.` The drive identity
  check did not match. Refresh and try once more; if it repeats, note it.

**Optional, for confidence:** if you have a factory-new drive, Check it is empty on that
should pass after a full read, with a log line like `Checked 500,107,862,016 bytes … every
one a zero`.


## 4. A REAL CLEAR

**Goal:** a full erase of one spare drive, end to end, plus proof that a stopped erase is
recorded as failed. Use the small drive from step 3.

### 4a. Stop one deliberately

1. Press **Full erase**. The sheet should show the serial masked, as `Serial ****1234`.
   Choose **One pass of zeros**. Tick the backup box and type `ERASE` and the last four
   characters of the serial.
2. Watch the log: `Removing the partitions.`, then `Writing zeros`. The card should read
   **WRITING ZEROS**. The drive's letter should disappear from Explorer.
3. After a minute, press **Stop**.

**Good:** the log says `ERASING stopped by user`, and the verdict reads **Not erased: the
erase failed**. Never "Passed", never "Safe to pass on".
**Failure:** anything that reads as passed after a stop. **Stop here**; this breaks the first
rule of the app.

### 4b. The full Clear

1. Press **Full erase** again, same method, and let it run.
2. While it writes, glance at the speed. A hard drive should show roughly 100–250 MB/s
   on direct SATA or USB 3. Single figures usually mean a USB 2 port.
3. Leave it. It takes about twice as long as writing the drive once (write, then read back).
   Windows will not sleep or restart while it runs.

If Windows pops up **"You need to format the disk"** or Disk Management offers to
**initialise** it, cancel. Do not let anything write to the drive while the app works.

**What good looks like, at the end:**

- A green **Erase finished** note and a sound.
- Log lines: `Writing zeros`, `Reading back`, `Read-back checked … bytes (…): every one a
  zero`, `Erase passed: NIST SP 800-88 Clear, then read back as zeros`.
- The byte count matches the drive's real size.
- The verdict is **Safe to pass on**, if SMART shows 0 reallocated and 0 pending sectors and
  no hidden area. If it shows any, it should say **Not fully cleared** with the reason. If
  smartmontools is not installed, or the drive does not report a reallocated count,
  **Cannot say for certain**. Any of the three is correct if it matches what the drive
  reports. Check the counts against CrystalDiskInfo.
- If the drive turns out to be an SSD, the verdict must be **Not fully cleared**, whatever
  SMART says.

**Then check the outputs:**

1. Press **Check it is empty**. It should now pass, as a second, independent read.
2. Press **PDF report**. Open the certificate and check: model, full serial (it is meant to
   be in full here), size, method, bytes verified, the verdict, today's date, a certificate
   number. The badge reads **PASS** only if a SMART test has also passed and
   the verdict is Safe to pass on.
3. Open `Documents\DriveBosher\Logs` and the `Results` folder. File names should look like
   `WDC_WD5000AAKX-00ERMA0_1234_9f3a07c2.log`: the model, the last four of the serial and a short
   code, never the whole serial. Inside the log the serial should only appear masked.
4. Open Disk Management. The drive should show as not initialised, with no partitions.

**What failure looks like:**

- `ERROR: Could not remove the partitions: …` followed by diskpart's own output. Nothing
  has been overwritten yet. Copy the output.
- `ERROR: Write error at byte 0: Access is denied`. Windows still had a volume open on the
  drive. Note whether anything (Explorer, antivirus, backup software) was looking at it.
- `ERROR: Write error at byte N` or `Read error at byte N` partway through. Could be the
  drive or the cable. Run a **Quick SMART test** and compare with CrystalDiskInfo.
- `ERROR: Data still present near byte N` in the read-back. The write did not land. **Stop
  here**; this is the most serious failure there is.
- The verdict says **Safe to pass on** when CrystalDiskInfo shows retired or pending sectors,
  or the drive is an SSD. **Stop here.**
- Any outcome other than "Passed" that still shows as passed anywhere: card, PDF or archive.


## 5. ATA SANITIZE, OVER DIRECT SATA

This is the first time the sanitise code will talk to a real drive. The way it reads the
drive's progress was fixed in v1.1 to match the ATA standard, so do not use v1.0 for this. It still has only been checked on paper.

**Set up:**

1. Use a SATA drive you are prepared to lose. Connect it **straight to a motherboard SATA
   port**. Do it over SATA first, even if you normally use a USB adapter, so a problem with
   the adapter cannot be mistaken for a problem with the drive or the app. Step 6 tries the
   adapter.
2. In the BIOS, the SATA mode should be **AHCI**, not RAID or Intel RST.
3. Fully power on from cold. If the drive has been through a sleep, that is fine too: a
   sleep and wake often clears a BIOS freeze.
4. Press **Refresh**. In Device Manager, the drive should sit under the SATA AHCI
   controller, not under USB.

**Run it:**

1. **Full erase**, choose **Drive sanitise**, confirm as before.
2. The first thing the app does is ask the drive whether it supports SANITIZE. This happens
   **before** the partitions are removed, so if it fails here nothing has been erased.

**What failure looks like at the support check** (nothing is erased; the verdict will still
read "Not erased: the erase failed", which is correct):

- `This drive cannot be sanitised here: the drive or its adapter refused the SANITIZE
  command (…)`. Windows or the adapter would not pass the command. Check it is on a
  motherboard port in AHCI mode. If it is, Windows itself may be blocking the command; note
  the message in brackets.
- `This drive cannot be sanitised here: the drive reported an error for SANITIZE STATUS`.
  The drive does not support SANITIZE. Many consumer hard drives do not. Try another model.

**What failure looks like once it starts:**

- `The drive refused SANITIZE. It may be frozen by the BIOS…`. Put the PC to sleep, wake
  it, and try again.
- `The drive would not start SANITIZE: …`. The partitions are already gone at this point,
  so the drive is blank to Windows but not erased. Finish it with a Clear.
- `The drive reports the sanitise failed, and it may now refuse reads and writes…`. The drive
  itself says it did not finish. Try Drive sanitise once more. If that is refused too, the
  drive should be destroyed, not sold.
- `The drive stopped answering while it sanitised…`. The app gave up watching after a minute
  with no reply, but the drive may still be working. See **If it seems stuck** below.

**What good looks like:**

- Log: `Asking the drive to sanitise itself (ATA SANITIZE OVERWRITE)`, then the card reads
  **SANITISING** and the bar moves slowly and steadily for about as long as one write pass
  would take. It cannot be stopped, and the app says so.
- Then `The drive reports the sanitise finished without error`, `Reading back`, and
  `Read-back checked … every one a zero`.
- Verdict **Safe to pass on**, with the Purge wording, and the certificate shows **NIST SP
  800-88 Purge (ATA Sanitize)**.
- Run **Check it is empty** afterwards as an independent second read.

**If it seems stuck:** if the bar has not moved for well over the expected time, or the app
says the drive stopped answering, do not unplug the drive. A drive that loses power
mid-sanitise resumes when it next powers on and refuses reads until it finishes. Leave the
PC on for another hour or two (close the app from Task Manager if it is still waiting), then
run **Check it is empty** on that drive. Note how long it ran and what the bar showed.

**Things this step will tell us for the first time,** worth writing down whatever happens:
whether Windows passes SANITIZE through at all on a motherboard port, how long the drive took
against the estimate on the confirmation sheet, and whether the bar moved smoothly.


## 6. YOUR USB ADAPTER

The app sends the hidden-area questions and SANITIZE straight to the drive when it can. When
Windows will not do that, which is always the case over USB, it sends them again wrapped in a
standard SCSI command (ATA PASS-THROUGH, the same route smartctl uses to read SMART over USB)
for the adapter's bridge chip to unwrap. Whether that works depends on the chip, so this step
finds out. Use the step 5 drive, so you already know the drive itself is fine.

**Find out which chip the adapter has** (Wavlink do not publish it). Plug the adapter in with
a drive attached, open Device Manager, find the drive under **Disk drives**, then
**Properties → Details → Hardware Ids**. Note the first line, or the `VID_` part of the
matching entry under **Universal Serial Bus controllers → USB Attached SCSI (UAS) Mass
Storage Device** (or USB Mass Storage Device):
`VID_152D` is JMicron, `VID_174C` is ASMedia, `VID_2109` is VIA, `VID_0BDA` is Realtek.
Also note whether it shows as **UAS**.

**Run it:**

1. With the drive in the adapter, press **Check it is empty**. Afterwards the log says either
   `No hidden area: the drive shows Windows every sector it has`, which means the adapter
   passed the questions through, or `Hidden areas not checked: …` with the reason.
2. If you set a hidden area on purpose (`hdparm -N` on Linux), it should say `WARNING: the
   drive reports a HPA`, exactly as it did over SATA. If it says no hidden area on a drive
   you know has one, **stop here** and send the log: that would be a false all-clear.
3. **Full erase**, choose **Drive sanitise**. The support check comes first, before anything
   is written. If the adapter blocks the command it stops there with
   `This drive cannot be sanitised here: the drive or its adapter refused the SANITIZE
   command (the USB adapter does not pass this command through to the drive)`, or
   `… so the sanitise could not be followed`. Either is a safe outcome, not a fault.
4. If it starts, watch that the bar moves as it did over SATA.

**Known adapter quirks:**

- Some bridge chips block SANITIZE, or DEVICE CONFIGURATION IDENTIFY (used for the DCO
  check), while passing everything else. The app then says why and carries on as before.
- Some adapters, this Wavlink included, put the drive to sleep after a few minutes with no
  activity. The app asks the drive for its progress every five seconds, which should keep
  it awake. Note it if the drive spins down or the app says it stopped answering.
- Some adapters drop off USB during a long, silent command. A drive that loses its
  connection mid-sanitise carries on, and one that loses power resumes when it next powers
  on. Follow **If it seems stuck** in step 5. Do not unplug the adapter's power.
- If the adapter garbles a reply, the app treats it as no answer: hidden areas are marked
  **Not checked** and Drive sanitise is not run. It never turns a garbled reply into a pass.

**Write down:** the `VID_` and `PID_`, whether it showed as UAS, and what each of the three
log lines above said.


## WHAT TO SEND BACK AFTER EACH STEP

- The copied **Check this PC** report (step 1).
- Screenshots of anything that looks wrong, with the display scale.
- The drive's log from `Documents\DriveBosher\Logs`, which has the serial masked.
- `Documents\DriveBosher\crash.log`, if it exists.
- For steps 4 to 6, the PDF certificate, so the wording can be checked against what happened.
