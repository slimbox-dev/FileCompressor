# GitHub 출시 파일을 '출시' 폴더에 만든다. 버전은 src\MainForm.cs에서 읽는다.
$ErrorActionPreference = 'Stop'
$out = "$PSScriptRoot\출시"
$repo = "$out\GitHub에 올릴 파일"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory $repo | Out-Null

# 공개할 파일만 골라 담는다
foreach ($f in '.github', 'README.md', 'LICENSE', 'build.ps1', 'release.ps1', 'docs', 'src', 'tests') { Copy-Item -Recurse "$PSScriptRoot\$f" $repo }

# 공개한 소스로 새로 빌드해 배포한다
powershell -NoProfile -ExecutionPolicy Bypass -File "$repo\build.ps1"
if ($LASTEXITCODE) { throw '빌드 실패' }
$Version = (Get-Item "$repo\파일 압축기.exe").VersionInfo.ProductVersion
$label = if ($Version -like '*-*') { ' (시험판)' } else { '' }
$stage = "$out\zip"
New-Item -ItemType Directory $stage | Out-Null
Move-Item "$repo\파일 압축기.exe" $stage
Copy-Item "$repo\LICENSE" "$stage\LICENSE.txt"
$guide = @(
    "파일 압축기 $Version$label", '',
    '1. 이 ZIP의 압축을 먼저 풉니다.',
    '2. "파일 압축기.exe"를 실행합니다. 설치는 필요 없습니다.',
    '3. 게임이나 파일에 체크하고 "압축하기"를 누릅니다.',
    '4. 되돌리려면 체크한 뒤 "원래대로"를 누릅니다.', '',
    '- 64비트 Windows 10(1809 이상)/11, NTFS 드라이브에서 쓸 수 있습니다.',
    '- 서명이 없어 처음 실행할 때 Windows 경고가 나올 수 있습니다.',
    '- 압축하면 로딩이 느려질 수 있습니다. 중요한 파일은 먼저 백업하세요.') -join "`r`n"
[IO.File]::WriteAllText("$stage\사용법.txt", $guide, (New-Object Text.UTF8Encoding $true))

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = "$out\FileCompressor-v$Version.zip" # GitHub는 첨부 파일 이름의 한글을 바꾸므로 영문으로 쓴다
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, 'Optimal', $false, [Text.Encoding]::UTF8)
Remove-Item -Recurse -Force $stage

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
$notes = @(
    "# 파일 압축기 v$Version$label", '',
    '중요한 파일은 먼저 백업하고 써 주세요.', '',
    '- Steam, Epic Games, GOG, Riot 게임 자동 찾기', '- 파일과 폴더를 골라 압축하고 원래대로 되돌리기', '- 압축 전후 내용 비교', '',
    '서명이 없어 Windows 경고가 나올 수 있습니다. 자세한 설명은 README를 봐 주세요.', '',
    '**SHA-256**', '```', "$hash  FileCompressor-v$Version.zip", '```') -join "`r`n"
[IO.File]::WriteAllText("$out\릴리스 소개 글.md", $notes, (New-Object Text.UTF8Encoding $false))
"OK $zip"
