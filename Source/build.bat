@echo off
rem Builds with the C# compiler that is already part of Windows. Nothing to install.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x86 /optimize+ /win32res:app.res /resource:app.ico,app.ico "/out:..\Joeys LSW1 Mod Launcher.exe" /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll,System.IO.Compression.dll *.cs
pause
