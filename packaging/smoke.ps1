$ErrorActionPreference = 'Stop'
$msi = (Resolve-Path 'release/Translator-win-x64.msi').Path
$folder = Join-Path $env:LOCALAPPDATA 'Programs/Translator'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Translator.lnk'
if ((Test-Path $folder) -or (Test-Path $shortcut)) { throw 'Run only on a clean test account.' }
function Invoke-InstallerTest($operation) {
    $proc = Start-Process msiexec.exe -ArgumentList "$operation `"$msi`" /qn /norestart /L*v `"$PWD/deps/install-$($operation.TrimStart('/')).log`"" -WindowStyle Hidden -Wait -PassThru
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
