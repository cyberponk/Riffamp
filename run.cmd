@echo off
rem run.cmd          closes the running Riffamp, rebuilds it if the code changed, starts the new version
rem run.cmd build    the same, but always rebuilds
rem build.cmd finds the .NET 10 SDK (DOTNET_ROOT, PATH or the default folder; local.cmd can set DOTNET_ROOT).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\run.ps1" %*
