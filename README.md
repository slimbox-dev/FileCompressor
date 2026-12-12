# 파일 압축기 (FileCompressor)

게임과 파일을 **압축한 채로 바로 쓸 수 있게** 해서 저장 공간을 아껴 주는 Windows 프로그램입니다.

> **중요한 파일은 먼저 백업하고 써 주세요.** 모든 게임에서 시험한 것은 아니므로, 처음에는 작은 게임 하나로 해 보는 것이 좋습니다. 문제가 있으면 Issues에 알려 주세요.

![파일 압축기 화면](docs/screenshot.png)

## 이런 프로그램이에요

Windows에 내장된 파일 압축 기능(WOF)을 사용합니다. 파일을 읽을 때 Windows가 자동으로 풀어 주기 때문에, 압축을 따로 풀지 않아도 게임과 파일이 평소처럼 열립니다.

- 설치된 Steam, Epic Games, GOG, Riot 게임을 자동으로 찾습니다.
- 원하는 파일이나 폴더를 골라 압축할 수 있습니다.
- 압축 전후의 내용을 비교해 원본과 같은지 확인합니다.
- 언제든 **원래대로** 되돌릴 수 있습니다.

ZIP 파일을 만들거나 푸는 프로그램은 아닙니다.

## 내려받기와 사용법

1. 이 페이지의 **Releases**에서 최신 ZIP을 받습니다.
2. ZIP의 압축을 풀고 `파일 압축기.exe`를 실행합니다. 설치는 필요 없습니다.
3. 게임이나 파일에 체크하고 **압축하기**를 누릅니다.
4. 되돌리려면 체크한 뒤 **원래대로**를 누릅니다.

**필요한 환경:** 64비트 Windows 10(1809 이상) 또는 11, NTFS 드라이브

## Windows 경고가 나오는 이유

이 프로그램에는 유료 인증서로 하는 서명이 없습니다. 그래서 처음 실행할 때 "Windows의 PC 보호" 같은 경고가 나올 수 있습니다. 만든 사람이 확인되지 않은 새 프로그램이라는 뜻입니다.

- 이 페이지에서 받은 파일인지 먼저 확인하세요.
- Releases에 적힌 SHA-256 값과 받은 파일의 값이 같은지 확인할 수 있습니다. PowerShell에서 `Get-FileHash 파일이름`을 실행하면 됩니다.
- 코드가 모두 공개되어 있으니 직접 확인하거나 빌드할 수 있습니다.
- **Windows 보안을 끄지 마세요.** 바이러스 이름이 표시되거나 불안하면 실행하지 말고 Issues에 알려 주세요.

## 압축 방식

| 방식 | 시험 파일 크기 (원본 425MB) |
|---|---|
| 빠름 | 233MB |
| 균형 (추천) | 217MB |
| 강함 | 208MB |
| 최대 | 168MB |

실제로 줄어드는 크기는 파일마다 다릅니다. 이미 압축된 파일은 거의 줄지 않습니다.

## 알아두세요

- 압축하면 읽기 속도가 느려져 게임 로딩이 길어지거나 끊길 수 있습니다. 그럴 때는 **원래대로**를 누르세요.
- DirectStorage를 쓰는 게임은 압축을 권하지 않습니다. 프로그램이 먼저 알려 줍니다.
- 게임이 업데이트되면 바뀐 파일의 압축이 풀릴 수 있습니다.
- 압축한 파일을 USB나 다른 PC로 복사하면 원래 크기로 복사됩니다.

## 개인정보

인터넷에 연결하는 기능이 없고, 어떤 정보도 외부로 보내지 않습니다. 직접 추가한 파일과 폴더의 경로만 내 PC의 `%LOCALAPPDATA%\GameSlim\folders.txt`에 저장됩니다.

## 코드 서명 정책 (Code signing policy)

**지금 배포하는 파일에는 아직 서명이 없습니다.** SignPath Foundation의 무료 서명을 신청하려고 준비하고 있습니다. 승인된 것은 아닙니다.

서명을 시작하면 다음 규칙을 지킵니다.

- 이 저장소의 공개된 코드로 GitHub Actions가 만든 파일만 서명합니다.
- 출시할 때마다 담당자가 내용을 확인하고 직접 승인합니다.
- 다른 사람이 제안한 변경은 담당자가 검토한 뒤에만 받아들입니다.

| 역할 | 담당 |
|---|---|
| 작성 (Authors) | [slimbox-dev](https://github.com/slimbox-dev) |
| 검토 (Reviewers) | [slimbox-dev](https://github.com/slimbox-dev) |
| 서명 승인 (Approvers) | [slimbox-dev](https://github.com/slimbox-dev) |

**Privacy policy:** This program will not transfer any information to other networked systems.

**Status:** Current releases are unsigned. We are preparing an application to SignPath Foundation; it has not been approved.

## 지우는 방법

설치하지 않는 프로그램이라 `파일 압축기.exe`를 지우면 됩니다. 저장된 목록까지 지우려면 `%LOCALAPPDATA%\GameSlim` 폴더도 지우세요. 압축한 파일은 프로그램을 지워도 그대로 열리지만, 원래 크기로 되돌리고 싶다면 지우기 전에 **원래대로**를 누르세요.

## 직접 빌드하기

Windows에 들어 있는 C# 컴파일러를 쓰므로 따로 설치할 것이 없습니다.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

압축 기능 시험은 `tests\test.ps1`로 실행합니다. 임시 폴더에 약 400MB를 만들어 쓰고, 통과하면 지웁니다.

## 라이선스

[MIT](LICENSE). Steam, Epic Games, GOG, Riot Games와 관련이 없는 개인 프로젝트입니다.
