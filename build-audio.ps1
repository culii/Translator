$ErrorActionPreference='Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -all -prerelease -products * -property installationPath | Where-Object { Test-Path (Join-Path $_ 'VC\Auxiliary\Build\vcvars64.bat') } | Select-Object -Last 1
if (!$vs) { throw 'Install Visual Studio Build Tools with Desktop development with C++ and a recent Windows 11 SDK.' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
cmd.exe /d /c "call `"$vcvars`" && cl /nologo /LD /MT /O2 /EHsc audio.cpp /Fo:deps\audio.obj /link mmdevapi.lib ole32.lib /out:dist\audio.dll /implib:deps\audio.lib"
if ($LASTEXITCODE -ne 0) { throw 'Audio build failed' }
