@echo off
setlocal
title Demo Quan ly nhan su - Build EXE
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Windows.ps1" %*
set "buildResult=%ERRORLEVEL%"
echo.
if not "%buildResult%"=="0" echo Build failed. See the error above.
if "%buildResult%"=="0" echo Done. Open the dist folder.
pause
exit /b %buildResult%
