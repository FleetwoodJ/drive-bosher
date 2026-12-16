# Drive Bosher

Windows app that fully erases hard drives, with SMART tests, a health view and PDF reports.

> **Warning: a full erase permanently destroys all data and cannot be undone.** Unplug every drive you do not want erased, back up first, and only erase drives you own or have permission to erase.

**Status: compiles and passes its tests on Linux, but has not been run on Windows. Try it on a spare drive first.**

## Prerequisites
- Windows 10 or 11, run as administrator
- .NET Framework 4.8 (included in current Windows)
- smartmontools, for SMART tests and health. The app has an install button, or run `winget install -e --id smartmontools.smartmontools`
- Windows Package Manager and internet access, for that button

These and the warnings are shown once on each new install and must be accepted.

## Features
- Full erase: removes partitions, writes zeros to every addressable sector, then reads the whole drive back
- Quick and full SMART self-tests, and a health view with SMART attributes
- Light and dark themes, switched with the button in the top right
- Temperature warnings during an erase (50 °C warm, 60 °C hot)
- Sound and a flashing taskbar button when a job finishes
- Windows is asked not to restart or shut down while a job runs (a forced restart or power cut still will)
- PDF report per drive or for all drives, serial numbers masked
- eBay title and description from the drive's readings

## Safety
- System, boot, page file and app drives are never listed
- Erasing needs a backup tick box and the last four characters of the serial typed in
- The drive's identity is rechecked before anything is changed
- Windows tools are started by full path, and `smartctl` is only loaded from Program Files

## Limits
- Spare and remapped sectors cannot be reached by overwriting, and SSDs cannot be guaranteed erased
- The report is a record of what the app did, not a certified erasure
- The app is not code signed. Keep it in a folder only administrators can change, such as under Program Files

Results, logs and reports are saved in `Documents\DriveBosher`.

## Build and test
`sh build.sh` (Mono `mcs`). `sh tests/run.sh` (Mono and gcc; touches no real disk). `DriveBosher.exe --demo` shows sample data.
