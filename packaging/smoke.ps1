param([string]$UpgradeVersion)
$ErrorActionPreference = 'Stop'
$msi = (Resolve-Path 'release/Translator-win-x64.msi').Path
$folder = Join-Path $env:LOCALAPPDATA 'Programs/Translator'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Translator.lnk'
if ((Test-Path $folder) -or (Test-Path $shortcut)) { throw 'Run only on a clean test account.' }
function Invoke-InstallerTest($operation, $package = $msi) {
    $proc = Start-Process msiexec.exe -ArgumentList "$operation `"$package`" /qn /norestart /L*v `"$PWD/deps/install-$($operation.TrimStart('/')).log`"" -WindowStyle Hidden -Wait -PassThru
    if ($proc.ExitCode -ne 0) { throw "Windows Installer returned $($proc.ExitCode)" }
}
Invoke-InstallerTest '/i'
try {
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
    $process = Start-Process (Join-Path $folder 'Translator.exe') -PassThru
    try {
        for ($i=0; $i -lt 30; $i++) {
            Start-Sleep -Milliseconds 500
            $process.Refresh()
            if ($process.HasExited) { throw 'App stopped early' }
            if ($process.MainWindowTitle -like '*Model setup*') { break }
        }
        if ($process.MainWindowTitle -notlike '*Model setup*') { throw 'Setup dialog did not appear' }
        Write-Host 'Installed app reached first-run model setup.'
    } finally {
        if (!$process.HasExited) { $null=$process.CloseMainWindow(); $null=$process.WaitForExit(5000) }
    }
} finally { Invoke-InstallerTest '/x' }
if ((Test-Path $shortcut) -or (Test-Path "$folder/Translator.exe")) { throw 'Uninstall failed' }
Write-Host 'Uninstall passed.'

# Exercise upgrades on a disposable Windows runner only.
if ($env:GITHUB_ACTIONS -eq 'true' -and $UpgradeVersion) {
    function Get-InstalledTranslatorVersion {
        [Reflection.AssemblyName]::GetAssemblyName((Join-Path $folder 'Translator.dll')).Version.ToString(3)
    }
    $baselines = @{
        '1.4.0' = '12A434EDD0D35B3ACC1ECD75145B79D421EB0B876DE1AD73C832F1D215978A90'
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
            Invoke-InstallerTest '/i'
            $installed = $msi
            if ((Get-InstalledTranslatorVersion) -ne $UpgradeVersion -or !(Test-Path $shortcut)) {
                throw 'Upgrade failed to update the app or preserve its shortcut'
            }
            if ([IO.File]::ReadAllText($partial) -ne "fixture-$baseline") { throw 'Pending download changed' }
            Write-Host "Upgraded installed Translator from $baseline to $UpgradeVersion preserving pending model download."
        } finally { Invoke-InstallerTest '/x' $installed }
        if ((Test-Path $shortcut) -or (Test-Path "$folder/Translator.exe")) { throw 'Upgrade uninstall failed' }
    }
}
