@echo off
cd /d "%~dp0"
taskkill /F /IM MonitorServer.exe >nul 2>&1
if exist "MonitorServer.cs" (
    echo Preparando MonitorServer.exe con soporte USB Android...
    C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /optimize+ /debug- /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Runtime.dll /r:System.Threading.Tasks.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll /r:System.Runtime.WindowsRuntime.dll /r:C:\Windows\System32\WinMetadata\Windows.Media.winmd /r:C:\Windows\System32\WinMetadata\Windows.Foundation.winmd /r:C:\Windows\System32\WinMetadata\Windows.Storage.winmd /out:MonitorServer.exe MonitorServer.cs
)
MonitorServer.exe 8080 --android-usb --no-auto-usb %*
pause
