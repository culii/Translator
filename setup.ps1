#Requires -Version 7.0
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
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -all -prerelease -products * -property installationPath | Where-Object { Test-Path (Join-Path $_ 'VC\Auxiliary\Build\vcvars64.bat') } | Select-Object -Last 1
if (!$vs) { throw 'Install Visual Studio Build Tools with Desktop development with C++.' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
cmd.exe /d /c "call `"$vcvars`" && cl /nologo /LD /MT /O2 /EHsc audio.cpp /Fo:deps\audio.obj /link mmdevapi.lib ole32.lib /out:dist\audio.dll /implib:deps\audio.lib"
if ($LASTEXITCODE -ne 0) { throw 'Audio build failed' }
dotnet publish Live.csproj -c Release --self-contained false -o dist
if ($LASTEXITCODE -ne 0) { throw 'App build failed' }
Get-VerifiedFile https://github.com/ggml-org/llama.cpp/releases/download/b13655/llama-b13655-bin-win-vulkan-x64.zip deps/ll.zip 61fe6f444d2e2e818a89f4b61a2f549ea5ecda89ad79062b342c6be85e4590e9
Expand-Archive deps/ll.zip -DestinationPath deps/ll -Force
Copy-Item deps/ll/*.dll,deps/ll/llama-server.exe,deps/ll/LICENSE* dist/engine -Force
Get-VerifiedFile https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_campplus_sv_zh_en_16k-common_advanced.onnx dist/voice.onnx 53CAB20BA8F2EB2F6E2D89ECC18E88EF3222169B61B4419CBC13666744A4574B
Get-VerifiedFile https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3.bin dist/large.bin 64D182B440B98D5203C4F9BD541544D84C605196C4F7B845DFA11FB23594D1E2
Get-VerifiedFile https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-medium.bin dist/medium.bin 6C14D5ADEE5F86394037B4E4E8B59F1673B6CEE10E3CF0B11BBDBEE79C156208
Get-VerifiedFile https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/main/Qwen3-4B-Instruct-2507-Q4_K_M.gguf dist/context.gguf 3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597
Write-Host 'Ready. Open a Kick stream in Firefox and run dist\Live.exe.'
