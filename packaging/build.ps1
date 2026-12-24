param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$root = (Get-Location).Path
$stageName = 'stage-' + [guid]::NewGuid().ToString('N')
$stagePath = Join-Path $root "deps\$stageName"
New-Item -ItemType Directory -Force deps | Out-Null
if ((Get-Item deps).LinkType) { throw 'Use a local deps directory for packaging.' }
$stage = New-Item -ItemType Directory -Path $stagePath
try {
    Copy-Item Translator.ico,Live.csproj,Live.cs,Overlay.cs,Updates.cs,SpeechFront.cs,Voices.cs,AppSource.cs,ContextEngine.cs,Models.cs,models.txt,build-audio.ps1,audio.cpp,setup.ps1 $stage
    New-Item -ItemType Directory "$stage/deps","$stage/packaging" | Out-Null
    Copy-Item packaging/installer.wxs "$stage/packaging"
    foreach ($zip in 'sherpa.zip','ll.zip') { if (Test-Path "deps/$zip") { Copy-Item "deps/$zip" "$stage/deps" } }
    try {
        & "$stage/setup.ps1" -Package -Version $Version
    } finally { Set-Location $root }
    pwsh -NoProfile -File packaging/voice-checks.ps1 "$stage/dist/Translator.dll"
    if ($LASTEXITCODE) { throw 'Voice checks failed' }
    Copy-Item packaging/notices "$stage/dist" -Recurse
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $crt = & $vswhere -all -prerelease -products * -property installationPath | ForEach-Object {
        Get-ChildItem "$_\VC\Redist\MSVC\14.*\x64\Microsoft.VC*.CRT" -Directory -ErrorAction SilentlyContinue
    } | Sort-Object { [version]$_.Parent.Parent.Name } -Descending | Select-Object -First 1
    if (!$crt) { throw 'Missing Visual C++ x64 runtime files' }
    foreach ($target in 'dist','dist/engine') { Copy-Item "$($crt.FullName)/*.dll" "$stage/$target" -Force }
    $detector = Join-Path $stage.FullName 'dist\silero.onnx'
    if ((Get-FileHash $detector).Hash -ne '9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6') { throw 'Unexpected detector' }
    if (Get-ChildItem "$stage/dist" -Recurse -File -Include *.pdb,*.gguf,*.bin,*.wav,*.onnx,*.log | Where-Object FullName -ne $detector) { throw 'Unexpected payload' }
    if (!(Test-Path deps/tools/wix.exe)) {
        dotnet tool install wix --tool-path deps/tools --version 5.0.2
        if ($LASTEXITCODE) { throw 'WiX installation failed' }
    }
    New-Item -Type Directory -Force release | Out-Null
    $msi = 'Translator-win-x64.msi'
    & deps/tools/wix.exe build "$stage/packaging/installer.wxs" -arch x64 -d "Version=$Version" -o "release/$msi" -pdbtype none
    if ($LASTEXITCODE) { throw 'Installer build failed' }
    $hash = (Get-FileHash "release/$msi").Hash.ToLowerInvariant()
    "$hash  $msi" | Set-Content "release/$msi.sha256" -Encoding ascii
    Get-Item "release/$msi" | Select-Object Name,Length
} finally {
    Set-Location $root
    # Only remove this run's unique staging folder, never existing caches or user outputs.
    $resolved = (Resolve-Path -LiteralPath $stagePath).Path
    if ($resolved -ceq $stagePath -and $stage.Name -ceq $stageName -and
        !(Get-Item -LiteralPath $stagePath -Force).LinkType -and !(Get-Item deps).LinkType -and
        !(Get-ChildItem -LiteralPath $stagePath -Directory -Recurse -Force | Where-Object LinkType)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
