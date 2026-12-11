# InputBridge

LG webOS TV의 HDMI 입력을 Windows PC와 Mac mini에서 전환하는 로컬 앱. 첫 대상은 LG OLED 42C3이다.

## Mac에서 소스로 실행

.NET 10 SDK를 설치한 뒤 터미널에서 실행한다.

```sh
git clone https://github.com/EvanHexX/InputBridge.git
cd InputBridge
dotnet run
```

단축키에 연결할 폴더를 만들려면 저장소에서 `dotnet publish -c Release -o dist/portable`을 실행한다. 아래 macOS 단축어에서 이 폴더의 `Start-InputBridge.command` 절대 경로를 지정한다.

## 실행

- Windows x64에서는 단일 실행 파일 `InputBridge-windows-x64-1.2.exe`를 실행한다. ZIP을 사용한다면 파일 전체를 한 폴더로 풀고 그 폴더의 `Start-InputBridge.cmd`를 실행한다.
- Mac mini에서는 배포 폴더를 복사한 뒤 터미널에서 `cd`로 폴더에 들어가 `sh Start-InputBridge.command`를 실행한다. Finder에서 실행하려면 터미널에서 한 번 `chmod +x Start-InputBridge.command`를 실행한다.
- 배포 폴더에 실행 파일(`InputBridge.exe` / `InputBridge`)이 있으면 .NET을 따로 설치할 필요가 없다. DLL 배포본을 사용하려면 [.NET 10 ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)이 필요하다. macOS에서 ASP.NET Core Runtime 설치 옵션이 없으면 .NET 10 SDK를 설치한다.
- 실행하면 기본 브라우저가 열린다. 자동으로 열리지 않으면 터미널에 표시된 로컬 주소를 연다. 종료하려면 터미널에서 `Ctrl+C`를 누른다.

## 첫 연결과 사용

1. TV를 켜고 Windows PC, Mac mini, TV를 같은 로컬 네트워크에 연결한다.
2. 각 컴퓨터의 InputBridge에서 **TV 검색**을 누르고 목록에서 TV를 선택한다. TV에 연결 허용 팝업이 나오면 리모컨으로 허용한다.
3. 검색 결과가 없으면 TV 설정이나 공유기에서 TV의 로컬 IPv4 주소를 확인한 뒤 직접 입력하고 **페어링**을 누른다.
4. 화면에 표시된 **HDMI 입력** 버튼을 누른다. 어떤 포트가 어느 컴퓨터인지 TV의 HDMI 라벨이나 케이블로 확인한다.

TV IP가 바뀌거나 TV가 요청 권한을 거부하면 앱의 연결 설정에서 다시 페어링하고 TV의 연결 요청을 허용한다. 페어링 정보는 Windows의 `%LOCALAPPDATA%\InputBridge\tv.json`, macOS의 `~/Library/Application Support/InputBridge/tv.json`에 저장된다. TV 초기화 등으로 같은 IP에서 인증서가 바뀌면 TV와 주소를 확인한 뒤 앱을 종료하고 이 파일을 이동한 다음 다시 페어링한다.

## 단축키

InputBridge 화면에서 `1`–`4`는 연결된 HDMI 포트를 바로 선택하고, `N`은 현재 입력 다음에 있는 연결된 포트를 선택한다. 두 포트가 연결되어 있으면 `N`으로 번갈아 전환할 수 있다. TV가 현재 입력 조회에 권한을 요구하면 앱에서 다시 페어링한다.

### Windows 전역 단축키

키맵 프로그램에서 실행할 파일을 고를 수 있다면, Windows ZIP을 풀고 `Switch-InputBridge.cmd`를 지정한다. 인자 없이 실행하면 다음 연결 입력으로 전환한다. 프로그램이 인자도 받는다면 `HDMI_3`처럼 포트 ID를 지정할 수 있다.

### Windows 바로 가기 키

Windows ZIP을 풀고 그 폴더에서 PowerShell을 연다. 다음 명령은 바탕 화면에 바로 가기를 만들고 `Ctrl+Alt+F9`에 다음 연결 입력 전환을 지정한다.

