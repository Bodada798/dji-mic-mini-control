@echo off
setlocal
cd /d "%~dp0"
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "mode=winexe"
set "out=MicMini.exe"
set "test="
if /i "%1"=="test" (
set "mode=exe"
set "out=src\Tests.exe"
set "test=/define:TEST"
)
"%fx%\csc.exe" /nologo /unsafe /optimize+ /target:%mode% /platform:x64 %test% /out:%out% /win32icon:src\mic.ico /resource:src\Main.xaml,ui /resource:src\devices.jpg,photo /r:"%fx%\WPF\PresentationFramework.dll" /r:"%fx%\WPF\PresentationCore.dll" /r:"%fx%\WPF\WindowsBase.dll" /r:"%fx%\System.Xaml.dll" src\*.cs
if errorlevel 1 exit /b 1
if /i "%1"=="test" (
    src\Tests.exe
    if errorlevel 1 exit /b 1
)
exit /b 0