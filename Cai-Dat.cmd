@echo off
setlocal
title Demo Quan ly nhan su - Cai dat
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-Windows.ps1"
set "installResult=%ERRORLEVEL%"
echo.
if not "%installResult%"=="0" echo Cai dat chua xong. Xem loi o tren.
if "%installResult%"=="0" echo Mo Demo Quan ly nhan su tu Desktop hoac Start Menu.
pause
exit /b %installResult%
