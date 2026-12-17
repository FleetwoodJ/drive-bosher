# Changelog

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
