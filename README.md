# Qishui-discord-RPC

Windows의 汽水音乐(Qishui / Soda Music) PC 앱에서 곡명·가수·재생 시간을 읽어 Discord에 **汽水音乐 듣는 중 → 곡 제목 → 아티스트 이름** 순서로 표시합니다. Node.js 22 이상과 Discord PC 앱이 필요합니다. 추가 패키지 설치는 필요하지 않습니다.

## 설치 EXE

- `dist/Qishui-Discord-Presence-Setup-1.0.1.exe`: 설치 프로그램. Node.js 런타임을 포함하므로 설치본 사용자는 Node.js를 따로 설치하지 않아도 됩니다.
- `dist/Qishui-Discord-Presence-Uninstall-1.0.1.exe`: 삭제 프로그램. 설치 폴더의 `Uninstall.exe`나 Windows 앱 목록에서도 삭제할 수 있습니다.
- Windows 10/11 64비트용이며 관리자 권한 없이 `%LOCALAPPDATA%\Programs\QishuiDiscordPresence`에 설치합니다.
- 설치 화면에서 바탕 화면 바로 가기, Windows 시작 시 자동 실행, 설치 후 실행을 선택할 수 있습니다. 자동 실행은 기본 해제되어 있습니다.
- 실행하면 트레이 아이콘이 나타납니다. 메뉴에서 연동 켜기/끄기, 자동 실행, 설정, 로그, 종료를 선택합니다. 설정을 수정한 뒤에는 연동을 껐다 켜면 적용됩니다.
- 로그는 `%LOCALAPPDATA%\QishuiDiscordPresence`에 저장합니다. 삭제 시 이 프로그램이 설치한 파일과 로그, 바로 가기, 등록 정보만 제거하며 汽水音乐·Discord·사용자가 추가한 파일은 제거하지 않습니다.
- 개인 빌드로 코드 서명은 포함하지 않습니다. 포함된 Node.js의 라이선스는 설치 폴더의 `runtime/LICENSE`에 있습니다.

다시 빌드하려면 Node.js가 설치된 개발 PC에서 다음 명령을 실행합니다. Windows 기본 .NET Framework 컴파일러만 사용하며 별도 설치 도구가 필요하지 않습니다.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File packaging/build.ps1
```

`-TestBuild`로 빌드하면 `.build/test`의 별도 경로와 별도 삭제 등록 정보로 설치를 검증합니다. 이 테스트 빌드의 트레이는 읽기 전용 진단 모드로 실행하여 실제 Discord 연동을 방해하지 않습니다.

중국어·한글 경로의 바로 가기 생성과 삭제는 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File packaging/test-shortcuts.ps1`로 별도 검증합니다. 설치 실패의 상세 기록은 `%LOCALAPPDATA%\QishuiDiscordPresence\setup-error.log`에 저장합니다.

## 실행

1. `config.json`의 `clientId`에 Discord Developer Portal → Applications → 앱 → General Information의 **Application ID**를 입력합니다. 현재 전달받은 ID가 설정되어 있습니다. 활동 이름과 회원 목록의 상태 문구에는 `汽水音乐`을 사용합니다.
2. 汽水音乐이 이미 일반 실행 중이면 트레이 메뉴에서 종료합니다.
3. `start.cmd`를 실행하고 汽水音乐에서 곡을 재생합니다. 이후에도 이 파일로 시작하면 접근성 옵션이 적용됩니다.
4. Discord 설정에서 활동 상태 공유를 켭니다. 콘솔에서 `Ctrl+C`를 누르거나 `stop.cmd`를 실행하면 연동이 종료됩니다. 중복 실행은 자동으로 막습니다.

기본값 `activityType: 2`는 음악 **듣는 중**입니다. 게임과 같은 **플레이 중** 표시는 `0`으로 변경합니다. 계정 토큰이나 Bot Token은 사용하지 않습니다. 음악 정보를 전달하는 방식은 Discord의 로컬 Rich Presence IPC입니다. Spotify의 공식 연동 및 같이 듣기 기능은 제공하지 않습니다.

## 동작과 제한

- 汽水音乐의 Windows 미디어 세션에서 재생/일시정지 상태·곡명·아티스트·재생 시간을 우선 읽습니다. 기본 0.2초 간격으로 확인하며, 일시정지 신호를 받으면 무음 대기 없이 활동을 지웁니다. 곡과 일치하는 QueueCache 정보에서 커버를 가져옵니다. 앱 파일을 수정하지 않습니다.
- Windows 미디어 세션을 제공하지 않는 버전에서는 현재 곡 ID·Windows 접근성·Core Audio 출력 음량으로 대체합니다. 이 대체 경로에서만 무음이 약 6초간 이어지면 활동을 지웁니다. 직접 재생 상태를 읽는 경로에서는 음소거나 곡의 무음 구간 때문에 활동을 지우지 않습니다. 다른 앱의 미디어 세션이나 소리는 사용하지 않습니다.
- 앱 로컬 QueueCache에 현재 곡의 앨범 이미지가 있으면 함께 표시합니다. 이전 앱 실행에서 남은 현재 곡 정보는 사용하지 않습니다. 재생 여부는 캐시와 별도로 오디오 세션에서 확인합니다.
- Discord에 시작·종료 시간을 함께 보내 재생 막대를 표시합니다. 창이 가려져 화면에 이전 곡이 남아 있으면 새 곡의 전환 시점과 오디오 재생 상태로 경과 시간을 추정합니다. 이때 탐색이나 연동 시작 전의 일시정지로 인해 오차가 생길 수 있으며, 화면에서 같은 곡의 시간을 읽으면 다시 맞춥니다.
- 여러 곡이 보이지만 현재 곡을 확정할 수 없는 화면에서는 잘못된 곡을 표시하지 않도록 활동을 지웁니다.
- 앱을 직접 다시 열어 접근성 옵션이 빠지면 곡을 읽지 못합니다. 완전히 종료 후 `start.cmd`로 다시 실행하세요.

## 확인

```powershell
node --test
node src/index.mjs --diagnose
```

`diagnose`는 Discord 상태를 변경하지 않고 감지한 곡과 재생 상태만 출력합니다. `node src/index.mjs --diagnose --once`로 한 번만 확인할 수 있습니다.

참고: [Discord IPC/RPC 문서](https://github.com/discord/discord-api-docs/blob/main/developers/topics/rpc.mdx), [Windows MSAA](https://learn.microsoft.com/en-us/windows/win32/winauto/microsoft-active-accessibility).
