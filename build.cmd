@echo off
rem Builds QrLink.exe with the C# compiler that is part of Windows. Nothing to download.
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (echo The .NET Framework 4 compiler was not found. & pause & exit /b 1)
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:src\QrLink.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:QrLink.exe src\*.cs
if errorlevel 1 (echo The build failed. & pause & exit /b 1)
echo Built QrLink.exe
pause
