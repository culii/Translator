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
    browser_download_url='https://github.com/culii/Translator/releases/download/v1.4.1/Translator-win-x64.msi'}
$release=@{tag_name='v1.4.1';draft=$false;prerelease=$false;assets=@($asset)}
$json=$release | ConvertTo-Json -Depth 4
if (!$updates::Parse($json,[version]'1.4.0.0') -or $updates::Parse($json,[version]'1.4.1.0')) {throw 'Incorrect version comparison'}
foreach ($invalid in $json.Replace('github.com','example.org'),$json.Replace('sha256:','missing:')) {
    $rejected=$false
    try { $null=$updates::Parse($invalid,[version]'1.4.0.0') } catch { $rejected=$true }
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