```powershell
.\New-InputBridgeShortcut.ps1 -Target next -Hotkey 'CTRL+ALT+F9'
```

특정 포트용으로는 `-Target HDMI_3 -Hotkey 'CTRL+ALT+3'`처럼 입력한다. 단일 EXE를 쓴다면 스크립트의 `-ExecutablePath`에 그 파일의 전체 경로를 지정한다. 스크립트 대신 EXE의 바로 가기를 바탕 화면에 만들고 **속성 → 대상** 끝에 ` --switch next`를 추가한 뒤 **바로 가기 키**를 지정해도 된다. 앱 창이 닫혀 있어도 동작한다. [Windows 바로 가기 문서](https://learn.microsoft.com/en-us/troubleshoot/windows-client/admin-development/create-desktop-shortcut-with-wsh)

### macOS 전역 단축키

1. **단축어**에서 새 단축어를 만들고 **셸 스크립트 실행** 동작을 추가한다.
2. 실제 배포 폴더 경로로 바꿔 다음 명령을 입력한다. 특정 포트용이면 `next`를 `HDMI_3`처럼 바꾼다.

   ```sh
   /bin/sh "$HOME/Applications/InputBridge/Start-InputBridge.command" --switch next
   ```

3. 단축어의 **세부사항 → 키보드 단축키 추가**에서 조합을 지정한다. 셸 실행이 차단되면 단축어 설정의 **고급 → 스크립트 실행 허용**을 확인한다. [키보드 단축키 추가](https://support.apple.com/guide/shortcuts-mac/run-a-shortcut-while-working-on-your-mac-apd163eb9f95/mac) · [셸 스크립트 실행 설정](https://support.apple.com/guide/shortcuts-mac/advanced-shortcuts-settings-apdfeb05586f/mac)

각 컴퓨터에서 한 번 페어링하면 OS 단축키는 저장된 연결을 사용한다.

## 빌드

```sh
dotnet run --project InputBridge.csproj
dotnet publish InputBridge.csproj -c Release -o dist/portable
dotnet publish InputBridge.csproj -c Release -r win-x64 --self-contained -p:UseAppHost=true -o dist/win-x64
dotnet publish InputBridge.csproj -c Release -r win-x64 --self-contained -p:UseAppHost=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=embedded -o dist/win-x64-single
dotnet publish InputBridge.csproj -c Release -r osx-arm64 --self-contained -p:UseAppHost=true -o dist/osx-arm64
```

Intel Mac은 `osx-x64`, Windows on Arm은 `win-arm64`를 사용한다. 발행 폴더에 시작 스크립트가 함께 생성된다.

## 구현

- 브라우저 화면은 `127.0.0.1`에만 열리고, 각 컴퓨터에서 TV에 직접 연결한다.
- `TvDiscovery.cs`는 SSDP 멀티캐스트로 LG webOS TV를 찾고 TV가 이름을 알리면 IP와 함께 표시한다.
- `WebOsClient.cs`가 TV 로컬 SSAP의 WSS 3001 포트에서 등록, 입력 목록 조회, 전환을 처리한다. 첫 페어링에서 받은 인증서 지문과 클라이언트 키를 저장하고 재접속 시에 재사용한다.
- TV가 `tv/switchInput` 요청에 401을 반환하면 해당 HDMI 포트의 webOS 앱을 실행한다. 이를 위해 TV에 `LAUNCH` 권한을 함께 요청한다.
- 추후 ESP에 물리 스위치를 연결할 때는 해당 기기에서 대시보드 없이 SSAP를 구현할 수 있다. 현재 범위는 화면 입력 전환이다.

프로토콜 참고 자료는 [Home Assistant LG webOS TV 연동](https://www.home-assistant.io/integrations/webostv/)과 [aiowebostv SSAP 엔드포인트](https://github.com/home-assistant-libs/aiowebostv/blob/main/aiowebostv/endpoints.py)다.
