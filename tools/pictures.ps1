<#
.SYNOPSIS
  Opens the PRoW Bridge window and the dialogs that need no Revit on
  Windows, and pictures them.

.DESCRIPTION
  Builds the add-in for one Revit year and tests\DCAutomate.UiSmoke, then
  runs the latter with --pictures: the real window comes up on a made-up
  model (DCAutomate.Lib.ProwPreview), is walked through the steps listed in
  tests\DCAutomate.UiSmoke\shots.txt and saved as pictures, a .png and a
  smaller .jpg each.

  Then it runs it with --dialogs: every dialog listed in
  tests\DCAutomate.UiSmoke\dialogs.txt is opened through the static Preview
  of its class, on a made-up model of its own, and pictured into the same
  folder.

  On the build server the .jpg files are also written into the log, base64
  between PICTURE-BEGIN and PICTURE-END lines, one folded group per picture:
  a development environment that can read a job's log but cannot fetch its
  artifacts gets them back with tools/prow/window_pictures.sh.

.PARAMETER Year
  The Revit year whose build is pictured. Defaults to 2025 (.NET 8).

.PARAMETER Out
  Where the pictures go. Defaults to dist\window.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\pictures.ps1
#>
[CmdletBinding()]
param(
    [int]$Year = 2025,
    [string]$Out = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root (Join-Path "dist" "window") }
$appVersion = (Get-Content (Join-Path $root "version.txt") -Raw).Trim().TrimStart("v", "V")
if (-not $appVersion) { throw "version.txt is empty" }
$runtime = if ($Year -lt 2025) { "net48" } elseif ($Year -lt 2027) { "net8.0-windows" } else { "net10.0-windows" }

& dotnet build (Join-Path $root (Join-Path "src" "DCAutomate")) -c Release "-p:RevitYear=$Year" -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "The add-in does not build for Revit $Year" }
$project = Join-Path $root (Join-Path "tests" "DCAutomate.UiSmoke")
& dotnet build $project -c Release -f $runtime -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "tests\DCAutomate.UiSmoke does not build" }

$exe = Join-Path $project (Join-Path "bin" (Join-Path "Release" (Join-Path $runtime "DCAutomate.UiSmoke.exe")))
$dll = Join-Path $root (Join-Path "src" (Join-Path "DCAutomate" (Join-Path "bin" (Join-Path "R$Year" (Join-Path "Release" "DCAutomate.$appVersion.dll")))))
if (-not (Test-Path $dll)) { throw "Not built: $dll" }
if (Test-Path $Out) { Remove-Item (Join-Path $Out "*") -Include "*.png", "*.jpg" -Force -ErrorAction SilentlyContinue }

# A build server's screen is small; a bigger one lets the window come up at its own size. Where the
# screen cannot be changed, the picture program still lets the window outgrow it.
if ($env:GITHUB_ACTIONS -eq "true") {
    try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { Write-Host "The screen stays as it is: $($_.Exception.Message)" }
}

# from the repository's root, so that a path below content\ resolves as it does in an installed copy
Push-Location $root
try {
    & $exe $dll --pictures (Join-Path $root (Join-Path "content" "prow")) (Join-Path $project "shots.txt") $Out
    $code = $LASTEXITCODE
    & $exe $dll --dialogs (Join-Path $project "dialogs.txt") $Out
    $dialogCode = $LASTEXITCODE
}
finally { Pop-Location }

if ($env:GITHUB_ACTIONS -eq "true" -and (Test-Path $Out)) {
    foreach ($file in (Get-ChildItem $Out -Filter "*.jpg" | Sort-Object Name)) {
        $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($file.FullName))
        Write-Host "::group::picture $($file.Name) ($([int]($file.Length / 1024)) KB)"
        Write-Host "PICTURE-BEGIN $($file.Name) $($file.Length)"
        for ($i = 0; $i -lt $text.Length; $i += 200) {
            Write-Host $text.Substring($i, [Math]::Min(200, $text.Length - $i))
        }
        Write-Host "PICTURE-END $($file.Name)"
        Write-Host "::endgroup::"
    }
}

if ($code -ne 0 -or $dialogCode -ne 0) {
    if ($env:GITHUB_ACTIONS -eq "true") {
        if ($code -ne 0) { Write-Host "::error::The PRoW Bridge window could not be pictured (see the log of this step)" }
        if ($dialogCode -ne 0) { Write-Host "::error::A dialog could not be pictured (see the log of this step)" }
    }
    exit 1
}
Write-Host "Pictures of the PRoW Bridge window and of the dialogs are in $Out"
exit 0
