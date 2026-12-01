@echo off
setlocal
where pwsh.exe >nul 2>&1
if errorlevel 1 (
    echo PowerShell 7 wurde im PATH nicht gefunden. 1>&2
    exit /b 1
)
pwsh.exe -NoLogo -NoProfile -File "%~dp0test-com-feature-suite.ps1" %*
exit /b %errorlevel%
