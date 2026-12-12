# 압축 엔진 시험. 임시 폴더에 약 400MB를 만들어 쓰고, 통과하면 지운다.
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$temp = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { $env:TEMP }
$work = Join-Path (Get-Item $temp).FullName ('FileCompressorTest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
& $csc /nologo /codepage:65001 /platform:x64 "/win32manifest:$PSScriptRoot\..\src\app.manifest" "/out:$work\EngineTest.exe" "$PSScriptRoot\EngineTest.cs" "$PSScriptRoot\..\src\Engine.cs"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& "$work\EngineTest.exe" "$work\data"
$code = $LASTEXITCODE
if ($code -eq 0) { Remove-Item -Recurse -Force $work }
exit $code
