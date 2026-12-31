@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0src"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto fail
if not exist "..\bin" mkdir "..\bin"
"%CSC%" /nologo /codepage:65001 /target:exe /reference:System.IO.Compression.dll /out:..\bin\Tests.exe Tests.cs Probe.cs Scope.cs Tools.cs
if errorlevel 1 goto fail
"..\bin\Tests.exe"
if errorlevel 1 goto fail
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /out:..\bin\GamePC-USB.exe App.cs Probe.cs Scope.cs Tools.cs
if errorlevel 1 goto fail
echo Tests passed. Built bin\GamePC-USB.exe.
pause
exit /b 0
:fail
echo Could not build or test. Check the .NET Framework 4.8 compiler and errors above.
pause
exit /b 1
