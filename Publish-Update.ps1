# 업데이트 배포 준비: 런처가 GitHub(main 브랜치의 dist 폴더)에서 받아 갈 파일과 version.json 을 만듭니다.
# 사용: powershell -ExecutionPolicy Bypass -File Publish-Update.ps1 -Notes "바뀐 내용"
# 그다음 git add dist version.json; git commit; git push 하면 다른 PC의 런처가 업데이트를 알립니다.
param([string]$Notes = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'

# 배포 파일 목록: 저장소 안 경로(src) -> 런처 폴더 기준 경로(dst)
$files = @(
    @{ src = 'DoW4Launcher.ps1'; dst = 'DoW4Launcher.ps1' },
    @{ src = 'DoW4Launcher.bat'; dst = 'DoW4Launcher.bat' },
    @{ src = 'DoW4_DefaultBindings.json'; dst = 'DoW4_DefaultBindings.json' },
    @{ src = 'ResourceBarMover\bin\Release\net6.0\ResourceBarMover.dll'; dst = 'mods\BepInEx_pack\BepInEx\patchers\ResourceBarMover.dll' },
    @{ src = 'DoW4_DefaultBindings.json'; dst = 'mods\BepInEx_pack\BepInEx\config\DoW4_DefaultBindings.json' }
)

New-Item -ItemType Directory -Force $dist | Out-Null
$entries = @()
foreach ($f in $files) {
    $from = Join-Path $root $f.src
    if (-not (Test-Path $from)) { throw "없는 파일: $from" }
    $name = Split-Path $f.dst -Leaf
    # 같은 이름이 겹치지 않게 dist 안에서는 dst 경로를 그대로 쓰되 mods 는 pack 으로 바꿈(.gitignore 의 mods/ 회피)
    $rel = ($f.dst -replace '^mods\\', 'pack\') -replace '\\', '/'
    $to = Join-Path $dist ($rel -replace '/', '\')
    New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
    Copy-Item $from $to -Force
    $entries += [ordered]@{ url = "dist/$rel"; dst = $f.dst; sha256 = (Get-FileHash $to -Algorithm SHA256).Hash.ToLower() }
}

# 버전: 날짜.당일번호 (예: 2026.12.9.1)
$verFile = Join-Path $root 'version.json'
$today = Get-Date
$n = 1
if (Test-Path $verFile) {
    $old = [IO.File]::ReadAllText($verFile, [Text.Encoding]::UTF8) | ConvertFrom-Json
    $ov = [version]$old.version
    if ($ov.Major -eq $today.Year -and $ov.Minor -eq $today.Month -and $ov.Build -eq $today.Day) { $n = $ov.Revision + 1 }
}
$version = "$($today.Year).$($today.Month).$($today.Day).$n"
$manifest = [ordered]@{ version = $version; notes = $Notes; files = $entries }
$json = $manifest | ConvertTo-Json -Depth 5
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $dist 'version.json'), $json, $utf8)
[IO.File]::WriteAllText($verFile, $json, $utf8)   # 이 PC의 런처도 최신으로 간주
"배포 준비 완료: 버전 $version ($($entries.Count)개 파일)"
