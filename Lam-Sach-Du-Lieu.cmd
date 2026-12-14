@echo off
setlocal
title Bao Lai HR - Lam sach du lieu cuc bo
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Reset-LocalData.ps1" %*
set "resetResult=%ERRORLEVEL%"
echo.
if not "%resetResult%"=="0" echo Chua lam sach duoc. Xem thong bao o tren.
pause
exit /b %resetResult%
