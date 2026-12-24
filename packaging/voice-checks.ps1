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
