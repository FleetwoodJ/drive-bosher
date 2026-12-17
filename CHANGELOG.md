# Changelog

## Unreleased

- Check this PC named Windows 10 and 11 as "Windows NT 6.2", which is Windows 8, and flagged
  it as out of date. Windows gives that answer to any program without a compatibility
  manifest. The app now asks Windows for its real version, and names it: "Windows 11, version
  10.0, build 26100". The crash log uses the same name. Found when the app was first run on
  Windows, in GitHub's automated checks. 115 automated tests pass
- Drive sanitise and the hidden-area check can now work through a USB adapter. When Windows
  will not send ATA commands to a drive, which is always the case over USB, the app sends them
  again the way smartctl reads SMART over USB (SCSI/ATA Translation), for the adapter's chip to
  pass on. Whether that works depends on the chip. If the adapter blocks a command, or garbles
  the reply, the app behaves as before: hidden areas are *Not checked* and Drive sanitise stops
  before anything is written. A garbled reply is never read as a pass. Not yet tried on real
  hardware
- The hidden-area check now also refuses answers that do not add up: a drive's identity data
  with a bad checksum, a size that does not match what Windows sees, or a native size smaller
  than the size it reports. Any of these mark hidden areas *Not checked*

## 1.3 — 17 December 2026

A licence and no-warranty notice, a safer verdict for drives unplugged since their erase, and
a check for new versions. 111 automated tests pass.

- A licence file and a no-warranty notice. The README now says the erase methods follow NIST
  SP 800-88 but the app is not certified or endorsed by NIST, and names eBay and Windows as
  their owners' trademarks
- The welcome screen says the app comes with no warranty. The certificate footer says it records
  what was done and what the drive reported, follows NIST SP 800-88 without being certified or
  endorsed by NIST, and is not a warranty
- An erased drive that has been unplugged or switched off since is no longer vouched for. Its
  power-cycle count is noted when the erase passes; if it has gone up when the drive comes back,
  the verdict becomes *Cannot say for certain* until **Check it is empty** confirms it is still
  blank, because it could have been used somewhere else in between
- The Install Smart Monitoring Tools button opens the smartmontools download page instead of
  running winget. The app runs as administrator, and winget lives in a folder the signed-in user
  can change, so there was a moment between checking it and running it when it could have been
  swapped. The WinVerifyTrust check, which had never run, is gone with it, and so is the Package
  manager row in Check this PC
- When the app opens it asks GitHub, in the background, whether a newer version has been
  released. If so, "Version 1.3 is out" appears next to the version number, and a click opens
  the download page. Nothing is downloaded or installed, nothing about the PC or its drives is
  sent, and offline it says nothing. Turn it off in Settings. It cannot see releases while the
  repository is private

## 1.2 — 17 December 2026

Look and feel, and a redesigned certificate. Nothing about how a drive is erased or checked
has changed. 94 automated tests pass.

- A drive that is *Not fully cleared* no longer shows a big green PASSED and a tick. The top
  card now says ERASED, and the ring, icon and sidebar badge take the verdict's colour: red for
  *Not fully cleared*, amber for *Cannot say for certain*, green only for *Safe to pass on*
- The top card grows to fit the verdict, so the explanation is never cut off at larger scaling
- The Activity panel shows only the selected drive's lines, a job's start reads as a heading
  ("Full erase started") instead of `=== ERASING`, and an empty panel says so
- Refresh and Export all share one row at the bottom of the sidebar, leaving more room for the list
- The amber dot on an archive folder explains itself when you point at it
- Labels inside Settings and the eBay listing use plain capitals; letter-spaced capitals are kept
  for section headers. The Health window's tiles match the main window's
- Settings: the warm and hot temperatures are two labelled boxes, lined up with the rest
- Every dialog has the same space above its buttons, and the Health window has a Close button
- The help button is labelled Help
- British spelling: Drive sanitise
- eBay listing: the postage row has a parcel icon, the description box shows a scroll bar, and a
  reading the drive did not give is left out instead of printed as a dash

### Certificate, report and tooltips
- The certificate and summary report use the app's own icon, put the verdict at the top, and
  match the app's headings. The summary shows how many drives were erased, are safe to pass on,
  and need a look. A report for an unerased drive no longer prints an erase method
- Missing readings on the certificate say "Not read" instead of a dash
- Hovering a greyed-out Write listing or PDF report says why it is greyed out
- Tooltips on Install Smart Monitoring Tools, Refresh and Export all; a help entry on USB docks

## 1.1 — 17 December 2026

Fixes found reading the code before the first Windows run. 94 automated tests pass.

