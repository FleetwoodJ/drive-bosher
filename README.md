# Drive Bosher

Windows app that fully erases hard drives, with SMART tests, a health view and PDF reports.

> **Warning: a full erase permanently destroys all data and cannot be undone.** Unplug every drive you do not want erased, back up first, and only erase drives you own or have permission to erase.

**Status: compiles and passes its tests, but has never been run on Windows. Try it on a spare drive first.**

## Prerequisites
- Windows 10 or 11, run as administrator
- .NET Framework 4.8 (included in current Windows)
- smartmontools, for SMART tests and health. The app has an install button, or run `winget install -e --id smartmontools.smartmontools`
- Windows Package Manager and internet access, for that button

These and the warnings are shown once on each new install and must be accepted.

## What it does
- **Full erase**: removes the partitions, writes zeros to every addressable sector, then reads the whole drive back and checks every byte is zero
- Quick and full SMART self-tests, and a health view with every SMART attribute
- Drive list split into **Active** (plugged in now) and **Archive** (what you have already done, in folders by erase date)
- **Certificate of erasure** as a PDF, on the NIST SP 800-88 Rev. 2 template: device, method, verification, result, the tool and its version, a certificate number, a fingerprint of the record, and a line for you and the client to sign
- eBay title and description built from the drive's own readings
- A plain verdict per drive: **Safe to pass on**, or **Not fully cleared** with the reason
- Light and dark themes, seven accent colours, a settings sheet, tooltips and a help sheet
- A job in progress is always blue, whatever the accent, so it is never mistaken for a finished one. Green means passed, amber means a warning, red means failed or dangerous, and the accent is never any of them
- Temperature watched during an erase: amber at 50 °C, red at 60 °C
- Sound and a flashing taskbar button when a job finishes
- Windows is asked not to restart or shut down while a job runs

## How complete the erase is
The method is one pass of zeros over every sector the drive will let Windows address, followed by a full read-back. For a modern hard drive that is what NIST SP 800-88 calls **Clear**, and a single verified pass is enough: no software can recover what was there.

Three things that pass cannot reach, on any tool that works this way:
- **Sectors the drive has remapped.** Once a drive retires a bad sector it is replaced by a spare, and the old one can no longer be addressed.
- **Hidden areas (HPA or DCO).** These hide sectors from Windows. Drive Bosher asks smartctl and warns if it reports one, but smartctl does not always detect them. Retail NAS and desktop drives rarely have one; laptop drives with a recovery partition sometimes do.
- **Solid state drives.** Wear levelling means an overwrite does not touch every flash cell. Use the drive's own secure erase for an SSD.

**So the app checks all three and tells you which you have.** A drive that reports no retired sectors and no hidden area has nowhere for data to hide, so a verified overwrite really did cover everything: the app says *Safe to pass on*. A drive that has retired even one sector says *Not fully cleared*, and the advice is to destroy it rather than pass it on. The certificate carries the same verdict, the sector counts behind it, and the number of bytes confirmed to read back as zeros.

If a drive held client data and you need more than Clear, the standard calls for **Purge**: ATA Sanitize or Secure Erase, run by the drive's own firmware, which reaches retired sectors and hidden areas. Drive Bosher does not issue those commands. Use ShredOS/nwipe or the manufacturer's tool over a direct SATA connection, then use **Check it is empty** here as an independent second opinion and for the certificate.

## Safety
- System, boot, page file and app drives are never listed
- Erasing needs a backup tick box and the last four characters of the serial typed in
- The drive's identity is rechecked before the partitions go, and again before each pass
- A stopped or failed erase is recorded as failed, never as passed
- Windows tools are started by full path, `smartctl` is only loaded from Program Files, and the installer only runs a copy of winget that Microsoft signed
- Serial numbers are masked everywhere except the health view, which has a button to show the full one

## Where things are kept
`Documents\DriveBosher` holds `Results` (what the app knows about each drive), `Logs` and `Exports`. Removing a drive from the archive deletes its results and log; exported PDFs are kept.

The app is not code signed, so keep it in a folder only administrators can write to, such as under Program Files.

## Build and test
`sh build.sh` (Mono `mcs`). `sh tests/run.sh` (Mono and gcc; touches no real disk). `DriveBosher.exe --demo` shows sample data; add `--light` for the light theme.
