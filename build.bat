@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] Khong tim thay .NET Framework 4.x C# Compiler tai %CSC%
    pause
    exit /b 1
)

echo Compiling WinTuner.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /utf8output ^
  /out:"%~dp0WinTuner.exe" ^
  /win32manifest:"%~dp0app.manifest" ^
  /win32icon:"%~dp0wintuner.ico" ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%~dp0WinTuner.cs"

if errorlevel 1 (
    echo [ERROR] Build that bai!
    pause
    exit /b 1
)

echo [OK] Build thanh cong: "%~dp0WinTuner.exe"
endlocal
