#!/bin/sh
mcs -target:winexe -win32icon:app.ico -optimize -out:DriveBosher.exe -r:System.Windows.Forms -r:System.Drawing -r:System.Management -r:System.Web.Extensions App.cs Ata.cs Check.cs Core.cs Health.cs Pdf.cs UI.cs Dialogs.cs Panels.cs Updates.cs
