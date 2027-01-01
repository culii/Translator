param([switch]$BuildOnly)
$ErrorActionPreference='Stop'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
Set-Location "$PSScriptRoot/.."
$dir='work/startup'
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item *.cs,Live.csproj,models.txt,Translator.ico $dir
Copy-Item tests/Startup.cs.txt "$dir/Startup.cs"
$key="Software\TranslatorStartup-$([guid]::NewGuid())"
function Insert-StartupProbe($file,$marker,$replacement) {
    $path="$dir/$file"
    $code=Get-Content -Raw $path
    if (!$code.Contains($marker)) { throw "Missing startup hook in $file at $marker" }
    $code.Replace($marker,$replacement) | Set-Content $path
}
Insert-StartupProbe Live.csproj '/deps/sherpa/' '/../../deps/sherpa/'
Insert-StartupProbe Overlay.cs 'HKEY_CURRENT_USER\Software\Translator' "HKEY_CURRENT_USER\$key"
Insert-StartupProbe Overlay.cs 'menu.Show(PointToScreen' '// menu.Show(PointToScreen'
Insert-StartupProbe Live.cs 'if (Models.EnsureReady())' 'if (SilentSource()) return; if (Models.EnsureReady())'
Insert-StartupProbe Live.cs '_ = RestoreSource();' '_ = RestoreSource(); _ = TestStartup();'
Insert-StartupProbe Live.cs 'InitOverlay();' 'InitOverlay(); Location=new(-10000,-10000); ShowInTaskbar=false;'
Insert-StartupProbe Live.cs 'bool contextStarted = false;' 'warm = true; bool contextStarted = false;'
Insert-StartupProbe ContextEngine.cs 'public async Task Start()' 'public static int Starts, Hearings, Discarded; public async Task Start()'
Insert-StartupProbe ContextEngine.cs 'int port; using' 'Interlocked.Increment(ref Starts); int port; using'
Insert-StartupProbe ContextEngine.cs 'var (zh, confidence) =' 'Interlocked.Increment(ref Hearings); var (zh, confidence) ='
Insert-StartupProbe ContextEngine.cs 'if (!IsCurrent(j.Epoch)) continue;' 'if (!IsCurrent(j.Epoch)) { Interlocked.Increment(ref Discarded); continue; }'
dotnet publish "$dir/Live.csproj" -c Release --self-contained false -o "$dir/out" -p:DebugType=None -p:DebugSymbols=false -p:OutputType=Exe -p:DisableWinExeOutputInference=true
if ($LASTEXITCODE) {throw 'Startup build failed'}
if ($BuildOnly) {return}
# Link installed files read-only by convention. The startup tests never run model setup.
foreach ($file in Get-ChildItem dist/*.bin,dist/*.gguf,dist/*.onnx,dist/labels.csv,dist/audio.dll) {
    $target="$dir/out/$($file.Name)"
    if (!(Test-Path $target)) {New-Item -ItemType HardLink -Path $target -Target $file.FullName | Out-Null}
}
Copy-Item dist/engine "$dir/out" -Recurse -Force
function Measure-Launch($mode,[int]$context) {
    [Microsoft.Win32.Registry]::SetValue("HKEY_CURRENT_USER\$key",'MandarinContext',$context)
    & "$dir/out/Translator.exe" $mode ([bool]$context).ToString() | ForEach-Object {
        $_
        if ($_ -match '^sample (\d+) (.*)$') {
            $appId=[int]$Matches[1]
            $ids=@($appId) + @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$appId AND Name='llama-server.exe'" |
                Select-Object -ExpandProperty ProcessId)
            $gpu=Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -ErrorAction SilentlyContinue
            foreach ($id in $ids) {
                $p=Get-Process -Id $id
                $mem=$gpu | Where-Object Name -like "pid_$($id)_*" | Measure-Object -Sum DedicatedUsage
                $vram=if ($mem.Count) {[Math]::Round($mem.Sum/1MB)} else {'n/a'}
                "$($p.ProcessName) workingMiB=$([math]::Round($p.WorkingSet64/1MB)) privateMiB=$([math]::Round($p.PrivateMemorySize64/1MB)) dedicatedMiB=$vram"
            }
        }
    }
    if ($LASTEXITCODE) {throw "$mode startup failed"}
}
try {
    [Microsoft.Win32.Registry]::SetValue("HKEY_CURRENT_USER\$key",'Updates',0)
    [Microsoft.Win32.Registry]::SetValue("HKEY_CURRENT_USER\$key",'InputLanguage',2)
    Measure-Launch English 1
    # Use the selection saved through the real menu in the previous process.
    Measure-Launch Mandarin 0
    Measure-Launch Mandarin 1
    [Microsoft.Win32.Registry]::SetValue("HKEY_CURRENT_USER\$key",'InputLanguage',0)
    Measure-Launch Auto 0
    Measure-Launch Auto 1
} finally {
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($key,$false)
}
