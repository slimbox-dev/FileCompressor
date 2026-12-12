# 압축 엔진 시험. 임시 폴더에 약 400MB를 만들어 쓰고, 통과하면 지운다.
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$work = Join-Path (Get-Item $env:TEMP).FullName ('FileCompressorTest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
& $csc /nologo /codepage:65001 /platform:x64 "/win32manifest:$PSScriptRoot\..\src\app.manifest" "/out:$work\EngineTest.exe" "$PSScriptRoot\EngineTest.cs" "$PSScriptRoot\..\src\Engine.cs"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& "$work\EngineTest.exe" "$work\data"
$code = $LASTEXITCODE
# GitHub 빌드 PC의 D:는 압축을 지원하지 않는다. 그런 드라이브에서도 안전하게 멈추는지 확인한다
if ($code -eq 0 -and $env:RUNNER_TEMP) {
    & "$work\EngineTest.exe" (Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString('N'))) drive
    $code = $LASTEXITCODE
}
if ($code -eq 0) { Remove-Item -Recurse -Force $work }
exit $code
