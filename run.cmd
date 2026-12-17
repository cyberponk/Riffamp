@echo off
rem run.cmd          closes the running Riffamp, rebuilds it if the code changed, starts the new version
rem run.cmd build    the same, but always rebuilds
rem Uses the .NET runtime that came with the SDK in Y:\tools (no system-wide .NET 10 needed).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\run.ps1" %*
