# Called by run.cmd: closes the running Riffamp, builds when the code changed, starts the new version.
$Rest = @($args)
$Build = $Rest.Count -gt 0 -and $Rest[0] -eq 'build'
if ($Build) { $Rest = @($Rest | Select-Object -Skip 1) }
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'publish\fd\Riffamp.exe'
$env:DOTNET_ROOT = 'Y:\tools\DOTNET-10-SDK'

# Is the build older than the code? (any file in src, bin/obj left out)
$stale = -not (Test-Path $exe)
if (-not $stale) {
    $built = (Get-Item $exe).LastWriteTimeUtc
    $newer = Get-ChildItem (Join-Path $root 'src') -Recurse -File |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.LastWriteTimeUtc -gt $built } |
        Select-Object -First 1
    if ($newer) { $stale = $true; Write-Host "Code changed since the last build ($($newer.Name))." }
}

# Close every Riffamp started from this folder, letting it save first:
# 1) ask it with /EXIT (works from the tray too), 2) close its main window, 3) only then end it.
function Running { Get-Process Riffamp, Riffamp.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($root, 'OrdinalIgnoreCase') } }
$procs = @(Running)
if ($procs.Count -gt 0) {
    Write-Host "Closing the running Riffamp..."
    if (Test-Path $exe) {
        Start-Process -FilePath $exe -ArgumentList '/EXIT' -Wait
        foreach ($p in $procs) { [void]$p.WaitForExit(8000) }
    }
    foreach ($p in @(Running)) { [void]$p.CloseMainWindow() }
    foreach ($p in @(Running)) { [void]$p.WaitForExit(5000) }
    foreach ($p in @(Running)) { Write-Host "Riffamp (pid $($p.Id)) did not close: ending it."; $p.Kill(); [void]$p.WaitForExit(5000) }
}

if ($Build -or $stale) {
    Write-Host "Building..."
    & cmd /c "`"$root\build.cmd`""
    if ($LASTEXITCODE -ne 0) { Write-Host "Build failed."; exit 1 }
}

if ($Rest.Count -gt 0) { Start-Process -FilePath $exe -ArgumentList $Rest } else { Start-Process -FilePath $exe }
Write-Host "Riffamp started: $exe"
