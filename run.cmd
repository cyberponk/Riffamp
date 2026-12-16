@echo off
rem run.cmd          starts Rinamp (builds it first if there is no build yet)
rem run.cmd build    builds the latest code, then starts it
rem Uses the .NET runtime that came with the SDK in Y:\tools (no system-wide .NET 10 needed).
setlocal
cd /d "%~dp0"
set EXE=%~dp0publish\fd\Rinamp.exe
set REBUILD=
if /i "%~1"=="build" (set REBUILD=1& shift)
if not exist "%EXE%" set REBUILD=1
if defined REBUILD (
  tasklist /fi "imagename eq Rinamp.exe" | find /i "Rinamp.exe" >nul && (
    echo Rinamp is running: close it first, so the build can replace its files.
    exit /b 1
  )
  call "%~dp0build.cmd" || (echo Build failed. & exit /b 1)
)
set DOTNET_ROOT=Y:\tools\DOTNET-10-SDK
start "" "%EXE%" %1 %2 %3 %4 %5 %6 %7 %8 %9
