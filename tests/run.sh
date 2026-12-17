#!/bin/sh
# Runs on Linux with Mono and gcc. Does not touch any real disk.
set -e
cd "$(dirname "$0")"
out=$(mktemp -d)
gcc -shared -fPIC -o "$out/libshim.so" shim.c
mcs -warn:4 -main:Tests -out:"$out/tests.exe" -r:System.Windows.Forms -r:System.Drawing -r:System.Management -r:System.Web.Extensions ../App.cs ../Ata.cs ../Check.cs ../Core.cs ../Health.cs ../Pdf.cs ../UI.cs ../Dialogs.cs ../Panels.cs ../Updates.cs Tests.cs
echo "<configuration><dllmap dll=\"kernel32.dll\" target=\"$out/libshim.so\"/></configuration>" > "$out/tests.exe.config"
if [ -z "$DISPLAY" ] && command -v xvfb-run >/dev/null; then xvfb-run -a mono "$out/tests.exe"; else mono "$out/tests.exe"; fi