- Drive sanitize: the drive's progress and finished state are now read from the registers the
  ATA standard puts them in. Before, the erase would most likely have hung or ended early. A
  sanitize the drive reports as failed, or a drive that stops answering, is now recorded as failed
- Drive sanitize: the failure-mode bit is no longer set on the command
- An overwritten SSD or NVMe drive is now *Not fully cleared*, never *Safe to pass on*
- A drive whose SMART gives no count of retired sectors is now *Cannot say for certain*
- The certificate badge no longer says PASS when the verdict is *Not fully cleared*
- Bytes confirmed zero and the last check are cleared when a new erase starts, when a drive is
  reused, and when a different drive turns up in the same dock, so old results never vouch for it
- Check it is empty that finds data on a drive recorded as erased now takes that erase off the record
- Serial numbers are masked in the saved results and log file names, and on the erase confirmation
- The certificate's fingerprint covers the erase method
- The summary page of Export all says how many drives it could not fit
- The drive card says what is being written: random data, zeros, or the drive sanitizing
- The help sheet no longer says the PDF masks the serial number

### Help and wording
- The Full erase tooltip and help no longer say it always writes zeros: it uses the method you pick
- The help sheet explains which erase method to choose, and what *Cannot say for certain* means
- *Safe to pass on* and *Not fully cleared* in the help now account for Drive sanitize
- Stop asks the right question for the job: a stopped SMART test or check is not called a failed erase
- The certificate badge reads NOT CONFIRMED, never PASS, when the verdict is *Cannot say for certain*
- A sanitized drive's certificate no longer lists the limits of overwriting; the summary page no
  longer claims every drive had one pass of zeros. Long method and limits lines now wrap instead
  of running off the page
- The eBay description says "Erased", not "Fully erased", so it never claims more than the verdict
- The help button's tooltip mentions Check this PC; the empty drive list names the Refresh drives button

### Security
- Windows DLLs are loaded from System32 only, so a DLL planted next to the exe is never used
- A smartctl that hangs is stopped after two minutes instead of holding a job for ever
- A serial, model or firmware string containing "HPA" or "DCO" no longer trips the hidden-area warning

### Hidden areas
- The drive itself is now asked whether it hides sectors from Windows: its reported size, its native
  size and its factory size are compared, which finds a Host Protected Area or a Device
  Configuration Overlay. The commands only read; nothing is changed on the drive. **Never tested on
  real hardware**, and it needs a direct SATA connection, like Drive sanitize
- When the drive cannot be asked (most USB adapters, NVMe), the certificate says *Not checked*
  instead of *None found*, and the verdict text says hidden areas were not checked

## 1.0 — 17 December 2026

First version. Compiles clean and passes 64 automated tests, including the real erase and
read-back code exercised against a disk image. **Never yet run on Windows.**

### Erasing
- Full erase: removes the partitions, writes over every sector Windows can address, then reads
  the whole drive back and checks every byte is zero
- Three methods, each explained in the dialog before it is chosen: one pass of zeros
  (NIST SP 800-88 Clear), three passes (random, random, zeros), or ATA Sanitize run by the
  drive's own firmware (NIST SP 800-88 Purge)
- Check it is empty: reads a drive and confirms it is still all zeros, writing nothing
- A stopped or failed erase is recorded as failed, never as passed
- Temperature watched during an erase, Windows asked not to restart, sound and taskbar flash
  when a job finishes

### Knowing it worked
- A verdict per drive: Safe to pass on, or Not fully cleared with the reason
- Certificate of erasure as a PDF on the NIST SP 800-88 Rev. 2 template, with a certificate
  number, a fingerprint of the record, the byte count confirmed zero, and a line to sign
- Quick and full SMART self-tests, and a health view with every attribute

### Day to day
- Version shown in the window title and at the foot of the drive list
- Drive list: an empty state when nothing is plugged in, a running tally of drives
  erased and total capacity, and an amber dot on any archive day holding a drive
  that did not finish clean
- Drive list split into Active and Archive, the archive in folders by erase date
- eBay listing builder: title, description, full item specifics, postage and quantity
- Light and dark themes, four accent colours, settings, tooltips and a help sheet
- Check this PC: a one-click report of everything the app depends on
- Crash log written to Documents\DriveBosher\crash.log

### Security
- winget is run only when Windows itself validates its Authenticode signature against
  the file's current contents (WinVerifyTrust) and the publisher is Microsoft
- No user-controlled text ever reaches a command line; diskpart is driven on standard input
- Serial numbers are masked on screen, in logs and in file names, and shown in full
  only on the certificate, where the drive must be identifiable
