param([string]$UpgradeVersion)
$ErrorActionPreference = 'Stop'
$msi = (Resolve-Path 'release/Translator-win-x64.msi').Path
$folder = Join-Path $env:LOCALAPPDATA 'Programs/Translator'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Translator.lnk'
if ((Test-Path $folder) -or (Test-Path $shortcut)) { throw 'Run only on a clean test account.' }
function Invoke-InstallerTest($operation, $package = $msi, [switch]$VisibleInstall) {
    $ui = if ($VisibleInstall) { '/qb!' } else { '/qn' }
    $proc = Start-Process msiexec.exe -ArgumentList "$operation `"$package`" $ui /norestart /L*v `"$PWD/deps/install-$($operation.TrimStart('/')).log`"" -WindowStyle Hidden -PassThru
    if (!$proc.WaitForExit(120000)) { throw 'Installer timed out' }
    if ($proc.ExitCode -ne 0) { throw "Windows Installer returned $($proc.ExitCode)" }
}
function Test-TranslatorRuntime {
    $runtime = (Get-Content -LiteralPath "$folder/Translator.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
    $desktop = $runtime.includedFrameworks | Where-Object name -eq 'Microsoft.WindowsDesktop.App'
    if ($runtime.tfm -ne 'net10.0' -or $desktop.version -notlike '10.*' -or
        ([Diagnostics.FileVersionInfo]::GetVersionInfo("$folder/coreclr.dll")).FileMajorPart -ne 10) {
        throw 'Expected the self-contained .NET 10 desktop runtime'
    }
    if (Test-Path "$folder/Microsoft.Bcl.AsyncInterfaces.dll") { throw 'Obsolete dependency found' }
    Write-Host "Verified .NET desktop runtime $($desktop.version)."
}
function Get-InstalledApp {
    Get-Process -Name Translator -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $folder 'Translator.exe')
}
function Test-AutomaticLaunch {
    $process = $null
    try {
        for ($i=0; $i -lt 40; $i++) {
            Start-Sleep -Milliseconds 500
            $apps = @(Get-InstalledApp)
            if ($apps.Count -gt 1) { throw 'Multiple copies launched' }
            if ($apps.Count -eq 1) {
                $process = $apps[0]
                if ($process.MainWindowTitle -like '*Model setup*') {
                    Write-Host 'Automatic launch reached first-run model setup.'
                    return
                }
            }
        }
        throw 'Model setup did not open automatically'
    } finally {
        if ($process -and !$process.HasExited) {
            $null = $process.CloseMainWindow()
            if (!$process.WaitForExit(7000)) { throw 'Setup did not close' }
        }
    }
}
Invoke-InstallerTest '/i' -VisibleInstall
try {
    Test-AutomaticLaunch
    Test-TranslatorRuntime
    foreach ($name in 'Translator.exe','audio.dll','silero.onnx','engine/llama-server.exe','coreclr.dll','sherpa-onnx-c-api.dll','runtimes/vulkan/win-x64/whisper.dll') {
        if (!(Test-Path (Join-Path $folder $name))) { throw "Missing $name" }
    }
    $native = [System.Runtime.InteropServices.NativeLibrary]::Load((Join-Path $folder 'audio.dll'))
    try {
        foreach($export in 'listenToPid','listSources') {
            $null = [System.Runtime.InteropServices.NativeLibrary]::GetExport($native,$export)
        }
    } finally {
        [System.Runtime.InteropServices.NativeLibrary]::Free($native)
    }
    if (!(Test-Path $shortcut)) { throw 'Missing Start shortcut' }
} finally { Invoke-InstallerTest '/x' }
if ((Test-Path $shortcut) -or (Test-Path "$folder/Translator.exe")) { throw 'Uninstall failed' }
Write-Host 'Uninstall passed.'

# Exercise upgrades on a disposable Windows runner only.
if ($env:GITHUB_ACTIONS -eq 'true' -and $UpgradeVersion) {
    function Get-InstalledTranslatorVersion {
        [Reflection.AssemblyName]::GetAssemblyName((Join-Path $folder 'Translator.dll')).Version.ToString(3)
    }
    $baselines = @{
        '1.4.4' = 'C676FA032B3E7AF1FEC13BA805211F5DCBD61E3100FFD0C061DFD01F5BEBE9FC'
        '1.4.3' = '5D18E9373916E211EF71F369F6C2482690D1460EC40344FB9AC0B86009786DF1'
        '1.4.0' = '12A434EDD0D35B3ACC1ECD75145B79D421EB0B876DE1AD73C832F1D215978A90'
        '1.4.2' = '4392E2AFA623ABF0FC3DD42158C31C80C2A22849908313A237412763B65F99C1'
        '1.4.1' = '73E4FEB626E16F936D4BEA368B1215BC71E703DC390026089410F0CB4590CFB1'
    }
    $cache = Join-Path $env:LOCALAPPDATA 'Translator/Models'
    $partial = Join-Path $cache 'context.gguf.part'
    if (Test-Path $partial) { throw 'Use a clean test account' }
    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    foreach ($baseline in $baselines.Keys) {
        if ([version]$baseline -ge [version]$UpgradeVersion) { continue }
        $old = Join-Path $PWD "deps/Translator-$baseline.msi"
        Invoke-WebRequest "https://github.com/culii/Translator/releases/download/v$baseline/Translator-win-x64.msi" -OutFile $old
        if ((Get-FileHash $old).Hash -ne $baselines[$baseline]) { throw "Unexpected v$baseline installer" }
        Invoke-InstallerTest '/i' $old
        $installed = $old
        try {
            if ((Get-InstalledTranslatorVersion) -ne $baseline) { throw 'Incorrect baseline version' }
            [IO.File]::WriteAllText($partial,"fixture-$baseline")
            $visible = $baseline -in '1.4.2','1.4.3'
            Invoke-InstallerTest '/i' -VisibleInstall:$visible
            $installed = $msi
            if ($visible) { Test-AutomaticLaunch }
            elseif (Get-InstalledApp) { throw 'Silent upgrade started Translator' }
            Test-TranslatorRuntime
            if ((Get-InstalledTranslatorVersion) -ne $UpgradeVersion -or !(Test-Path $shortcut)) {
                throw 'Upgrade failed to update the app or preserve its shortcut'
            }
            if ([IO.File]::ReadAllText($partial) -ne "fixture-$baseline") { throw 'Pending download changed' }
            Write-Host "Upgraded installed Translator from $baseline to $UpgradeVersion preserving pending model download."
        } finally { Invoke-InstallerTest '/x' $installed }
        if ((Test-Path $shortcut) -or (Test-Path "$folder/Translator.exe")) { throw 'Upgrade uninstall failed' }
    }
}
