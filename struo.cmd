@echo off
rem Runs a StruoCMS command from the repository root without naming the host project:
rem   struo migrate        struo make:migration Name --output migrations        struo   (starts the host)
rem STRUO_HOST_PROJECT   host project, absolute or relative to this directory (default src\Struo.Api)
rem STRUO_RUN_OPTIONS    extra "dotnet run" options placed before "--", e.g. --no-build --configuration Release
rem STRUO_INVOCATION_DIRECTORY is set to the directory the script was started from.
rem Arguments containing & ^ | < > must be quoted.
setlocal

set "STRUO_INVOCATION_DIRECTORY=%CD%"
set "STRUO_HOST=src\Struo.Api"
if defined STRUO_HOST_PROJECT set "STRUO_HOST=%STRUO_HOST_PROJECT%"
set "STRUO_PROJECT=%~dp0%STRUO_HOST%"
if "%STRUO_HOST:~1,1%"==":" set "STRUO_PROJECT=%STRUO_HOST%"
if "%STRUO_HOST:~0,1%"=="\" set "STRUO_PROJECT=%STRUO_HOST%"
if "%STRUO_HOST:~0,1%"=="/" set "STRUO_PROJECT=%STRUO_HOST%"

dotnet run --project "%STRUO_PROJECT%" %STRUO_RUN_OPTIONS% -- %*
exit /b %ERRORLEVEL%
