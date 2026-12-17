# Drive Bosher

A Windows desktop app that fully erases hard drives, runs SMART tests, and issues a
certificate of erasure. Written for Joseph, who refurbishes and resells drives and needs
to be able to say honestly that nothing on a drive can be recovered.

**Status: never yet run on Joseph's hardware.** It compiles clean, 143 automated tests pass,
and on every push GitHub's Windows machine erases and reads back a virtual disk with the
app's own code and opens the app (see CI below). No part of it has run against a real drive.
The first run on his own PC is the next milestone.

## Build and test

Built on Linux/macOS with Mono's C# compiler, targeting .NET Framework 4.8 so the exe runs
on stock Windows with nothing to install.

```sh
sh build.sh        # produces DriveBosher.exe
sh tests/run.sh    # 143 tests, must all pass before a commit
```

Needs `mono` (`brew install mono` on macOS). There is no .NET SDK dependency and no
project file — `build.sh` is a single `mcs` invocation listing every source file. **A new
.cs file must be added to both `build.sh` and `tests/run.sh`.**

GitHub Actions (`.github/workflows/ci.yml`) runs both on every push to main and every PR:
the full suite on Linux under Mono, and on Windows a build with Microsoft's compiler plus
every test except erase and read-back (which needs the Linux disk-image shim; on Windows it
would open a real disk). The Windows job then attaches a 256 MB VHD, formats it and fills it
with a file, and `tests/WindowsDisk.cs` runs the app's own drive list, diskpart clean, Clear,
three-pass and read-back against it with real kernel32. It checks before every write that the
disk is still that VHD, and refuses to run outside GitHub Actions. Last, the exe is opened in
demo mode, at first run and with real drives, and screenshots are kept as a download.
`WindowsDisk.cs` is compiled only by CI, so it is not in `build.sh` or `tests/run.sh`. A VHD
can't test SMART, Drive sanitise or hidden areas. Changes to `.md` files and `docs/` alone
don't trigger CI.

### Seeing the UI without Windows

The app runs under Mono on a virtual X display, which is how every design decision so far
has been reviewed:

```sh
Xvfb :99 -screen 0 1600x1100x24 &
DISPLAY=:99 mono DriveBosher.exe --demo --still &
DISPLAY=:99 import -window root shot.png
```

Switches: `--demo` (fake drives, touches no hardware), `--still` (no animation),
`--light`, `--scale=1.25`, `--demo-bare` (no drive plugged in), `--select=N`,
`--method=N`, `--demo-listing`, `--demo-check`, `--demo-update` (shows the new-version link).

## How the code is laid out

| File | What's in it |
|---|---|
| `App.cs` | `MainForm`, the sidebar, every job (test, erase, verify), raw disk I/O in `Raw`, diskpart, smartctl, crash handler |
| `Ata.cs` | ATA Sanitize and the HPA/DCO hidden-area check via `IOCTL_ATA_PASS_THROUGH_DIRECT`, falling back to SAT ATA PASS-THROUGH (16) via `IOCTL_SCSI_PASS_THROUGH_DIRECT` for USB adapters. **Never tested on real hardware** |
| `Check.cs` | The "Check this PC" self-check report |
| `Core.cs` | Data types (`Disk`, `Smart`, `Record`, `Safety`, `Erasure`) and all user-facing wording in `Text_` |
| `UI.cs` | Theme, icons, and every custom control |
| `Panels.cs` | `DriveCard` (sidebar) and `Detail` (the right-hand pane) |
| `Dialogs.cs` | Confirmations, settings, help, eBay listing builder, self-check window |
| `Health.cs` | CrystalDiskInfo-style attribute view |
| `Pdf.cs` | The certificate of erasure, written by hand — no PDF library |
| `Updates.cs` | Asks GitHub once per launch whether a newer release exists. Reads a version number only; never downloads |

Everything is drawn with GDI+. There is no XAML, no designer file, no third-party package.

## Rules that must not be broken

These come from Joseph directly and they are the reason the app exists.

1. **An erase must leave nothing recoverable, on every sector.** Every pass is followed by
   a full read-back that checks every byte. A stopped, failed, or partial erase is recorded
   as *failed* — never as passed. `Raw.Pass` deliberately catches nothing so no failure can
   be swallowed.
2. **ATA Sanitize is an additional option, not a replacement.** The three methods (Clear,
   three-pass, Purge) sit alongside each other and the user picks one.
3. **Never overstate what was achieved.** If SMART reports retired sectors or a hidden area,
   the verdict is "Not fully cleared" with the reason. Without SMART it is "Cannot say for
   certain". Only a clean erase earns "Safe to pass on".
4. **Serial numbers are masked** on screen, in logs and in file names. They appear in full
   only on the certificate, where the drive has to be identifiable.

## Working with Joseph

- **Show renders before building or redesigning any UI.** He has said this repeatedly. Take
  a screenshot with the method above and show it before committing to a direction.
- **Answer every question in his message before starting new work.** He has called this out.
- **Capitals in headings and sub-headings**; letter-spaced caps for section headers, plain
  caps for labels inside cards.
- **Consistent spacing throughout** — he notices.
- British English. Plain language in the UI: "Check it is empty", not "Verify".
- Don't over-engineer. His words: "just a simple app that completely wipes disks with some
  added SMART features and reporting — that is all I want."

## What remains

Everything left needs a Windows machine:

- First real run. Start with **Check this PC**, under **Help**, before touching a drive.
- ATA Sanitize against a sacrificial drive over direct SATA (not USB).
- The hidden-area check over direct SATA, ideally on a drive with an HPA set (`hdparm -N` on Linux can set one).
- Both again through Joseph's USB adapter (Wavlink RC-ST503P / WL-ST345AP, chip unknown), step 6 of `docs/FIRST-WINDOWS-RUN.md`.
- Cross-check the health readings against CrystalDiskInfo.
- The update check reads `releases/latest` without signing in, so it finds nothing while the
  repository is private. Joseph chose to leave it that way for now (17 December 2026).
- Code signing — the exe is unsigned, so Windows warns on launch.

## Repository

`https://github.com/FleetwoodJ/drive-bosher` (private). Each release is tagged `vX.Y`, matches
`Text_.Version` in `Core.cs` and the top entry of `CHANGELOG.md`, and has `DriveBosher.zip`
attached, built from the tagged commit with `sh build.sh`. The latest is `v1.3`. Pushing a `vX.Y` tag runs `.github/workflows/release.yml`,
which tests, builds and publishes the release with that version's changelog section as notes.

Pushing a `vX.Y` tag runs `.github/workflows/release.yml`: it checks the tag, `Text_.Version`
and the top changelog entry agree (and that no *Unreleased* section is left above it), runs the
tests, builds the zip (`DriveBosher.exe` + `CHANGELOG.md`) and publishes the release with that
version's changelog section as the notes. Cloud sessions can't push tags; the tag goes out from
Joseph's Mac.
