@echo off
rem Builds NCCAM Hole Counter with the C# compiler that ships with Windows (.NET Framework 4.8).
rem No Visual Studio or SDK is needed.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist build mkdir build
if not exist dist mkdir dist

set ENGINE=src\Model.cs src\TextFont.cs src\ExcellonParser.cs src\Jobs.cs

echo Building check tools...
"%CSC%" -nologo -target:exe -optimize+ -out:build\HoleCounterCheck.exe %ENGINE% tests\Check.cs
if errorlevel 1 goto :fail
"%CSC%" -nologo -target:exe -optimize+ -out:build\RenderTest.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll %ENGINE% src\Report.cs src\PanelView.cs tests\RenderTest.cs
if errorlevel 1 goto :fail
"%CSC%" -nologo -target:exe -optimize+ -out:build\PrintPdfTest.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll %ENGINE% src\Report.cs src\PanelView.cs tests\PrintPdfTest.cs
if errorlevel 1 goto :fail

echo Building application...
set ICON=
if exist src\app.ico set ICON=-win32icon:src\app.ico
"%CSC%" -nologo -target:winexe -optimize+ -out:"dist\NCCAM Hole Counter.exe" -win32manifest:src\app.manifest %ICON% ^
  -r:System.Windows.Forms.dll -r:System.Drawing.dll ^
  %ENGINE% src\Report.cs src\PanelView.cs src\MainForm.cs src\Program.cs
if errorlevel 1 goto :fail

echo.
echo Done: dist\NCCAM Hole Counter.exe
exit /b 0

:fail
echo.
echo BUILD FAILED
exit /b 1
