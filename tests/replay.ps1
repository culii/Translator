param([ValidateSet('current','stage1','v1.4.3','v1.4.4')]$Version='current',
      [ValidateSet('audio','sim','both','windows')]$Suite='both', [int]$Repeats=1,
      [ValidateSet('Auto','Mandarin','English')]$Mode='Auto')
$ErrorActionPreference='Stop'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
Set-Location "$PSScriptRoot/.."
$dir="work/replay-$Version"
New-Item -ItemType Directory -Force $dir | Out-Null
if ($Version -ne 'current' -and $Mode -ne 'Auto') {throw 'Only current supports forced inputs'}
if ($Version -ne 'current' -and $Suite -eq 'windows') {throw 'Only current supports paired windows'}
if ($Version -eq 'stage1') {
    Expand-Archive outputs/stage2/stage1-source.zip $dir -Force
} elseif ($Version -eq 'current') {
    Copy-Item *.cs,Live.csproj,models.txt,Translator.ico $dir
} else {
    git archive -o "$dir/source.zip" $Version -- '*.cs' Live.csproj models.txt Translator.ico
    if ($LASTEXITCODE) {throw 'Cannot export reference'}
    tar.exe -xf "$dir/source.zip" -C $dir
    if ($LASTEXITCODE) {throw 'Cannot extract reference'}
}
# Instrument disposable copies only. Keep the original capture, routing and UI code in each revision.
function Insert-Probe($file,$marker,$replacement) {
    $path="$dir/$file"
    $code=Get-Content -Raw $path
    if (!$code.Contains($marker)) { throw "Missing replay hook in $file at $marker" }
    $code.Replace($marker,$replacement) | Set-Content $path
}
Insert-Probe Live.csproj '/deps/sherpa/' '/../../deps/sherpa/'
Insert-Probe Models.cs 'Path.Combine(AppContext.BaseDirectory, name)' 'Path.Combine(Environment.CurrentDirectory, "dist", name)'
Insert-Probe Live.cs 'await audioReady.WaitAsync();' 'lock(samples) { if (audioReady.CurrentCount==0) idle.Set(); } await audioReady.WaitAsync();'
Insert-Probe Live.cs 'Task.Run(context.Start)' 'Task.CompletedTask'
Insert-Probe Live.cs 'p.ProcessAsync(data)' 'DecodeFixture(p,data,distant)'
if ($Version -in 'current','stage1') {
    Insert-Probe Live.cs 'mandarin.ProcessAsync(data, timeout.Token)' 'RetryFixture(mandarin,data,timeout.Token)'
    Insert-Probe Live.cs 'bool prompt = decision.Notice.Length > 0;' 'Route(line,decision,final || preview); bool prompt = decision.Notice.Length > 0;'
    Insert-Probe Live.cs 'bool use = main ||' 'if (main) mainFrames++; if (speech) speechFrames++; bool use = main ||'
    Insert-Probe Live.cs 'await foreach (var s in DecodeFixture' 'if (p == opening || p == fast || p == careful) detections++; await foreach (var s in DecodeFixture'
}
if ($Version -eq 'current') {
    $key="Software\TranslatorReplay-$([guid]::NewGuid())"
    Insert-Probe Overlay.cs 'HKEY_CURRENT_USER\Software\Translator' "HKEY_CURRENT_USER\$key"
    Insert-Probe Live.cs 'long processingMs = sw.ElapsedMilliseconds;' 'long processingMs = sw.ElapsedMilliseconds; Decoded(language,processingMs,final,distant);'
    Insert-Probe Live.cs 'var sw = Stopwatch.StartNew(); string line' 'CheckProcessor(p,selected,reuse,refine,early); var sw = Stopwatch.StartNew(); string line'
    Insert-Probe Live.cs 'await foreach (var segment in warmup' 'CheckProcessor(warmup,mode,false,false,true); await foreach (var segment in warmup'
} else {
    Insert-Probe Live.cs 'bool en = language' 'Decoded(language,sw.ElapsedMilliseconds,final,distant); bool en = language'
}
Insert-Probe Overlay.cs 'if (!Visible || ended' 'Observe(); if (!Visible || ended'
Insert-Probe ContextEngine.cs 'jobs.Writer.TryWrite(' 'Live.Submit(jobs.Writer.TryWrite('
Insert-Probe ContextEngine.cs 'original, retry));' 'original, retry)));'
Copy-Item tests/Replay.cs.txt "$dir/Replay.cs"
$flags=if($Version -eq 'v1.4.3'){'OLD'}elseif($Version -eq 'current'){'PROTECTED%3BMODES'}elseif($Version -eq 'stage1'){'PROTECTED'}else{'BASE'}
dotnet publish "$dir/Live.csproj" -c Release --self-contained false -o "$dir/out" -p:DebugType=None -p:DebugSymbols=false -p:StartupObject=Replay -p:OutputType=Exe -p:DisableWinExeOutputInference=true "-p:DefineConstants=$flags"
if ($LASTEXITCODE) {throw 'Replay build failed'}
try {
    & "$dir/out/Translator.exe" $Suite $Repeats $Version $Mode
    if ($LASTEXITCODE) {throw 'Replay failed'}
} finally {
    if ($Version -eq 'current') {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($key,$false)
    }
}
