#Requires -Version 7.0
param([switch]$Package, [version]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force deps,dist,dist/engine | Out-Null
function Get-VerifiedFile([string]$Url,[string]$Path,[string]$Hash) {
    if (!(Test-Path -LiteralPath $Path)) {
        curl.exe --fail --location --retry 3 --output "$Path.part" $Url
        if ($LASTEXITCODE -ne 0) { throw "Download failed for $Path" }
        if ((Get-FileHash "$Path.part").Hash -ne $Hash) { throw "Checksum mismatch for $Path.part" }
        Move-Item "$Path.part" $Path
    } elseif ((Get-FileHash $Path).Hash -ne $Hash) { throw "Checksum mismatch for $Path" }
}
Get-VerifiedFile https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx/2.0.4/org.k2fsa.sherpa.onnx.2.0.4.nupkg deps/sherpa.zip 899D99B2D6DAC47490771872C9317238077FD2A931B2DF705D82620EE820687D
Expand-Archive deps/sherpa.zip -DestinationPath deps/sherpa -Force
$publish = @('publish','Live.csproj','-c','Release','-o','dist','--self-contained',$Package.IsPresent.ToString().ToLowerInvariant(),"-p:Version=$Version",'-p:DebugType=None','-p:DebugSymbols=false')
dotnet @publish
if ($LASTEXITCODE -ne 0) { throw 'App build failed' }
Get-VerifiedFile https://github.com/ggml-org/llama.cpp/releases/download/b13655/llama-b13655-bin-win-vulkan-x64.zip deps/ll.zip 61fe6f444d2e2e818a89f4b61a2f549ea5ecda89ad79062b342c6be85e4590e9
Expand-Archive deps/ll.zip -DestinationPath deps/ll -Force
Copy-Item deps/ll/*.dll,deps/ll/llama-server.exe,deps/ll/LICENSE* dist/engine -Force
New-Item -ItemType Directory -Force dist/firefox | Out-Null
Copy-Item firefox/manifest.json,firefox/popup.html,firefox/popup.js,firefox/background.js,firefox/player.js dist/firefox -Force
if ($Package) { return }
foreach ($line in Get-Content models.txt) {
    $file,$url,$hash = $line.Split(' ')
    Get-VerifiedFile $url "dist/$file" $hash
}
Write-Host 'Ready. Run dist\Translator.exe.'
