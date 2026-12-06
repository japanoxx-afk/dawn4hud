# dawn4hud

Dawn of War 4 용 개인 런처와 HUD 패치입니다.

- DoW4Launcher.bat / DoW4Launcher.ps1: 설정·단축키 백업과 되돌리기, 단축키 편집(유닛·건설·구조물 단축키 중복 허용), HUD 패치 설치/제거
- ResourceBarMover/: BepInEx 6 프리로더 패처. 자원창 이동, 부대창 2행 10열 배치, 선택 정보창 위치 조정 (화면 표시만 바꾸고 게임 로직은 건드리지 않음)

빌드: `dotnet build ResourceBarMover/ResourceBarMover.csproj -c Release` (BepInEx 6 be.793 IL2CPP 의 core DLL 참조 필요)

주의: 게임 파일에 모드 로더를 추가하는 방식이라 멀티플레이 파일 검사에 걸리지 않는다고 보장할 수 없습니다.