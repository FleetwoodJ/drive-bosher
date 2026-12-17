# Drive Bosher

Windows app that fully erases hard drives, with SMART tests, a health view and PDF reports.

> **Warning: a full erase permanently destroys all data and cannot be undone.** Unplug every drive you do not want erased, back up first, and only erase drives you own or have permission to erase.

**Status: compiles and passes its tests, but has never been run on Windows. Try it on a spare drive first.** [docs/FIRST-WINDOWS-RUN.md](docs/FIRST-WINDOWS-RUN.md) walks through the first run.

## Prerequisites
- Windows 10 or 11, run as administrator
- .NET Framework 4.8 (included in current Windows)
- smartmontools, for SMART tests and health. The app's install button opens the download page, or run `winget install -e --id smartmontools.smartmontools` in an ordinary Command Prompt
- For **Drive sanitise** only: the drive connected straight to SATA. A USB adapter will not pass the command through

These and the warnings are shown once on each new install and must be accepted.

## What it does
- **Full erase**: removes the partitions, writes over every addressable sector, then reads the whole drive back and checks every byte is zero. Three methods, each explained before you choose it:
  - **One pass of zeros** (NIST SP 800-88 Clear), the usual choice
  - **Three passes** (random, random, zeros), only for a contract that demands it
  - **Drive sanitise** (NIST SP 800-88 Purge): ATA Sanitize run by the drive's own firmware, then the same full read-back
- **Check it is empty**: reads a drive back and confirms it is still all zeros, writing nothing
- Quick and full SMART self-tests, and a health view with every SMART attribute
- Drive list split into **Active** (plugged in now) and **Archive** (what you have already done, in folders by erase date), with a running tally of drives erased and an amber dot on any archive day holding a drive that did not finish clean
- **Certificate of erasure** as a PDF, carrying the fields NIST SP 800-88 Rev. 2 recommends: device, method, verification, result, the tool and its version, a certificate number, a fingerprint of the record, and a line for you and the client to sign
- eBay title and description built from the drive's own readings
- A plain verdict per drive: **Safe to pass on**, **Not fully cleared** with the reason, or **Cannot say for certain** when the drive does not report how many sectors it has retired
- Light and dark themes, four accent colours (indigo, teal, magenta, graphite), a settings sheet, tooltips and a help sheet
- Green means passed, amber a warning, red failed or dangerous. The accent colours on offer stay clear of all three
- Temperature watched during an erase: amber at 50 °C, red at 60 °C
- Sound and a flashing taskbar button when a job finishes
- Windows is asked not to restart or shut down while a job runs
- **Check this PC**, under **Help**: a one-click report of everything the app depends on
- Version shown in the window title and at the foot of the drive list

## Screenshots

These show the app's demo mode (`DriveBosher.exe --demo`). Every drive, serial number and reading in them is made up, and no real disk was touched.

![A drive being erased: progress ring, stages and temperature warning](docs/screenshots/erasing.png)

| Safe to pass on | Not fully cleared |
|---|---|
| ![An erased drive with no retired sectors, marked Safe to pass on](docs/screenshots/safe-to-pass-on.png) | ![An erased drive with 12 retired sectors, marked Not fully cleared](docs/screenshots/not-fully-cleared.png) |

| Warnings shown on first launch | Certificate of erasure |
|---|---|
| ![The warnings shown before first use](docs/screenshots/welcome.png) | ![A one-page certificate of erasure for a demo drive](docs/screenshots/certificate.png) |

## How complete the erase is
The default method is one pass of zeros over every sector the drive will let Windows address, followed by a full read-back. For a modern hard drive that is what NIST SP 800-88 calls **Clear**, and a single verified pass is enough: no software can recover what was there.

Three things that pass cannot reach, on any tool that works by overwriting:
- **Sectors the drive has remapped.** Once a drive retires a bad sector it is replaced by a spare, and the old one can no longer be addressed.
- **Hidden areas (HPA or DCO).** These hide sectors from Windows. Drive Bosher asks smartctl and warns if it reports one, but smartctl does not always detect them. Retail NAS and desktop drives rarely have one; laptop drives with a recovery partition sometimes do.
- **Solid state drives.** Wear levelling means an overwrite does not touch every flash cell. Use the drive's own secure erase for an SSD.

**So the app checks all three and tells you which you have.** A drive that reports no retired sectors and no hidden area has nowhere for data to hide, so a verified overwrite really did cover everything: the app says *Safe to pass on*. A drive that has retired even one sector, or an SSD or NVMe drive that was overwritten rather than sanitised, says *Not fully cleared*, and the advice is to destroy it rather than pass it on. A drive that does not report how many sectors it has retired gives the app nothing to check, so it says *Cannot say for certain*. The certificate carries the same verdict, the sector counts behind it, and the number of bytes confirmed to read back as zeros.

If a drive held client data and you need more than Clear, the standard calls for **Purge**: a sanitise run by the drive's own firmware, which reaches retired sectors and hidden areas. Choose **Drive sanitise** for this. Drive Bosher sends ATA Sanitize (overwrite), waits for the drive to report it has finished, then reads the whole drive back as usual; a drive that passes is *Safe to pass on*. It needs a direct SATA connection, cannot be stopped once it starts, and **has never been tested on real hardware**, so try it on a spare drive first.

## Safety
- System, boot, page file and app drives are never listed
- Erasing needs a backup tick box and `ERASE` followed by the last four characters of the serial typed in
- The drive's identity is rechecked before the partitions go, and again before each pass
- A stopped or failed erase is recorded as failed, never as passed
- Windows tools are started by full path, `smartctl` is only loaded from Program Files, and the app never runs an installer itself: it runs as administrator, so the install button opens the download page instead
- Serial numbers are masked on screen, in logs and in file names. They appear in full only on the certificate, where the drive has to be identifiable, and in the health view if you tick **Show full serial number**

## Where things are kept
`Documents\DriveBosher` holds `Results` (what the app knows about each drive), `Logs`, `Exports` and, if the app ever crashes, `crash.log`. Removing a drive from the archive deletes its results and log; exported PDFs are kept.

The app is not code signed, so keep it in a folder only administrators can write to, such as under Program Files.

## Build and test
`sh build.sh` (Mono `mcs`). `sh tests/run.sh` (Mono and gcc; touches no real disk). `DriveBosher.exe --demo` shows sample data; add `--light` for the light theme, `--demo-bare` for no drives plugged in, or `--scale=1.25` to check high-DPI layout.

## Licence and disclaimer
Copyright (c) 2026 Joseph F. All rights reserved. See [LICENSE](LICENSE).

Drive Bosher comes with no warranty. It permanently destroys data, and you use it at your own risk. Its certificate records what the app did and what the drive reported; it is not a guarantee that data cannot be recovered by any means.

The erase methods follow NIST SP 800-88. Drive Bosher is not certified or endorsed by NIST or any other body.

smartmontools is a separate program, licensed under the GPL, and is not included. eBay is a trademark of eBay Inc. Windows is a trademark of Microsoft Corporation. Drive Bosher is not affiliated with or endorsed by either.
