@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify_build.ps1" %*
set RC=%ERRORLEVEL%
echo.
echo ExitCode=%RC%  (0=all pass, 1=stage failed, 2=environment problem)
if "%~1"=="" pause
exit /b %RC%
