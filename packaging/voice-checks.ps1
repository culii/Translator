param([Parameter(Mandatory)][string]$AssemblyPath)
$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$type=$assembly.GetType('VoiceBank',$true)
$bank=[Activator]::CreateInstance($type)
$vectors=0..4 | ForEach-Object { $vector=[float[]]::new(5); $vector[$_]=1; ,$vector }
foreach($i in 0..3) {
    if ($bank.Observe($vectors[$i],60000*$i,1).Item1 -ne -1) { throw 'One sample created a new speaker' }
    if ($bank.Observe($vectors[$i],60000*$i+5000,2).Item1 -ne -1) { throw 'Overlapping samples counted twice' }
    $result=$bank.Observe($vectors[$i],60000*$i+25000,3)
    if ($result.Item1 -ne $i -or $result.Item2 -ne 1) { throw 'Failed to confirm the correct speaker' }
    if ($type::Name($i) -cne ('A','B','C','D')[$i]) { throw 'Incorrect speaker label' }
}
if ($bank.Identify([float[]]@(.707,.707,0,0,0),-1) -ne -1) { throw 'Ambiguous voice should be unknown' }
foreach ($t in 300000,330000) {
    if ($bank.Observe($vectors[4],$t,8).Item1 -ne -1) { throw 'Fifth speaker replaced a known profile' }
}
foreach ($i in 3,1,2,0) {
    if ($bank.Identify($vectors[$i],-1) -ne $i) { throw 'Speaker assignment changed' }
}
$bank.Clear()
if ($bank.Count -ne 0 -or $bank.Identify($vectors[0],-1) -ne -1) { throw 'Reset did not clear profiles' }
$ctx=$assembly.GetType('ContextEngine',$true)
if (!$ctx::LosesWording('What the fuck?', 'What the heck?') -or
    !$ctx::LosesWording('Bullshit.', 'B******t.') -or
    $ctx::LosesWording('What the fuck?', 'What the fuck is that?') -or
    $ctx::LosesWording('Nonsense.', 'That is bullshit.')) { throw 'Explicit language regression' }
Write-Host 'Speaker and subtitle checks passed.'
$lines=$assembly.GetType('Subtitles',$true)
if (!$lines::Supported('zh') -or !$lines::Supported('en') -or $lines::Supported('ja') -or $lines::Supported('')) {
    throw 'Only Mandarin and English inputs are supported'
}
if ($lines::Dialogue('♪ [Background music playing] Hello!') -cne 'Hello!' -or
    $lines::Dialogue('(music) [laughter]') -ne '' -or
    $lines::Dialogue('I love music.') -cne 'I love music.') { throw 'Stage direction regression' }
$updates=$assembly.GetType('Updates',$true)
$asset=@{name='Translator-win-x64.msi';size=1024;digest='sha256:'+('a'*64)
    browser_download_url='https://github.com/culii/Translator/releases/download/v1.4.4/Translator-win-x64.msi'}
$release=@{tag_name='v1.4.4';draft=$false;prerelease=$false;assets=@($asset)}
$json=$release | ConvertTo-Json -Depth 4
if (!$updates::Parse($json,[version]'1.4.3.0') -or $updates::Parse($json,[version]'1.4.4.0')) {throw 'Incorrect version comparison'}
foreach ($invalid in $json.Replace('github.com','example.org'),$json.Replace('sha256:','missing:')) {
    $rejected=$false
    try { $null=$updates::Parse($invalid,[version]'1.4.3.0') } catch { $rejected=$true }
    if (!$rejected) {throw 'Invalid update accepted'}
}
Write-Host 'Update and background label checks passed.'
$scene=$assembly.GetType('Scene',$true)
if ($scene::Classify(.7,.9,.6,0) -ne '' -or
    $scene::Classify(.05,.9,.05,0) -ne 'Music' -or
    $scene::Classify(.05,.85,.2,0) -ne 'Singing' -or
    $scene::Classify(.05,.05,.65,0) -ne 'Singing' -or
    $scene::Classify(.01,.02,.01,.6) -ne 'Chatter') { throw 'Speech or singing priority regression' }
if ($null -ne $ctx::LevelSpeech([float[]]::new(512))) { throw 'Silent second pass amplified' }
$quiet=[float[]]::new(512)
$quiet[0]=.05
$quiet[511]=1
$levelled=$ctx::LevelSpeech($quiet)
if ($levelled.Length -lt 25600 -or $levelled[0] -le .05 -or $levelled[511] -gt 1) { throw 'Speech leveling failed' }
Write-Host 'Vocal classification and speech leveling checks passed.'
$device=$assembly.GetType('DevicePrompts',$true)
foreach ($phrase in 'In 300 meters, turn right.', 'In half a mile, take the exit.', 'Turn left onto Main Street.', 'At the roundabout, take the second exit.', 'Recalculating route.', 'Your destination is on the right.', 'Battery low.', '前方200米右转') {
    $decision=$device::Check($phrase,$false,$false,$true)
    if ($decision.Dialogue -or !$decision.Notice) {throw "Device prompt passed as dialogue: $phrase"}
}
foreach ($phrase in 'Should I turn right?', 'I love riding this bike.', 'The GPS says turn left.', 'Turn right.', 'We arrived at our destination.') {
    if ($device::Check($phrase,$false,$true,$true).Dialogue -cne $phrase) {throw "Human dialogue lost: $phrase"}
}
if (!$device::Check('In 200',$false,$false,$false).Hold -or
    $device::Check('Nice bike! In 200 meters, turn right.',$false,$false,$true).Dialogue -cne 'Nice bike!' -or
    $device::AllowNotice('en',$true,$true) -or $device::AllowNotice('zh',$false,$true) -or
    $device::AllowNotice('zh',$true,$false) -or !$device::AllowNotice('zh',$true,$true)) {throw 'Device routing failed'}

