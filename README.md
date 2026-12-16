# Drive Bosher

Windows app that runs SMART self-tests, fully erases hard drives and writes eBay listing text.

**Status: compiles, but the disk, SMART and erase code has not been run on Windows. Test on a spare drive first.**

## Features
- Quick and full SMART self-tests (needs smartmontools: `winget install smartmontools.smartmontools`)
- Health view per drive: status, temperature, firmware, interface, host reads and writes, SMART attributes
- Full erase: removes partitions, writes zeros to every addressable sector, then reads the whole drive back
- Per-drive report (HTML, PDF via Edge, PNG, log) and CSV of all drives, serials masked
- eBay title and description from the drive's readings

System, boot and page file disks are not listed, and every erase needs the last four of the serial typed in.
Spare and remapped sectors are not reachable by overwriting.

Results, logs and exports are saved in `Documents\DriveBosher`.

## Build
`sh build.sh` (Mono `mcs`). `DriveBosher.exe --demo` shows sample data and touches no drives.
