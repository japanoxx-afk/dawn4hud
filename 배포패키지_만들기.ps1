# 배포용 통합 런처 압축(DoW4_통합런처.zip)을 이 폴더의 최신 파일로 다시 만듭니다.
# 사용: 이 파일을 우클릭 > PowerShell 에서 실행
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$name = 'DoW4_통합런처'
$tmp = Join-Path $env:TEMP ('DoW4Pkg_' + [guid]::NewGuid().ToString('N'))
$dst = Join-Path $tmp $name
New-Item -ItemType Directory -Force $dst, (Join-Path $dst 'mods\replay') | Out-Null
foreach ($f in 'DoW4Launcher.bat', 'DoW4Launcher.ps1', 'DoW4_DefaultBindings.json', 'version.json', '설치방법.txt') { Copy-Item (Join-Path $root $f) $dst }
# 이 PC 전용 값(게임 폴더 위치)은 빼고 기본 HUD 설정만 넣음
$ms = [IO.File]::ReadAllText((Join-Path $root 'DoW4_ModSettings.json'), [Text.Encoding]::UTF8) | ConvertFrom-Json
$ms.PSObject.Properties.Remove('GameDir')
[IO.File]::WriteAllText((Join-Path $dst 'DoW4_ModSettings.json'), ($ms | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
Copy-Item (Join-Path $root 'mods\BepInEx_pack') (Join-Path $dst 'mods\') -Recurse
Copy-Item (Join-Path $root 'DoW4_DefaultBindings.json') (Join-Path $dst 'mods\BepInEx_pack\BepInEx\config\') -Force
Set-Content (Join-Path $dst 'mods\replay\여기에_넣으면_오프라인_설치.txt') "인터넷이 안 되는 PC용: https://lunarmerlin.net/dow4/ 에서 받은 Dow4Observer-*.zip 을 이 폴더에 넣으면`r`n런처가 공식 사이트 대신 이 파일로 리플레이 플러그인을 설치합니다." -Encoding UTF8
$zip = Join-Path $root "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($tmp, $zip, 'Optimal', $false, (New-Object Text.UTF8Encoding($false)))
Remove-Item $tmp -Recurse -Force
"만들었습니다: $zip"
Read-Host '엔터를 누르면 닫힙니다'
