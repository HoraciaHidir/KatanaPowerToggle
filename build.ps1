$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

if (-not (Test-Path $csc)) {
    throw "C# compiler not found at $csc"
}

$outExe = Join-Path $root 'KatanaPowerToggle.exe'
$oldExe = Join-Path $root 'KatanaPowerToggle.old.exe'
$manifest = Join-Path $root 'app.manifest'
$iconPath = Join-Path $root 'assets\app.ico'
$logoPngPath = Join-Path $root 'assets\logo.png'

if (-not (Test-Path $iconPath)) {
    throw "App icon not found: $iconPath"
}
if (-not (Test-Path $logoPngPath)) {
    throw "Logo PNG not found: $logoPngPath"
}

if (Test-Path $oldExe) {
    try {
        Remove-Item $oldExe -Force -ErrorAction Stop
    } catch {
        Write-Warning "Could not remove old backup executable: $_"
    }
}

if (Test-Path $outExe) {
    try {
        $fs = [System.IO.File]::Open($outExe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $fs.Close()
    } catch {
        Write-Host "KatanaPowerToggle.exe is currently running/locked; staging old binary to KatanaPowerToggle.old.exe..."
        if (Test-Path $oldExe) {
            $oldAlt = Join-Path $root ("KatanaPowerToggle.old.{0}.exe" -f ([DateTime]::Now.ToString("yyyyMMddHHmmss")))
            Move-Item -Path $outExe -Destination $oldAlt -Force
        } else {
            Move-Item -Path $outExe -Destination $oldExe -Force
        }
    }
}

$appSources = @(
    (Join-Path $root 'Program.cs'),
    (Join-Path $root 'MainForm.cs'),
    (Join-Path $root 'Config.cs'),
    (Join-Path $root 'SessionStore.cs'),
    (Join-Path $root 'AutoSwitchPolicy.cs'),
    (Join-Path $root 'DisplayManager.cs'),
    (Join-Path $root 'GpuManager.cs'),
    (Join-Path $root 'ProcessManager.cs'),
    (Join-Path $root 'PowerTelemetry.cs')
)

$refs = @(
    "$fx\System.Windows.Forms.dll",
    "$fx\System.Drawing.dll",
    "$fx\System.Management.dll",
    "$fx\System.ServiceProcess.dll",
    "$fx\System.Web.Extensions.dll"
)

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/warnaserror+',
    '/utf8output',
    "/win32manifest:$manifest",
    "/win32icon:$iconPath",
    "/resource:$logoPngPath,KatanaPowerToggle.logo.png",
    "/out:$outExe"
)
foreach ($r in $refs) { $cscArgs += "/reference:$r" }
$cscArgs += $appSources

Write-Host "Building KatanaPowerToggle.exe..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed for KatanaPowerToggle.exe (exit code $LASTEXITCODE)" }

$testExe = Join-Path $root 'tests\SelfTest.exe'
$testSources = @(
    (Join-Path $root 'tests\SelfTest.cs'),
    (Join-Path $root 'Config.cs'),
    (Join-Path $root 'SessionStore.cs'),
    (Join-Path $root 'AutoSwitchPolicy.cs'),
    (Join-Path $root 'DisplayManager.cs'),
    (Join-Path $root 'GpuManager.cs'),
    (Join-Path $root 'ProcessManager.cs'),
    (Join-Path $root 'PowerTelemetry.cs')
)

$testArgs = @(
    '/nologo',
    '/target:exe',
    '/platform:x64',
    '/optimize+',
    '/warnaserror+',
    '/utf8output',
    "/out:$testExe"
)
foreach ($r in $refs) { $testArgs += "/reference:$r" }
$testArgs += $testSources

Write-Host "Building tests\SelfTest.exe..."
& $csc @testArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed for SelfTest.exe (exit code $LASTEXITCODE)" }

Write-Host "Build succeeded: $outExe"
