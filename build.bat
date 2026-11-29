@echo off
rem Builds TarkovClock.exe with the C# compiler that ships with .NET Framework 4 (already on Windows 10/11).
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /codepage:65001 /optimize+ /out:TarkovClock.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll TarkovClock.cs
if errorlevel 1 (echo Build failed & pause & exit /b 1)
echo Done: TarkovClock.exe
pause
