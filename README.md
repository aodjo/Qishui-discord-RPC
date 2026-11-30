# Qishui-discord-RPC

汽水音乐(Qishui Music)에서 듣는 음악을 Discord에 표시하는 Windows용 프로그램입니다.
곡 제목, 아티스트, 커버 이미지, 재생 막대를 지원합니다.

## 사용 방법

1. [Releases](https://github.com/aodjo/Qishui-discord-RPC/releases/latest)에서 `Qishui-Discord-Presence-Setup-1.0.1.exe`를 받아 설치합니다.
2. Discord와 汽水音乐을 실행하고 음악을 재생합니다.
3. Discord 설정에서 활동 상태 공유를 켭니다.

트레이 아이콘에서 연동 켜기·끄기, 자동 실행, 설정을 관리할 수 있습니다.
삭제는 Windows 앱 목록 또는 `Qishui-Discord-Presence-Uninstall-1.0.1.exe`로 진행합니다.

Windows 10/11 64비트용이며, 설치본에는 Node.js가 포함되어 있습니다.
EXE는 Releases에서 받거나, 아래 빌드 명령으로 `dist` 폴더에 생성할 수 있습니다.

## 소스 실행 및 빌드

Node.js 22 이상이 필요합니다. Discord Application ID는 `config.json`의 `clientId`에서 설정합니다.

```powershell
node src/index.mjs
node --test
powershell.exe -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1
```