$tracker=[Activator]::CreateInstance($assembly.GetType('VoiceHistory',$true))
foreach($time in 18000,38000){$null=$tracker.Record($time,$vectors[4],$true,-1,$false)}
$null=$tracker.Finish(0,40000,$false,$true)
if ($tracker.Count) {throw 'Device learned as a human'}
foreach($time in 58000,67000){$null=$tracker.Record($time,$vectors[4],$true,-1,$false)}
if (!$tracker.Device(40000,68000)) {throw 'Repeated device voice missed'}
$null=$tracker.Finish(40000,68000,$false,$true)
foreach($time in 88000,108000){$null=$tracker.Record($time,$vectors[0],$true,-1,$false)}
if ($tracker.Count -ne 0 -or $tracker.Finish(68000,109000,$true,$false) -ne 0) {throw 'Voice enrollment timing failed'}
$tracker.Reset($false)
if ($tracker.Count -ne 1) {throw 'Pause lost voice'}
$null=$tracker.Record(130000,$vectors[0],$true,0,$false)
$null=$tracker.Record(137000,[float[]]@(.37,0,0,0,.93),$false,-1,$false)
$null=$tracker.Record(144000,$vectors[1],$false,-1,$true)
if ($tracker.Read(138000,110000) -ne 0 -or $tracker.Read(145000,110000) -ne -1) {throw 'Voice timing or conflict failed'}
$tracker.Reset($true)
if ($tracker.Count) {throw 'Manual reset failed'}
Write-Host 'Device prompts and voice stability checks passed.'

$files=$assembly.GetType('ModelFiles',$true)
$temp=[IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($temp,'checked model')
    $hash=(Get-FileHash $temp).Hash
    $token=[Threading.CancellationToken]::None
    foreach ($expected in $hash,$hash.ToLowerInvariant()) {
        if (!$files::VerifiedAsync($temp,$expected,$token).GetAwaiter().GetResult()) {throw 'Valid model rejected'}
    }
    [IO.File]::WriteAllText($temp,'incomplete')
    if ($files::VerifiedAsync($temp,$hash,$token).GetAwaiter().GetResult()) {throw 'Invalid model accepted'}
} finally { [IO.File]::Delete($temp) }
Write-Host 'Model verification checks passed.'

$gate = $assembly.GetType('GapTracker',$true)
if (!$gate::IsDialogue($true,$false,$true,'Music',0) -or
    !$gate::IsDialogue($true,$true,$false,'Chatter',.15) -or
    $gate::IsDialogue($true,$false,$false,'',0) -or
    $gate::IsDialogue($false,$true,$true,'',1) -or
    $gate::IsDialogue($true,$true,$false,'Singing',.15)) { throw 'Incorrect foreground priority' }
$gap = [Activator]::CreateInstance($gate)
# A short remark begins and ends before a foreground turn is confirmed.
foreach ($i in 1..17) {
    if ($gap.Track(512*$i,0,512,$true,($i -ge 5 -and $i -le 12),$false)) { throw 'Background interrupted a speaker' }
}
if ($gap.Track(9216,0,512,$true,$false,$true)) { throw 'Lost foreground final' }
if (!$gap.Track(9728,0,512,$true,$false,$false) -or $gap.Start -ne 2048 -or $gap.Samples -ne 4096) {
    throw 'Lost the beginning of a background phrase'
}
if ($gap.Track(10240,10240,512,$true,$false,$false) -or $gap.Samples -ne 0) { throw 'Foreground did not preempt background' }
if ($gap.Track(30000,10240,512,$false,$true,$false) -or $gap.Samples -ne 0) { throw 'Background disabled' }
$ring = [Activator]::CreateInstance($assembly.GetType('VoiceWindow',$true))
foreach ($i in 1..80) {
    $frame = [float[]]::new(512)
    [Array]::Fill[float]($frame,$i)
    $ring.Push($frame,40000)
}
$tail = $ring.Tail(40000)
if ($tail.Length -ne 40000 -or $tail[0] -ne 2 -or $tail[64] -ne 3 -or $tail[-1] -ne 80) { throw 'Speaker ring wrap' }
$ring.Push($frame,4608)
if ($ring.Tail(40000).Length -ne 4608) { throw 'Unexpected speaker history after silence' }
$ring.Clear()
if ($ring.Count -ne 0) { throw 'Stale speaker samples after reset' }
Write-Host 'Quiet speech priority, background recovery and speaker buffer checks passed.'
