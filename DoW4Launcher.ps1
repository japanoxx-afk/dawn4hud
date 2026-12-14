# Dawn of War 4 런처: 설정 백업/롤백 + 단축키 편집기(유닛/건설/구조물 단축키 중복 허용)
# 게임 설치 폴더의 파일은 전혀 수정하지 않습니다. 문서\DawnOfWar4 의 사용자 설정 파일만 다룹니다.
param(
    [string]$SettingsDir,
    [string]$BackupRoot,
    [switch]$NoGui,
    [int]$StartTab = 0
)

$ErrorActionPreference = 'Stop'
# 창 없이 실행되므로, 예상치 못한 오류는 메시지 창으로 알림(조용히 꺼지지 않도록)
trap { try { Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.MessageBox]::Show("런처 오류: $_
위치: $($_.InvocationInfo.PositionMessage)", 'DoW4 런처') | Out-Null } catch { }; break }
$AppId = '2272360'
$Docs = [Environment]::GetFolderPath('MyDocuments')
if (-not $SettingsDir) {
    $SettingsDir = Join-Path $Docs 'DawnOfWar4'
    if (-not (Test-Path $SettingsDir)) { $SettingsDir = Join-Path $env:USERPROFILE 'Documents\DawnOfWar4' }
}
if (-not $BackupRoot) { $BackupRoot = Join-Path (Split-Path $SettingsDir -Parent) 'DoW4_Backups' }
$SettingFiles = @('game_settings.json', 'HotkeyPreset_Custom.json', 'InputOverrides.json', 'UserProfile.bytes')
$PresetFile = Join-Path $SettingsDir 'HotkeyPreset_Custom.json'
$OverrideFile = Join-Path $SettingsDir 'InputOverrides.json'
$DesiredFile = Join-Path $BackupRoot 'my_hotkeys.json'
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# 서로 같은 키를 써도 되는 그룹(유닛 명령 / 건설 메뉴 / 구조물 명령은 독립적으로 동작)
$IndependentGroups = @('InGameCommands', 'InGameCommandsBuilding', 'InGameCommandsWargear', 'InGameStructureCommands')
$GroupNames = @{
    'Camera' = '카메라'; 'Gameplay' = '게임플레이'; 'UI' = 'UI'
    'InGameCommands' = '유닛 명령'; 'InGameCommandsBuilding' = '건설 메뉴'; 'InGameCommandsWargear' = '워기어'; 'InGameStructureCommands' = '구조물 명령'
}

# 동작의 한글 이름. 런처의 단축키 탭에서 우클릭 > '이름 바꾸기'로 고치면 DoW4_HotkeyNames.json 에 저장됩니다.
$NamesFile = Join-Path $PSScriptRoot 'DoW4_HotkeyNames.json'
$DefaultNames = [ordered]@{
    'Camera/MoveCameraUp' = '카메라 위로 이동'; 'Camera/MoveCameraLeft' = '카메라 왼쪽 이동'
    'Camera/MoveCameraDown' = '카메라 아래로 이동'; 'Camera/MoveCameraRight' = '카메라 오른쪽 이동'
    'Camera/KeyboardRotateCW' = '카메라 시계 방향 회전'; 'Camera/KeyboardRotateCCW' = '카메라 반시계 방향 회전'
    'Camera/ZoomIn' = '카메라 확대'; 'Camera/ZoomOut' = '카메라 축소'; 'Camera/FreeLook' = '자유 시점'
    'Gameplay/SelectHq' = '본부 선택'; 'UI/DeployReserve' = '예비대 배치'
    'Gameplay/OpenBuildMenu' = '건설 메뉴 열기'; 'Gameplay/CycleMainSelection' = '선택 순환'
    'Gameplay/SaveGame' = '게임 저장'; 'Gameplay/LoadGame' = '게임 불러오기'; 'Gameplay/QueueOrder' = '명령 예약'
    'Gameplay/Pause' = '일시정지'; 'Gameplay/SelectProd1' = '생산 건물 1 선택'; 'Gameplay/SelectProd2' = '생산 건물 2 선택'
    'Gameplay/SelectProd3' = '생산 건물 3 선택'; 'Gameplay/SelectResearch' = '연구 건물 선택'
    'UI/FocusNotification' = '알림 위치로 이동'
    'InGameCommands/Order_Slot_1' = '후퇴'; 'InGameCommands/Order_Slot_2' = '공격이동'; 'InGameCommands/Order_Slot_3' = '정지'
    'InGameCommands/ToggleCombatStance' = '전투 태세 전환'
}
function Get-ActionNames {
    $n = [ordered]@{}
    foreach ($k in $DefaultNames.Keys) { $n[$k] = $DefaultNames[$k] }
    if (Test-Path $NamesFile) {
        try {
            $j = [IO.File]::ReadAllText($NamesFile, [Text.Encoding]::UTF8) | ConvertFrom-Json
            foreach ($p in $j.PSObject.Properties) { $n[$p.Name] = $p.Value }
        } catch { }
    }
    return $n
}
function Save-ActionName([string]$action, [string]$name) {
    $j = [ordered]@{}
    if (Test-Path $NamesFile) {
        try { foreach ($p in ([IO.File]::ReadAllText($NamesFile, [Text.Encoding]::UTF8) | ConvertFrom-Json).PSObject.Properties) { $j[$p.Name] = $p.Value } } catch { }
    }
    if ($name) { $j[$action] = $name } else { $j.Remove($action) }
    [IO.File]::WriteAllText($NamesFile, ($j | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
}
# 이름이 정해지지 않은 슬롯은 '유닛 명령 슬롯 2'처럼 표시 (번호는 파일 그대로)
function Get-ActionLabel([string]$action, $names) {
    if (-not $names) { $names = Get-ActionNames }
    if ($names.Contains($action) -and $names[$action]) { return $names[$action] }
    $short = ($action -split '/', 2)[1]
    if ($short -match '^Structure_Slot_(\d+)$') { return "유닛$([int]$Matches[1] + 1)생산" }
    if ($short -match '^Building_Slot_(\d+)$') { return "구조물$([int]$Matches[1] + 1)건설" }
    if ($short -match '^Order_Slot_(\d+)$') {
        $n = [int]$Matches[1]
        if ($n -ge 5 -and $n -le 9) { return "능력 사용 $($n - 4)" }
        if ($n -ge 10 -and $n -le 14) { return "능력 사용 $($n - 9) (Ctrl 조합)" }
        return "유닛 명령 슬롯 $n"
    }
    if ($short -match '^Wargear_Attach_Slot_(\d+)$') { return "워기어 장착 $([int]$Matches[1] + 1) (Ctrl 조합)" }
    if ($short -match '^Structure_Order_Slot_(\d+)$') { return "구조물 명령 $([int]$Matches[1] + 1)" }
    if ($short -match '^Structure_Skill_(\d+)$') { return "구조물 스킬 $([int]$Matches[1] + 1)" }
    if ($short -match '^Structure_Research_(\d+)$') { return "연구 $([int]$Matches[1] + 1)" }
    if ($short -match '^Reserve_Slot_(\d+)$') { return "예비대 $([int]$Matches[1] + 1)" }
    if ($short -match '^Wargear_Slot_(\d+)$') { return "워기어 구매 $([int]$Matches[1] + 1)" }
    if ($short -match '^stratagem_skill_(\d+)$') { return "전략 스킬 $([int]$Matches[1] + 1)" }
    return $short
}

# ---------------- 백업 / 롤백 ----------------
function New-SettingsBackup([string]$Label = '수동') {
    $stamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
    $safe = ($Label -replace '[\\/:*?"<>|]', '_')
    $dir = Join-Path $BackupRoot "$stamp`_$safe"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    foreach ($f in $SettingFiles) {
        $src = Join-Path $SettingsDir $f
        if (Test-Path $src) { Copy-Item $src (Join-Path $dir $f) -Force }
    }
    return $dir
}

function Get-SettingsBackups {
    if (-not (Test-Path $BackupRoot)) { return @() }
    @(Get-ChildItem $BackupRoot -Directory | Sort-Object Name -Descending)
}

function Restore-SettingsBackup([string]$BackupDir) {
    if (-not (Test-Path $BackupDir)) { throw "백업 폴더가 없습니다: $BackupDir" }
    $safety = New-SettingsBackup '롤백직전_자동'
    foreach ($f in $SettingFiles) {
        $src = Join-Path $BackupDir $f
        if (Test-Path $src) { Copy-Item $src (Join-Path $SettingsDir $f) -Force }
    }
    return $safety
}

# ---------------- 단축키 파일 ----------------
# HotkeyPreset_Custom.json 에는 '기본값에서 바꾼 키'만 저장됩니다. 그래서 게임 데이터에서 읽어 둔
# 기본 단축키 목록(DoW4_DefaultBindings.json)에 사용자 파일을 덮어 전체 목록을 만듭니다.
$DefaultsFile = Join-Path $PSScriptRoot 'DoW4_DefaultBindings.json'
function New-BindingRow($id, $action, $path, $defaultPath, [bool]$inPreset, $modifier = '') {
    $grp = ($action -split '/')[0]
    # 게임 파일에는 워기어 키가 건설 메뉴 이름으로 저장돼 있지만 실제로는 워기어(U) 창의 키
    if (($action -split '/', 2)[1] -like 'Wargear_*') { $grp = 'InGameCommandsWargear' }
    [pscustomobject]@{
        Id = $id; Action = $action; Group = $grp
        GroupName = $(if ($GroupNames[$grp]) { $GroupNames[$grp] } else { $grp })
        Path = $path; OriginalPath = $path; DefaultPath = $defaultPath; InPreset = $inPreset; Secondary = $false
        Modifier = $(if ($modifier) { "$modifier" } else { '' })   # Ctrl 조합 키: 이 행은 조합의 '키' 부분만 바꿈
    }
}
function Read-Bindings {
    $preset = @{}
    # 게임에서 단축키를 한 번도 바꾸지 않은 PC에는 이 파일이 없음 -> 기본값만 사용
    if (Test-Path $PresetFile) { foreach ($b in ([IO.File]::ReadAllText($PresetFile) | ConvertFrom-Json).bindings) { $preset[$b.id] = $b } }
    $rows = New-Object System.Collections.ArrayList
    $seen = @{}
    if (Test-Path $DefaultsFile) {
        foreach ($d in ([IO.File]::ReadAllText($DefaultsFile, [Text.Encoding]::UTF8) | ConvertFrom-Json).bindings) {
            $inP = $preset.ContainsKey($d.id)
            $path = if ($inP) { $preset[$d.id].path } else { $d.path }
            $row = New-BindingRow $d.id $d.action $path $d.path $inP $d.modifier
            if ($seen.ContainsKey($d.action)) { $row.Secondary = $true }
            $seen[$d.action] = $true
            [void]$rows.Add($row)
        }
    }
    # 기본 목록에 없는 항목(게임 업데이트로 새로 생긴 키 등)은 파일 내용 그대로 추가
    $known = @{}; foreach ($r in $rows) { $known[$r.Id] = $true }
    foreach ($id in $preset.Keys) {
        if ($known.ContainsKey($id)) { continue }
        $b = $preset[$id]
        $row = New-BindingRow $b.id $b.action $b.path $null $true
        if ($seen.ContainsKey($b.action)) { $row.Secondary = $true }
        $seen[$b.action] = $true
        [void]$rows.Add($row)
    }
    # 유닛 명령 / 건설 메뉴 / 구조물 명령을 위에, 카메라 등은 아래에 표시
    $order = @{ 'InGameCommands' = 0; 'InGameCommandsBuilding' = 1; 'InGameCommandsWargear' = 1.5; 'InGameStructureCommands' = 2; 'Gameplay' = 3; 'UI' = 4; 'Camera' = 5 }
    $i = 0
    $rows | ForEach-Object { [pscustomobject]@{ R = $_; K = $(if ($order.ContainsKey($_.Group)) { $order[$_.Group] } else { 9 }); I = $i++ } } |
        Sort-Object K, I | ForEach-Object { $_.R }
}

# 'Order_Slot_3' -> 'Order_Slot' 처럼 같은 종류의 슬롯끼리 묶음
function Get-Family([string]$action) { (($action -split '/', 2)[1]) -replace '_?\d+$', '' }
function Test-CanShare($a, $b) {
    $ia = $IndependentGroups -contains $a.Group; $ib = $IndependentGroups -contains $b.Group
    if (-not ($ia -and $ib)) { return $false }          # 카메라/게임플레이/UI 키와 겹치면 표시
    if ($a.Group -ne $b.Group) { return $true }         # 유닛 명령 / 건설 메뉴 / 구조물 명령끼리는 자유
    return (Get-Family $a.Action) -ne (Get-Family $b.Action)   # 같은 그룹이라도 다른 메뉴(생산/연구/스킬 등)는 허용
}

# 같은 키가 '실제로 문제가 되는' 조합만 충돌로 표시
function Get-Conflicts($bindings) {
    $result = @{}
    $withKey = @($bindings | Where-Object { $_.Path })
    foreach ($a in $withKey) {
        $list = @()
        foreach ($b in $withKey) {
            if ($a.Id -eq $b.Id -or $a.Path -ne $b.Path -or $a.Modifier -ne $b.Modifier) { continue }
            if ($a.Action -eq $b.Action) { continue }   # 같은 동작의 보조 키
            if (Test-CanShare $a $b) { continue }
            $list += (Get-ActionLabel $b.Action $script:Names)
        }
        if ($list.Count) { $result[$a.Id] = ($list -join ', ') }
    }
    return $result
}

# 파일 형식을 그대로 두고 해당 id 의 "path" 값만 바꿈
function Set-PathInText([string]$text, [string]$id, [string]$newPath, [string]$file) {
    $pat = '("id":"' + [regex]::Escape($id) + '","path":")[^"]*(")'
    $r = [regex]$pat
    if (-not $r.IsMatch($text)) { throw "바인딩 id 를 찾지 못했습니다 ($file): $id" }
    return $r.Replace($text, { param($m) $m.Groups[1].Value + $newPath + $m.Groups[2].Value }, 1)
}

function Save-Bindings($bindings) {
    if (-not (Test-Path $PresetFile)) { New-Item -ItemType Directory -Force (Split-Path $PresetFile -Parent) | Out-Null; [IO.File]::WriteAllText($PresetFile, '{"bindings":[]}', $Utf8NoBom) }
    $text = [IO.File]::ReadAllText($PresetFile)
    $added = @()
    foreach ($b in @($bindings | Where-Object { $_.Path -ne $_.OriginalPath })) {
        if ($b.InPreset) { $text = Set-PathInText $text $b.Id $b.Path $PresetFile }
        else {
            # 게임이 쓰는 것과 같은 형식으로 새 항목 추가
            $added += '{"action":"' + $b.Action + '","id":"' + $b.Id + '","path":"' + $b.Path + '","interactions":"null","processors":"null"}'
            $b.InPreset = $true
        }
    }
    if ($added.Count) {
        $end = $text.LastIndexOf(']')
        if ($end -lt 0) { throw '단축키 파일 형식을 알 수 없습니다.' }
        $before = $text.Substring(0, $end).TrimEnd()
        $sep = if ($before.EndsWith('[')) { '' } else { ',' }
        $text = $before + $sep + ($added -join ',') + $text.Substring($end)
    }
    $null = $text | ConvertFrom-Json   # 저장 전에 JSON 이 깨지지 않았는지 확인
    [IO.File]::WriteAllText($PresetFile, $text, $Utf8NoBom)

    # 이번에 바꾼 키만: 예전 형식의 InputOverrides.json 에 같은 id 가 있으면 값이 엇갈리지 않도록 같이 맞춤
    if (Test-Path $OverrideFile) {
        $otext = [IO.File]::ReadAllText($OverrideFile)
        $changed = $false
        foreach ($b in @($bindings | Where-Object { $_.Path -ne $_.OriginalPath })) {
            $pat = '("' + [regex]::Escape($b.Id) + '"\s*:\s*")[^"]*(")'
            $r = [regex]$pat
            if ($r.IsMatch($otext)) {
                $p = $b.Path
                $otext = $r.Replace($otext, { param($m) $m.Groups[1].Value + $p + $m.Groups[2].Value }, 1)
                $changed = $true
            }
        }
        if ($changed) {
            $null = $otext | ConvertFrom-Json
            [IO.File]::WriteAllText($OverrideFile, $otext, $Utf8NoBom)
        }
    }
}

# '내 단축키' 저장/재적용 (게임 메뉴에서 저장해 중복이 지워졌을 때 복구용)
function Save-DesiredLayout($bindings) {
    New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null
    $map = [ordered]@{}
    foreach ($b in $bindings) { $map[$b.Id] = $b.Path }
    [IO.File]::WriteAllText($DesiredFile, ($map | ConvertTo-Json), $Utf8NoBom)
}

function Apply-DesiredLayout {
    if (-not (Test-Path $DesiredFile)) { return 0 }
    $want = [IO.File]::ReadAllText($DesiredFile) | ConvertFrom-Json
    $bindings = @(Read-Bindings)
    $n = 0
    foreach ($b in $bindings) {
        $p = $want.PSObject.Properties[$b.Id]
        if ($p -and $p.Value -ne $b.Path) { $b.Path = $p.Value; $n++ }
    }
    if ($n -gt 0) { New-SettingsBackup '재적용직전_자동' | Out-Null; Save-Bindings $bindings }
    return $n
}

function Test-GameRunning { [bool](Get-Process -Name 'DawnOfWar4' -ErrorAction SilentlyContinue) }

# ---------------- 자원창 이동 패치 (BepInEx + ResourceBarMover) ----------------
# 게임 폴더 자동 찾기: Steam 설치 경로와 모든 Steam 라이브러리(libraryfolders.vdf)를 확인
function Find-GameExeDir {
    $roots = New-Object System.Collections.Generic.List[string]
    foreach ($k in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam') {
        try { $v = Get-ItemProperty $k -ErrorAction Stop; foreach ($n in 'SteamPath', 'InstallPath') { if ($v.$n) { $roots.Add(($v.$n -replace '/', '\')) } } } catch { }
    }
    $roots.Add('C:\Program Files (x86)\Steam')
    $libs = New-Object System.Collections.Generic.List[string]
    foreach ($r in $roots | Select-Object -Unique) {
        $libs.Add($r)
        $vdf = Join-Path $r 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) { foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) { $libs.Add(($m.Groups[1].Value -replace '\\\\', '\')) } }
    }
    foreach ($l in $libs | Select-Object -Unique) {
        $d = Join-Path $l 'steamapps\common\DawnOfWar4\DawnOfWar4'
        if (Test-Path (Join-Path $d 'DawnOfWar4.exe')) { return $d }
    }
    return $null
}
# 사용자가 고른 폴더(게임 폴더 또는 그 안의 DawnOfWar4 폴더)를 실행 파일 폴더로 바꿈
function Resolve-GameExeDir([string]$dir) {
    if (-not $dir) { return $null }
    foreach ($d in @($dir, (Join-Path $dir 'DawnOfWar4'))) { if (Test-Path (Join-Path $d 'DawnOfWar4.exe')) { return $d } }
    return $null
}
function Set-GameDir([string]$d) {
    $script:GameExeDir = $d
    $script:ModCfg = if ($d) { Join-Path $d 'BepInEx\config\seo.dow4.resourcebarmover.cfg' } else { $null }
}
$ModPack = Join-Path $PSScriptRoot 'mods\BepInEx_pack'
$ModSettingsFile = Join-Path $PSScriptRoot 'DoW4_ModSettings.json'
$ModTopLevel = @('BepInEx', 'dotnet', '.doorstop_version', 'changelog.txt', 'doorstop_config.ini', 'winhttp.dll')

function Test-ModInstalled { [bool]$GameExeDir -and (Test-Path (Join-Path $GameExeDir 'winhttp.dll')) -and (Test-Path (Join-Path $GameExeDir 'BepInEx\patchers\ResourceBarMover.dll')) }

$DefTarget = 'WindowContainer/InGameHud/InGameHud/ResourceBar/Container/Resources'
$DefAnchor = 'WindowContainer/InGameHud/InGameHud/UnitBar/UIArt_UnitBarFrameContainer'
function Get-ModSettings {
    $s = [ordered]@{ Enabled = $true; TargetPath = $DefTarget; AnchorPath = $DefAnchor; OffsetX = 10; OffsetY = 0; GridEnabled = $true; GridColumns = 10; GridRowGap = 4; SideEnabled = $true }
    if (Test-Path $ModSettingsFile) {
        try { $j = [IO.File]::ReadAllText($ModSettingsFile, [Text.Encoding]::UTF8) | ConvertFrom-Json; foreach ($p in $j.PSObject.Properties) { $s[$p.Name] = $p.Value } } catch { }
    }
    # 경로가 비면 HUD 패치가 자원창·부대창을 못 찾아 HUD 가 원래대로 보였음: 빈 경로는 기본 경로로
    if ([string]::IsNullOrWhiteSpace([string]$s.TargetPath)) { $s.TargetPath = $DefTarget }
    if ([string]::IsNullOrWhiteSpace([string]$s.AnchorPath)) { $s.AnchorPath = $DefAnchor }
    $s.Remove('Spectator')
    return $s
}

function Save-ModSettings($s) {
    [IO.File]::WriteAllText($ModSettingsFile, ($s | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
    if ($ModCfg -and (Test-Path (Split-Path $ModCfg -Parent))) {
        $inv = [Globalization.CultureInfo]::InvariantCulture
        $cfg = @(
            '## DoW4 ResourceBar Mover (런처가 작성)', '', '[Debug]', 'ClassDump = false', '',
            '[Move]',
            "Enabled = $(([bool]$s.Enabled).ToString().ToLower())",
            "TargetPath = $($s.TargetPath)",
            "AnchorPath = $($s.AnchorPath)",
            "OffsetX = $(([double]$s.OffsetX).ToString($inv))",
            "OffsetY = $(([double]$s.OffsetY).ToString($inv))", '',
            '[Grid]',
            "Enabled = $(([bool]$s.GridEnabled).ToString().ToLower())",
            "Columns = $([int]$s.GridColumns)",
            "RowGap = $(([double]$s.GridRowGap).ToString($inv))", '',
            '[Side]',
            "Enabled = $(([bool]$s.SideEnabled).ToString().ToLower())", ''
        ) -join "`r`n"
        [IO.File]::WriteAllText($ModCfg, $cfg, (New-Object System.Text.UTF8Encoding($false)))
    }
}

$savedDir = Resolve-GameExeDir ([string](Get-ModSettings).GameDir)
Set-GameDir $(if ($savedDir) { $savedDir } else { Find-GameExeDir })

# interop 생성이 실패했던 흔적(UnityEngine.CoreModule 없음)이 있으면 지워 다음 실행 때 다시 만들게 함
function Reset-FailedInterop {
    $interop = Join-Path $GameExeDir 'BepInEx\interop'
    if ((Test-Path $interop) -and -not (Test-Path (Join-Path $interop 'UnityEngine.CoreModule.dll'))) { Remove-Item $interop -Recurse -Force -ErrorAction SilentlyContinue }
}
function Install-Mod {
    if (Test-GameRunning) { throw '게임을 종료한 뒤 설치하세요.' }
    if (-not $GameExeDir -or -not (Test-Path (Join-Path $GameExeDir 'DawnOfWar4.exe'))) { throw "게임 폴더를 찾지 못했습니다. [게임 폴더 선택]으로 Dawn of War 4 설치 폴더를 지정하세요." }
    if (-not (Test-Path $ModPack)) { throw "패치 파일이 없습니다: $ModPack" }
    $hasLoader = Test-Path (Join-Path $GameExeDir 'BepInEx\core\BepInEx.Unity.IL2CPP.dll')   # 리플레이 플러그인 등이 이미 깐 BepInEx 면 그대로 덮어써도 됨
    if (-not (Test-ModInstalled) -and -not $hasLoader) {
        foreach ($n in $ModTopLevel) {
            if ((Test-Path (Join-Path $GameExeDir $n)) -and $n -ne 'BepInEx' -and $n -ne 'dotnet') { throw "게임 폴더에 같은 이름의 파일이 이미 있습니다: $n (직접 확인이 필요합니다)" }
        }
    }
    # 이 패키지의 모드 로더에는 이 게임용으로 고친 LibCpp2IL / Il2CppInterop 가 들어 있음.
    # 예전 런처가 일반판 LibCpp2IL 을 깔아 둔 PC(리플레이 플러그인이 안 뜸)면 로더를 이 패키지 것으로 다시 깜
    $lib = Join-Path $GameExeDir 'BepInEx\core\LibCpp2IL.dll'
    $stockLib = (Test-Path $lib) -and ((Get-FileHash $lib -Algorithm SHA256).Hash.ToLower() -eq 'dd3bd5417cac3fd203b906a90dbae6719136e61f43c2b4eed55f56242bb10a14')
    if ($stockLib) { $hasLoader = $false }
    if ($hasLoader) {
        # 모드 로더가 이미 있으면(리플레이 플러그인이 깐 것) 로더 파일은 절대 덮어쓰지 않음.
        # 리플레이 플러그인은 이 게임용으로 고친 LibCpp2IL / Il2CppInterop 를 쓰는데, 일반판으로 덮으면
        # 'Failed to find code registration' 오류로 플러그인이 하나도 안 떠서 F10 리플레이 창이 안 열렸음.
        $pd = Join-Path $GameExeDir 'BepInEx\patchers'; $cd = Join-Path $GameExeDir 'BepInEx\config'
        New-Item -ItemType Directory -Force $pd, $cd | Out-Null
        Copy-Item (Join-Path $ModPack 'BepInEx\patchers\*') $pd -Recurse -Force
        Copy-Item (Join-Path $ModPack 'BepInEx\config\DoW4_DefaultBindings.json') $cd -Force
        if (-not (Test-Path (Join-Path $cd 'BepInEx.cfg'))) { Copy-Item (Join-Path $ModPack 'BepInEx\config\BepInEx.cfg') $cd -Force }
    } else {
        Copy-Item (Join-Path $ModPack '*') $GameExeDir -Recurse -Force
        Copy-Item (Join-Path $ModPack '.doorstop_version') $GameExeDir -Force
    }
    Reset-FailedInterop
    Save-ModSettings (Get-ModSettings)
}

function Remove-Mod {
    if (Test-GameRunning) { throw '게임을 종료한 뒤 제거하세요.' }
    if (-not $GameExeDir) { throw '게임 폴더를 먼저 지정하세요.' }
    # HUD 패치가 한국어로 바꿔 둔 리플레이 플러그인 이름표를 영어 원본으로 되돌림
    $obs = Join-Path $GameExeDir 'BepInEx\observer'
    $koEn = Join-Path $obs 'ko\en'
    if (Test-Path $koEn) {
        Copy-Item (Join-Path $koEn '*.tsv') $obs -Force -ErrorAction SilentlyContinue
        Remove-Item (Join-Path $obs 'ko') -Recurse -Force -ErrorAction SilentlyContinue
    }
    # 다른 BepInEx 모드(리플레이 플러그인 등)가 있으면 BepInEx 는 남기고 HUD 패치 파일만 지움
    $others = @(Get-ChildItem (Join-Path $GameExeDir 'BepInEx\plugins'), (Join-Path $GameExeDir 'BepInEx\patchers') -Recurse -Filter *.dll -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'ResourceBarMover.dll' })
    if ($others.Count -gt 0) {
        $own = Join-Path $GameExeDir 'BepInEx\patchers\ResourceBarMover.dll'
        if (Test-Path $own) { Remove-Item $own -Force }
        return
    }
    foreach ($n in $ModTopLevel) {
        $p = Join-Path $GameExeDir $n
        if (Test-Path $p) { Remove-Item $p -Recurse -Force }
    }
}

# ---------------- 리플레이/관전 플러그인 (Dow4Observer, 제작: lunarmerlin.net) ----------------
# 메인 PC 와 같은 버전(0.5.1)을 mods\replay\Dow4Observer-<버전>.zip 으로 패키지에 넣어 둠 (관전은 서로 버전이 같아야 함).
# 그 zip 이 없을 때만 제작자의 공식 사이트에서 최신판을 받아 설치합니다.
$ReplayUrl = 'https://lunarmerlin.net/dow4/Dow4Observer-latest.zip'
$ReplayPage = 'https://lunarmerlin.net/dow4/'
$ReplayLocalDir = Join-Path $PSScriptRoot 'mods\replay'

function Get-ReplayDll {
    if (-not $GameExeDir) { return $null }
    foreach ($n in 'Dow4Observer.dll', 'Dow4Replays.dll') {
        $f = Get-ChildItem (Join-Path $GameExeDir 'BepInEx\plugins') -Recurse -Filter $n -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($f) { return $f }
    }
    return $null
}
function Test-ReplayInstalled { [bool](Get-ReplayDll) }
function Get-ReplayVersion {
    $f = Get-ReplayDll
    if (-not $f) { return $null }
    $v = Join-Path $GameExeDir 'BepInEx\observer\version.txt'
    if (Test-Path $v) { try { return ([IO.File]::ReadAllText($v)).Trim() } catch { } }
    return $f.VersionInfo.ProductVersion
}

# 설치용 zip 준비: 런처의 mods\replay 안 zip(메인 PC 와 같은 버전, 패키지에 포함) -> 없으면 공식 사이트 최신판
function Get-ReplayZip([scriptblock]$Progress) {
    $local = Get-ChildItem $ReplayLocalDir -Filter 'Dow4Observer*.zip' -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
    if ($local) { return @{ Path = $local.FullName; Temp = $false; From = $local.FullName } }
    $tmp = Join-Path $env:TEMP ('DoW4Replay_' + [guid]::NewGuid().ToString('N') + '.zip')
    try {
        if ($Progress) { & $Progress '리플레이 플러그인을 공식 사이트에서 받는 중... (약 50MB)' }
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $wc = New-Object Net.WebClient; $wc.Headers['User-Agent'] = 'DoW4Launcher'
        $wc.DownloadFile($ReplayUrl + '?t=' + [DateTime]::UtcNow.Ticks, $tmp)
        return @{ Path = $tmp; Temp = $true; From = $ReplayUrl }
    } catch {
        Remove-Item $tmp -Force -ErrorAction SilentlyContinue
        throw "리플레이 플러그인을 받지 못했습니다: $($_.Exception.Message)`r`n인터넷 연결을 확인하거나, $ReplayPage 에서 zip 을 받아 런처의 mods\replay 폴더에 넣은 뒤 다시 누르세요."
    }
}
function Get-BundledReplayVersion {
    $local = Get-ChildItem $ReplayLocalDir -Filter 'Dow4Observer*.zip' -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
    if ($local -and $local.BaseName -match '(\d+(\.\d+)+)') { return $Matches[1] }
    return $null
}
function Install-Replay([scriptblock]$Progress) {
    if (Test-GameRunning) { throw '게임을 종료한 뒤 설치하세요.' }
    if (-not $GameExeDir -or -not (Test-Path (Join-Path $GameExeDir 'DawnOfWar4.exe'))) { throw "게임 폴더를 찾지 못했습니다. [게임 폴더 선택]으로 Dawn of War 4 설치 폴더를 지정하세요." }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Get-ReplayZip $Progress
    $ex = Join-Path $env:TEMP ('DoW4ReplayX_' + [guid]::NewGuid().ToString('N'))
    try {
        if ($Progress) { & $Progress '압축 푸는 중...' }
        [IO.Compression.ZipFile]::ExtractToDirectory($zip.Path, $ex)
        if (-not (Test-Path (Join-Path $ex 'BepInEx\plugins\Dow4Observer.dll'))) { throw "받은 파일에 Dow4Observer.dll 이 없습니다 (사이트 구성이 바뀐 듯): $($zip.From)" }
        if ($Progress) { & $Progress '게임 폴더에 복사하는 중...' }
        # 0.6.0 부터 Dow4Replays.dll -> Dow4Observer.dll 로 이름이 바뀜: 예전 파일이 같이 있으면 두 번 실행되므로 지움
        Get-ChildItem (Join-Path $GameExeDir 'BepInEx\plugins') -Recurse -Filter 'Dow4Replays.dll' -ErrorAction SilentlyContinue | Remove-Item -Force
        $hadSpec = Test-SpectatorInstalled
        # 이미 HUD 패치를 깔았으면 BepInEx 설정(BepInEx.cfg)은 그대로 둠
        Copy-Item (Join-Path $ex '*') $GameExeDir -Recurse -Force
        # 관전 슬롯(1대1 맵 관전석)은 [관전 슬롯 설치] 버튼으로만 설치: 이미 깔려 있던 게 아니면 관전석 맵 파일(observer\maps, maps_solo)은 빼 둠
        if (-not $hadSpec) { Remove-SpectatorFiles }
        # 예전 런처가 로더를 일반판으로 덮어 interop 생성이 실패했던 PC: 실패한 흔적을 지워 다음 실행 때 다시 만들게 함
        $interop = Join-Path $GameExeDir 'BepInEx\interop'
        if ((Test-Path $interop) -and -not (Test-Path (Join-Path $interop 'UnityEngine.CoreModule.dll'))) { Remove-Item $interop -Recurse -Force -ErrorAction SilentlyContinue }
        $v = Join-Path $ex 'BepInEx\observer\version.txt'
        return $(if (Test-Path $v) { ([IO.File]::ReadAllText($v)).Trim() } else { '' })
    } finally {
        Remove-Item $ex -Recurse -Force -ErrorAction SilentlyContinue
        if ($zip.Temp) { Remove-Item $zip.Path -Force -ErrorAction SilentlyContinue }
    }
}

# ---- 관전 슬롯 (1대1 맵의 세 번째 자리 'Spectator') ----
# 리플레이 플러그인은 BepInEx\observer\maps, maps_solo 의 맵 파일로 1대1 맵에 관전석을 붙임. 이 폴더가 없으면 관전석 없이 원래 맵 그대로.
# 리플레이 보기(F10)·관전 패널은 이 파일과 상관없이 동작함
$SpecDirs = @('maps', 'maps_solo')
function Test-SpectatorInstalled {
    if (-not $GameExeDir) { return $false }
    $obs = Join-Path $GameExeDir 'BepInEx\observer'
    return [bool](@(Get-ChildItem (Join-Path $obs 'maps') -Filter *.json -ErrorAction SilentlyContinue).Count) -and -not (Test-Path (Join-Path $obs 'spectator_maps_off'))
}
function Remove-SpectatorFiles {
    $obs = Join-Path $GameExeDir 'BepInEx\observer'
    foreach ($d in $SpecDirs) { Remove-Item (Join-Path $obs $d) -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item (Join-Path $obs 'spectator_maps_off') -Force -ErrorAction SilentlyContinue
}
function Install-Spectator([scriptblock]$Progress) {
    if (Test-GameRunning) { throw '게임을 종료한 뒤 설치하세요.' }
    if (-not (Test-ReplayInstalled)) { throw '리플레이/관전 플러그인을 먼저 설치하세요.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Get-ReplayZip $Progress
    try {
        if ($Progress) { & $Progress '관전 슬롯 맵 파일 복사하는 중...' }
        $obs = Join-Path $GameExeDir 'BepInEx\observer'
        $za = [IO.Compression.ZipFile]::OpenRead($zip.Path)
        $n = 0
        try {
            foreach ($e in $za.Entries) {
                $name = $e.FullName -replace '\\', '/'
                if ($name -notmatch '^BepInEx/observer/(maps|maps_solo)/[^/]+$') { continue }
                $to = Join-Path $obs ($name.Substring('BepInEx/observer/'.Length) -replace '/', '\')
                New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $to, $true); $n++
            }
        } finally { $za.Dispose() }
        if ($n -eq 0) { throw "관전 슬롯 맵 파일을 찾지 못했습니다: $($zip.From)" }
        Remove-Item (Join-Path $obs 'spectator_maps_off') -Force -ErrorAction SilentlyContinue
        return $n
    } finally { if ($zip.Temp) { Remove-Item $zip.Path -Force -ErrorAction SilentlyContinue } }
}
function Remove-Spectator {
    if (Test-GameRunning) { throw '게임을 종료한 뒤 제거하세요.' }
    if (-not $GameExeDir) { throw '게임 폴더를 먼저 지정하세요.' }
    Remove-SpectatorFiles
}
function Remove-Replay {
    if (Test-GameRunning) { throw '게임을 종료한 뒤 제거하세요.' }
    if (-not $GameExeDir) { throw '게임 폴더를 먼저 지정하세요.' }
    Get-ChildItem (Join-Path $GameExeDir 'BepInEx\plugins') -Recurse -Include 'Dow4Observer.dll', 'Dow4Replays.dll' -ErrorAction SilentlyContinue | Remove-Item -Force
    Remove-Item (Join-Path $GameExeDir 'BepInEx\observer') -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($n in 'Dow4Observer-README.txt', 'Uninstall-Dow4Observer.bat') { Remove-Item (Join-Path $GameExeDir $n) -Force -ErrorAction SilentlyContinue }
    # 남은 모드가 없으면 모드 로더도 지워 게임을 원래대로
    $left = @(Get-ChildItem (Join-Path $GameExeDir 'BepInEx\plugins'), (Join-Path $GameExeDir 'BepInEx\patchers') -Recurse -Filter *.dll -ErrorAction SilentlyContinue)
    if ($left.Count -eq 0) {
        foreach ($n in $ModTopLevel) { $p = Join-Path $GameExeDir $n; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
    }
}

# ---------------- 키 이름 변환 (Windows 키 -> Unity Input System 경로) ----------------
$KeyMap = @{
    'Space' = 'space'; 'Tab' = 'tab'; 'Oemtilde' = 'backquote'; 'OemMinus' = 'minus'; 'Oemplus' = 'equals'
    'OemOpenBrackets' = 'leftBracket'; 'Oem6' = 'rightBracket'; 'Oem5' = 'backslash'; 'Oem1' = 'semicolon'
    'Oem7' = 'quote'; 'Oemcomma' = 'comma'; 'OemPeriod' = 'period'; 'OemQuestion' = 'slash'
    'Insert' = 'insert'; 'Delete' = 'delete'; 'Home' = 'home'; 'End' = 'end'; 'PageUp' = 'pageUp'; 'Next' = 'pageDown'
    'Up' = 'upArrow'; 'Down' = 'downArrow'; 'Left' = 'leftArrow'; 'Right' = 'rightArrow'; 'Capital' = 'capsLock'
    'Back' = 'backspace'; 'Return' = 'enter'; 'Add' = 'numpadPlus'; 'Subtract' = 'numpadMinus'
    'Multiply' = 'numpadMultiply'; 'Divide' = 'numpadDivide'; 'Decimal' = 'numpadPeriod'
    'LShiftKey' = 'leftShift'; 'RShiftKey' = 'rightShift'; 'LControlKey' = 'leftCtrl'; 'RControlKey' = 'rightCtrl'
}
function Convert-KeyToPath([string]$k) {
    if ($k -match '^[A-Z]$') { return "<Keyboard>/$($k.ToLower())" }
    if ($k -match '^D([0-9])$') { return "<Keyboard>/$($Matches[1])" }
    if ($k -match '^NumPad([0-9])$') { return "<Keyboard>/numpad$($Matches[1])" }
    if ($k -match '^F([0-9]{1,2})$') { return "<Keyboard>/f$($Matches[1])" }
    if ($KeyMap.ContainsKey($k)) { return "<Keyboard>/$($KeyMap[$k])" }
    return $null
}
function Format-Key($b) {
    $k = Format-Path $b.Path
    if ($b.Modifier -and $b.Path) { $k = ((Format-Path $b.Modifier) -replace '^(left|right)?ctrl$', 'Ctrl' -replace '^(left|right)?shift$', 'Shift' -replace '^(left|right)?alt$', 'Alt') + ' + ' + $k }
    return $k
}
function Format-Path([string]$p) {
    if (-not $p) { return '(없음)' }
    $s = $p -replace '^<Keyboard>/', ''
    $sym = @{ 'leftBracket' = '['; 'rightBracket' = ']'; 'semicolon' = ';'; 'quote' = "'"; 'comma' = ','; 'period' = '.'; 'slash' = '/'; 'backslash' = '\'; 'minus' = '-'; 'equals' = '='; 'backquote' = '`' }
    if ($sym.ContainsKey($s)) { return $sym[$s] }
    if ($s.Length -eq 1) { return $s.ToUpper() }
    return $s
}

if ($NoGui) { return }

# ======================= GUI =======================
Add-Type -AssemblyName System.Windows.Forms, System.Drawing

# ---------------- 자동 업데이트 (GitHub: japanoxx-afk/dawn4hud, main 브랜치 dist 폴더) ----------------
$UpdateBase = 'https://raw.githubusercontent.com/japanoxx-afk/dawn4hud/main/'
function Get-LocalVersion {
    $localFile = Join-Path $PSScriptRoot 'version.json'
    if (Test-Path $localFile) { try { return [version](([IO.File]::ReadAllText($localFile, [Text.Encoding]::UTF8) | ConvertFrom-Json).version) } catch { } }
    return [version]'0.0'
}
# 런처를 켤 때마다 자동으로 확인해 새 버전이 있으면 바로 업데이트. -Manual: [런처 업데이트 확인] 버튼(결과를 항상 알려 줌)
function Invoke-UpdateCheck([switch]$Manual) {
    $remote = $null
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $wc = New-Object Net.WebClient; $wc.Encoding = [Text.Encoding]::UTF8; $wc.Headers['User-Agent'] = 'DoW4Launcher'
        $remote = $wc.DownloadString($UpdateBase + 'dist/version.json?t=' + [DateTime]::UtcNow.Ticks) | ConvertFrom-Json
    } catch {   # 인터넷이 없거나 GitHub 에 닿지 않으면 자동 확인은 조용히 넘어감
        if ($Manual) { [Windows.Forms.MessageBox]::Show("업데이트 서버에 연결하지 못했습니다.`r`n$($_.Exception.Message)", 'DoW4 런처 업데이트') | Out-Null }
        return
    }
    $localFile = Join-Path $PSScriptRoot 'version.json'
    $localVer = [version]'0.0'
    if (Test-Path $localFile) { try { $localVer = [version](([IO.File]::ReadAllText($localFile, [Text.Encoding]::UTF8) | ConvertFrom-Json).version) } catch { } }
    if ([version]$remote.version -le $localVer) {
        if ($Manual) { [Windows.Forms.MessageBox]::Show("최신 버전입니다. ($localVer)", 'DoW4 런처 업데이트') | Out-Null }
        return
    }
    $cur = if ($localVer -eq [version]'0.0') { '알 수 없음' } else { "$localVer" }
    if ($Manual) {
        $msg = "새 업데이트가 있습니다.`r`n`r`n현재: $cur`r`n새 버전: $($remote.version)"
        if ($remote.notes) { $msg += "`r`n`r`n$($remote.notes)" }
        $msg += "`r`n`r`n지금 업데이트할까요?"
        if ([Windows.Forms.MessageBox]::Show($msg, 'DoW4 런처 업데이트', 'YesNo', 'Question') -ne 'Yes') { return }
    }
    try {
        # 1) 모두 임시 폴더에 받고 해시 확인 -> 2) 하나라도 틀리면 아무것도 바꾸지 않음
        $tmp = Join-Path $env:TEMP ('DoW4Update_' + [guid]::NewGuid().ToString('N')); New-Item -ItemType Directory $tmp | Out-Null
        $wc = New-Object Net.WebClient; $wc.Headers['User-Agent'] = 'DoW4Launcher'
        $got = @()
        foreach ($f in $remote.files) {
            $local = Join-Path $tmp ([guid]::NewGuid().ToString('N'))
            $wc.DownloadFile($UpdateBase + $f.url + '?t=' + [DateTime]::UtcNow.Ticks, $local)
            $h = (Get-FileHash $local -Algorithm SHA256).Hash.ToLower()
            if ($h -ne $f.sha256) { throw "파일 확인 실패: $($f.dst) (다운로드가 손상됐거나 GitHub 반영 중입니다. 잠시 뒤 다시 실행하세요)" }
            $got += @{ tmp = $local; dst = $f.dst }
        }
        $launcherChanged = $false; $dllChanged = $false
        foreach ($g in $got) {
            $to = Join-Path $PSScriptRoot $g.dst
            if ((Test-Path $to) -and (Get-FileHash $to -Algorithm SHA256).Hash -eq (Get-FileHash $g.tmp -Algorithm SHA256).Hash) { continue }
            New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
            Copy-Item $g.tmp $to -Force
            if ($g.dst -match '^DoW4Launcher\.(ps1|bat)$') { $launcherChanged = $true }
            if ($g.dst -like 'mods\*') { $dllChanged = $true }
        }
        [IO.File]::WriteAllText($localFile, ($remote | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
        Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
        # 게임에 패치가 설치돼 있으면 새 패치 파일도 게임 폴더에 반영
        $note = ''
        if ($dllChanged -and $GameExeDir -and (Test-Path (Join-Path $GameExeDir 'BepInEx\patchers\ResourceBarMover.dll'))) {
            if (Test-GameRunning) { $note = "`r`n`r`n게임이 켜져 있어 HUD 패치는 아직 반영하지 않았습니다. 게임을 끈 뒤 런처의 '모드 설치' 탭에서 [HUD 패치만 설치]를 눌러주세요." }
            else {
                Copy-Item (Join-Path $ModPack 'BepInEx\patchers\ResourceBarMover.dll') (Join-Path $GameExeDir 'BepInEx\patchers\') -Force
                Copy-Item (Join-Path $ModPack 'BepInEx\config\DoW4_DefaultBindings.json') (Join-Path $GameExeDir 'BepInEx\config\') -Force -ErrorAction SilentlyContinue
                $note = "`r`n`r`nHUD 패치도 게임 폴더에 반영했습니다."
            }
        }
        if ($launcherChanged) {
            $nn = if ($remote.notes) { "`r`n`r`n$($remote.notes)" } else { '' }
            [Windows.Forms.MessageBox]::Show("런처를 $cur -> $($remote.version) 으로 업데이트했습니다.$nn$note`r`n`r`n런처를 다시 시작합니다.", 'DoW4 런처 업데이트') | Out-Null
            Start-Process (Join-Path $PSScriptRoot 'DoW4Launcher.bat')
            [Environment]::Exit(0)
        }
        $nn = if ($remote.notes) { "`r`n`r`n$($remote.notes)" } else { '' }
        [Windows.Forms.MessageBox]::Show("$cur -> $($remote.version) 으로 업데이트했습니다.$nn$note", 'DoW4 런처 업데이트') | Out-Null
    } catch { [Windows.Forms.MessageBox]::Show("업데이트 실패: $_`r`n기존 파일은 그대로입니다.", 'DoW4 런처 업데이트') | Out-Null }
}
Invoke-UpdateCheck
[System.Windows.Forms.Application]::EnableVisualStyles()

$form = New-Object Windows.Forms.Form
$form.Text = 'Dawn of War 4 런처'
$form.Size = New-Object Drawing.Size(900, 640)
$form.StartPosition = 'CenterScreen'
$form.Font = New-Object Drawing.Font('맑은 고딕', 9)

$tabs = New-Object Windows.Forms.TabControl
$tabs.Dock = 'Fill'
$form.Controls.Add($tabs)

function Show-Info($msg) { [Windows.Forms.MessageBox]::Show($form, $msg, 'DoW4 런처') | Out-Null }
function Ask-YesNo($msg) { [Windows.Forms.MessageBox]::Show($form, $msg, 'DoW4 런처', 'YesNo', 'Question') -eq 'Yes' }

# ---------- 탭 1: 실행 ----------
$tabPlay = New-Object Windows.Forms.TabPage; $tabPlay.Text = '게임 실행'
$tabs.TabPages.Add($tabPlay)

$lblInfo = New-Object Windows.Forms.Label
$lblInfo.Location = '20,20'; $lblInfo.Size = '840,80'
$lblInfo.Text = "설정 폴더: $SettingsDir`r`n백업 폴더: $BackupRoot`r`n`r`n게임 설치 폴더의 파일은 수정하지 않습니다. 멀티플레이에 영향을 주지 않는 로컬 키 설정만 다룹니다."
$tabPlay.Controls.Add($lblInfo)

$chkBackup = New-Object Windows.Forms.CheckBox
$chkBackup.Location = '20,110'; $chkBackup.Size = '600,24'; $chkBackup.Checked = $true
$chkBackup.Text = '실행 전에 현재 설정 자동 백업'
$tabPlay.Controls.Add($chkBackup)

$chkApply = New-Object Windows.Forms.CheckBox
$chkApply.Location = '20,140'; $chkApply.Size = '700,24'; $chkApply.Checked = (Test-Path $DesiredFile)
$chkApply.Text = "실행 전에 '내 단축키'(중복 포함) 다시 적용"
$tabPlay.Controls.Add($chkApply)

$btnPlay = New-Object Windows.Forms.Button
$btnPlay.Location = '20,180'; $btnPlay.Size = '220,50'; $btnPlay.Text = '게임 실행 (Steam)'
$btnPlay.Font = New-Object Drawing.Font('맑은 고딕', 11, [Drawing.FontStyle]::Bold)
$tabPlay.Controls.Add($btnPlay)

$lblPlay = New-Object Windows.Forms.Label
$lblPlay.Location = '20,245'; $lblPlay.Size = '840,60'
$btnUpdate = New-Object Windows.Forms.Button
$btnUpdate.Location = '260,180'; $btnUpdate.Size = '180,50'; $btnUpdate.Text = '런처 업데이트 확인'
$lblVer = New-Object Windows.Forms.Label; $lblVer.Location = '460,197'; $lblVer.Size = '400,20'; $lblVer.Text = "런처 버전: $(Get-LocalVersion)"
$tabPlay.Controls.AddRange(@($btnUpdate, $lblVer))
$btnReport = New-Object Windows.Forms.Button
$btnReport.Location = '20,320'; $btnReport.Size = '220,40'; $btnReport.Text = '에러 리포트 보내기'
$lblReport = New-Object Windows.Forms.Label; $lblReport.Location = '250,322'; $lblReport.Size = '610,60'
$lblReport.Text = '게임 로그·설치 상태를 RTS-Arena 서버로 보냅니다. (보내지 못하면 바탕화면에 zip 으로 저장)'
$tabPlay.Controls.AddRange(@($btnReport, $lblReport))
$btnLogView = New-Object Windows.Forms.Button
$btnLogView.Location = '20,395'; $btnLogView.Size = '220,40'; $btnLogView.Text = '업데이트 내역 보기'
$tabPlay.Controls.Add($btnLogView)
function Show-Changelog {
    # GitHub 의 최신 내역을 먼저 읽고, 안 되면 런처 폴더의 CHANGELOG.txt
    $text = $null
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $wc = New-Object Net.WebClient; $wc.Encoding = [Text.Encoding]::UTF8; $wc.Headers['User-Agent'] = 'DoW4Launcher'
        $text = $wc.DownloadString($UpdateBase + 'dist/CHANGELOG.txt?t=' + [DateTime]::UtcNow.Ticks).TrimStart([char]0xFEFF)
    } catch { }
    if (-not $text) {
        $f = Join-Path $PSScriptRoot 'CHANGELOG.txt'
        $text = if (Test-Path $f) { [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8) } else { '업데이트 내역을 불러오지 못했습니다. (인터넷 연결을 확인하세요)' }
    }
    $d = New-Object Windows.Forms.Form
    $d.Text = "업데이트 내역 (현재 런처 버전: $(Get-LocalVersion))"; $d.Size = '720,560'; $d.StartPosition = 'CenterParent'; $d.MinimizeBox = $false
    $t = New-Object Windows.Forms.TextBox; $t.Multiline = $true; $t.ReadOnly = $true; $t.ScrollBars = 'Vertical'; $t.Dock = 'Fill'
    $t.BackColor = [Drawing.SystemColors]::Window; $t.Font = New-Object Drawing.Font('맑은 고딕', 10)
    $t.Text = ($text -replace "`r?`n", "`r`n")
    $d.Controls.Add($t)
    $d.Add_Shown({ $t.SelectionStart = 0; $t.SelectionLength = 0 })
    [void]$d.ShowDialog($form)
}
$btnLogView.Add_Click({ $form.Cursor = 'WaitCursor'; try { Show-Changelog } finally { $form.Cursor = 'Default' } })
function New-ErrorReport {
    $stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
    $tmp = Join-Path $env:TEMP ('DoW4Report_' + $stamp); New-Item -ItemType Directory -Force $tmp | Out-Null
    $info = New-Object Collections.Generic.List[string]
    $info.Add("시간: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')")
    $info.Add("런처 버전: $(Get-LocalVersion)")
    $info.Add("Windows: $([Environment]::OSVersion.VersionString) / PowerShell $($PSVersionTable.PSVersion)")
    $info.Add("게임 폴더: $GameExeDir")
    if ($GameExeDir) {
        $info.Add("HUD 패치 설치: $(Test-ModInstalled) / 리플레이 플러그인: $(Get-ReplayVersion)")
        $be = Join-Path $GameExeDir 'BepInEx'
        foreach ($f in 'LogOutput.log', 'ErrorLog.log', 'config\BepInEx.cfg', 'config\seo.dow4.resourcebarmover.cfg', 'observer\version.txt', 'observer\game_version.txt', 'observer\notes.txt') {
            $p = Join-Path $be $f
            if (Test-Path $p) { Copy-Item $p (Join-Path $tmp ($f -replace '\\', '_')) -Force -ErrorAction SilentlyContinue }
        }
        foreach ($d in 'core', 'plugins', 'patchers', 'interop') {
            $files = @(Get-ChildItem (Join-Path $be $d) -File -Recurse -ErrorAction SilentlyContinue)
            $info.Add("[$d] $($files.Count)개")
            if ($d -ne 'interop') { foreach ($x in $files) { $info.Add("  $($x.Name)  $($x.Length)  $((Get-FileHash $x.FullName -Algorithm SHA256).Hash.Substring(0, 12))") } }
        }
    }
    if (Test-Path $ModSettingsFile) { Copy-Item $ModSettingsFile $tmp -Force }
    [IO.File]::WriteAllLines((Join-Path $tmp '설치정보.txt'), $info, (New-Object Text.UTF8Encoding($true)))
    $zip = Join-Path ([Environment]::GetFolderPath('Desktop')) "DoW4_에러리포트_$stamp.zip"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($tmp, $zip)
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    return $zip
}
$ReportUrl = 'https://akansas.synology.me/api/reports'
function Read-TextTail([string]$path, [int]$max = 400000) {
    if (-not (Test-Path $path)) { return $null }
    try {
        $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
        try {
            $len = $fs.Length; $skip = [Math]::Max(0, $len - $max); [void]$fs.Seek($skip, 'Begin')
            $buf = New-Object byte[] ($len - $skip); [void]$fs.Read($buf, 0, $buf.Length)
        } finally { $fs.Close() }
        $t = [Text.Encoding]::UTF8.GetString($buf)
        if ($skip -gt 0) { $t = "(앞부분 $skip 바이트 생략)`n" + $t }
        return $t
    } catch { return "(읽지 못함: $_)" }
}
function Send-ErrorReport([string]$Description) {
    # RTS-Arena 서버의 에러리포트 받기(POST /api/reports, JSON)로 보낸다. 서버는 토큰 없이 받고 IP 당 시간 한도로 보호한다.
    $zip = New-ErrorReport
    $infoText = ''
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $za = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $e = $za.Entries | Where-Object { $_.Name -eq '설치정보.txt' } | Select-Object -First 1
            if ($e) { $r = New-Object IO.StreamReader($e.Open(), [Text.Encoding]::UTF8); $infoText = $r.ReadToEnd(); $r.Close() }
        } finally { $za.Dispose() }
    } catch { }
    $sections = New-Object Collections.Generic.List[object]
    $sections.Add([ordered]@{ name = '설치 정보'; text = $infoText })
    if ($GameExeDir) {
        $be = Join-Path $GameExeDir 'BepInEx'
        foreach ($f in 'LogOutput.log', 'ErrorLog.log', 'config\BepInEx.cfg') {
            $t = Read-TextTail (Join-Path $be $f)
            if ($null -ne $t) { $sections.Add([ordered]@{ name = $f; text = $t }) }
        }
    }
    $bytes = [IO.File]::ReadAllBytes($zip)
    $atts = @()
    if ($bytes.Length -le 2MB) {
        $sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
        $atts = @([ordered]@{ name = [IO.Path]::GetFileName($zip); size = $bytes.Length; sha256 = $sha; data = [Convert]::ToBase64String($bytes) })
    }
    $gameVer = ''
    if ($GameExeDir) { $gv = Join-Path $GameExeDir 'BepInEx\observer\game_version.txt'; if (Test-Path $gv) { $gameVer = "$(Get-Content $gv -Raw -ErrorAction SilentlyContinue)".Trim() } }
    $title = if ($Description -and $Description.Trim()) { ($Description.Trim() -split "`r?`n")[0] } else { 'DoW4 런처 에러 리포트' }
    if ($title.Length -gt 80) { $title = $title.Substring(0, 80) }
    $report = [ordered]@{
        app = 'DoW4Launcher'; app_version = "$(Get-LocalVersion)"; created = (Get-Date -Format 'yyyy-MM-ddTHH:mm:sszzz')
        frozen = 'ps1'; game = 'DawnOfWar4'; engine_version = $gameVer; kind = 'manual'
        os = "$([Environment]::OSVersion.VersionString) / PowerShell $($PSVersionTable.PSVersion)"
        description = "$Description"
        error = [ordered]@{ title = $title; message = "HUD 패치 설치: $(Test-ModInstalled) / 리플레이: $(Get-ReplayVersion)" }
        sections = $sections.ToArray(); attachments = $atts
    }
    $json = $report | ConvertTo-Json -Depth 6 -Compress
    $body = [Text.Encoding]::UTF8.GetBytes($json)
    if ($body.Length -gt 3.8MB) {
        $report.attachments = @(); $json = $report | ConvertTo-Json -Depth 6 -Compress; $body = [Text.Encoding]::UTF8.GetBytes($json)
    }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $req = [Net.HttpWebRequest]::Create($ReportUrl)
    $req.Method = 'POST'; $req.ContentType = 'application/json; charset=utf-8'; $req.UserAgent = 'DoW4Launcher'
    $req.Timeout = 30000; $req.ContentLength = $body.Length
    $st = $req.GetRequestStream(); $st.Write($body, 0, $body.Length); $st.Close()
    try { $resp = $req.GetResponse() } catch [Net.WebException] {
        $resp = $_.Exception.Response
        if (-not $resp) { throw "서버에 연결하지 못했습니다: $($_.Exception.Message)" }
    }
    $sr = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8); $txt = $sr.ReadToEnd(); $sr.Close(); $resp.Close()
    $res = $null; try { $res = $txt | ConvertFrom-Json } catch { }
    if (-not $res -or -not $res.ok) {
        $msg = if ($res -and $res.message) { $res.message } else { $txt }
        throw "서버가 리포트를 받지 않았습니다: $msg"
    }
    $share = if ($res.share) { 'https://akansas.synology.me' + $res.share } else { '' }
    return [pscustomobject]@{ Id = $res.id; Share = $share; Zip = $zip }
}
function Read-ReportDescription {
    $d = New-Object Windows.Forms.Form
    $d.Text = '에러 리포트 보내기'; $d.Size = '560,340'; $d.StartPosition = 'CenterParent'; $d.FormBorderStyle = 'FixedDialog'; $d.MaximizeBox = $false; $d.MinimizeBox = $false
    $l = New-Object Windows.Forms.Label; $l.Location = '12,12'; $l.Size = '520,40'
    $l.Text = "어떤 문제가 있었는지 적어 주세요 (예: F10 눌러도 리플레이 창이 안 열림).`r`n게임 로그·설치 상태가 함께 RTS-Arena 서버로 전송됩니다."
    $t = New-Object Windows.Forms.TextBox; $t.Location = '12,58'; $t.Size = '520,180'; $t.Multiline = $true; $t.ScrollBars = 'Vertical'; $t.AcceptsReturn = $true
    $ok = New-Object Windows.Forms.Button; $ok.Text = '보내기'; $ok.Location = '340,250'; $ok.Size = '90,32'; $ok.DialogResult = 'OK'
    $no = New-Object Windows.Forms.Button; $no.Text = '취소'; $no.Location = '440,250'; $no.Size = '90,32'; $no.DialogResult = 'Cancel'
    $d.Controls.AddRange(@($l, $t, $ok, $no)); $d.CancelButton = $no
    if ($d.ShowDialog($form) -ne 'OK') { return $null }
    return $t.Text
}
$btnReport.Add_Click({
    $desc = Read-ReportDescription
    if ($null -eq $desc) { return }
    $form.Cursor = 'WaitCursor'; $lblReport.Text = '보내는 중...'; $form.Refresh()
    try {
        $r = Send-ErrorReport $desc
        if ($r.Share) { try { [Windows.Forms.Clipboard]::SetText($r.Share) } catch { } }
        $lblReport.Text = "보냈습니다. 리포트 번호: $($r.Id)`r`n(바탕화면에도 저장: $([IO.Path]::GetFileName($r.Zip)))"
        Show-Info ("에러 리포트를 보냈습니다.`r`n`r`n리포트 번호: $($r.Id)" + $(if ($r.Share) { "`r`n분석 링크(클립보드에 복사됨, 3일간 열림):`r`n$($r.Share)" } else { '' }))
    } catch {
        $err = "$_"
        $z = @(Get-ChildItem ([Environment]::GetFolderPath('Desktop')) -Filter 'DoW4_에러리포트_*.zip' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
        if (-not $z) { try { $z = @(Get-Item (New-ErrorReport)) } catch { } }
        $zp = if ($z) { $z[0].FullName } else { $null }
        $lblReport.Text = '보내지 못했습니다. 바탕화면의 zip 을 직접 전달해 주세요.'
        Show-Info ("에러 리포트를 보내지 못했습니다.`r`n$err" + $(if ($zp) { "`r`n`r`n대신 바탕화면에 저장했습니다:`r`n$zp" } else { '' }))
        if ($zp) { Start-Process explorer.exe "/select,`"$zp`"" }
    } finally { $form.Cursor = 'Default' }
})
$btnUpdate.Add_Click({
    $form.Cursor = 'WaitCursor'
    try { Invoke-UpdateCheck -Manual } finally { $form.Cursor = 'Default'; $lblVer.Text = "런처 버전: $(Get-LocalVersion)" }
})
$tabPlay.Controls.Add($lblPlay)

$btnPlay.Add_Click({
    try {
        if (Test-GameRunning) { Show-Info '게임이 이미 실행 중입니다.'; return }
        $msg = @()
        if ($chkBackup.Checked) { $d = New-SettingsBackup '실행전_자동'; $msg += "백업: $(Split-Path $d -Leaf)" }
        if ($chkApply.Checked) { $n = Apply-DesiredLayout; $msg += "내 단축키 재적용: $n 개 변경" }
        Start-Process "steam://rungameid/$AppId"
        $lblPlay.Text = ($msg + '게임을 실행했습니다.') -join "`r`n"
        Update-BackupList
    } catch { Show-Info "오류: $_" }
})

# ---------- 탭 2: 백업 / 롤백 ----------
$tabBk = New-Object Windows.Forms.TabPage; $tabBk.Text = '설정 백업 / 롤백'
$tabs.TabPages.Add($tabBk)

$lst = New-Object Windows.Forms.ListBox
$lst.Location = '20,20'; $lst.Size = '600,500'
$tabBk.Controls.Add($lst)

function Update-BackupList {
    $lst.Items.Clear()
    foreach ($d in Get-SettingsBackups) { [void]$lst.Items.Add($d.Name) }
}

$y = 20
function Add-BkButton($text) {
    $b = New-Object Windows.Forms.Button
    $b.Location = New-Object Drawing.Point(640, $script:y); $b.Size = '210,36'; $b.Text = $text
    $tabBk.Controls.Add($b); $script:y += 46
    return $b
}
$btnNewBk = Add-BkButton '지금 백업 만들기'
$btnRestore = Add-BkButton '선택한 백업으로 롤백'
$btnDelBk = Add-BkButton '선택한 백업 삭제'
$btnOpenBk = Add-BkButton '백업 폴더 열기'

$btnNewBk.Add_Click({
    try { $d = New-SettingsBackup '수동'; Update-BackupList; Show-Info "백업했습니다.`r`n$d" } catch { Show-Info "오류: $_" }
})
$btnRestore.Add_Click({
    if (-not $lst.SelectedItem) { Show-Info '롤백할 백업을 선택하세요.'; return }
    if (Test-GameRunning) { Show-Info '게임을 종료한 뒤 롤백하세요. (실행 중이면 게임이 설정을 다시 덮어쓸 수 있습니다)'; return }
    if (-not (Ask-YesNo "'$($lst.SelectedItem)' 상태로 되돌릴까요?`r`n현재 설정은 롤백 전에 자동으로 백업됩니다.")) { return }
    try {
        $s = Restore-SettingsBackup (Join-Path $BackupRoot $lst.SelectedItem)
        Update-BackupList; Load-Grid
        Show-Info "롤백했습니다. 이전 상태는 여기에 백업했습니다:`r`n$(Split-Path $s -Leaf)"
    } catch { Show-Info "오류: $_" }
})
$btnDelBk.Add_Click({
    if (-not $lst.SelectedItem) { return }
    if (-not (Ask-YesNo "'$($lst.SelectedItem)' 백업을 휴지통으로 보낼까요?")) { return }
    Add-Type -AssemblyName Microsoft.VisualBasic
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory((Join-Path $BackupRoot $lst.SelectedItem), 'OnlyErrorDialogs', 'SendToRecycleBin')
    Update-BackupList
})
$btnOpenBk.Add_Click({ New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null; Start-Process explorer.exe $BackupRoot })

# ---------- 탭 3: 단축키 편집 ----------
$tabKey = New-Object Windows.Forms.TabPage; $tabKey.Text = '단축키 편집 (중복 허용)'
$tabs.TabPages.Add($tabKey)

$lblKey = New-Object Windows.Forms.Label
$lblKey.Location = '10,8'; $lblKey.Size = '860,36'
$lblKey.Text = "유닛 명령 / 건설 메뉴 / 구조물 명령은 서로 같은 키를 써도 됩니다. 같은 그룹 안의 중복이나 카메라·UI 키와 겹치는 경우만 '충돌'로 표시합니다.`r`n행을 더블클릭하고 키를 누르면 바뀝니다. 우클릭하면 동작 이름을 바꿀 수 있습니다. 다 바꾼 뒤 '저장'을 누르세요. (게임을 끈 상태에서 저장)"
$tabKey.Controls.Add($lblKey)

$lblFind = New-Object Windows.Forms.Label
$lblFind.Location = '10,52'; $lblFind.Size = '40,20'; $lblFind.Text = '검색'
$tabKey.Controls.Add($lblFind)
$txtFind = New-Object Windows.Forms.TextBox
$txtFind.Location = '52,48'; $txtFind.Size = '300,23'
$tabKey.Controls.Add($txtFind)
$lblFindHint = New-Object Windows.Forms.Label
$lblFindHint.Location = '360,52'; $lblFindHint.Size = '510,20'
$lblFindHint.Text = '동작 이름, 키(예: F, Ctrl), 그룹, 원래 이름으로 찾습니다. 여러 단어는 모두 포함하는 행만 표시.'
$tabKey.Controls.Add($lblFindHint)

$grid = New-Object Windows.Forms.DataGridView
$grid.Location = '10,78'; $grid.Size = '860,440'
$grid.AllowUserToAddRows = $false; $grid.AllowUserToDeleteRows = $false; $grid.ReadOnly = $true
$grid.SelectionMode = 'FullRowSelect'; $grid.MultiSelect = $false; $grid.RowHeadersVisible = $false
$grid.AutoSizeColumnsMode = 'Fill'
foreach ($c in @(@('Group', '그룹', 15), @('Action', '동작', 30), @('Key', '키', 12), @('Conflict', '충돌', 28), @('Orig', '원래 이름', 18))) {
    $col = New-Object Windows.Forms.DataGridViewTextBoxColumn
    $col.Name = $c[0]; $col.HeaderText = $c[1]; $col.FillWeight = $c[2]
    [void]$grid.Columns.Add($col)
}
$tabKey.Controls.Add($grid)

$script:Bindings = @()
$script:Dirty = $false

function Refresh-Grid {
    $script:Names = Get-ActionNames
    $conf = Get-Conflicts $script:Bindings
    $grid.Rows.Clear()
    $words = @($txtFind.Text.Trim().ToLower() -split '\s+' | Where-Object { $_ })
    for ($bi = 0; $bi -lt $script:Bindings.Count; $bi++) {
        $b = $script:Bindings[$bi]
        $c = if ($conf.ContainsKey($b.Id)) { $conf[$b.Id] } else { '' }
        $lbl = Get-ActionLabel $b.Action $script:Names; if ($b.Secondary) { $lbl += ' (보조 키)' }
        $key = Format-Key $b
        if ($words.Count) {
            $hay = "$($b.GroupName) $lbl $key $($b.Action) $c".ToLower()
            $hit = $true; foreach ($w in $words) { if (-not $hay.Contains($w)) { $hit = $false; break } }
            if (-not $hit) { continue }
        }
        $i = $grid.Rows.Add($b.GroupName, $lbl, $key, $c, ($b.Action -split '/', 2)[1])
        $grid.Rows[$i].Tag = $bi
        if ($c) { $grid.Rows[$i].DefaultCellStyle.BackColor = [Drawing.Color]::MistyRose }
    }
}
function Select-Binding([int]$bi) {
    foreach ($r in $grid.Rows) { if ($r.Tag -eq $bi) { $r.Selected = $true; $grid.CurrentCell = $r.Cells[0]; return } }
}
$txtFind.Add_TextChanged({ Refresh-Grid })
function Load-Grid {
    try { $script:Bindings = @(Read-Bindings); $script:Dirty = $false; Refresh-Grid }
    catch { Show-Info "단축키 파일을 읽지 못했습니다: $_" }
}

function Read-KeyDialog([string]$title) {
    $dlg = New-Object Windows.Forms.Form
    $dlg.Text = '키 입력'; $dlg.Size = '380,170'; $dlg.StartPosition = 'CenterParent'
    $dlg.FormBorderStyle = 'FixedDialog'; $dlg.KeyPreview = $true; $dlg.MaximizeBox = $false; $dlg.MinimizeBox = $false
    $l = New-Object Windows.Forms.Label
    $l.Dock = 'Fill'; $l.TextAlign = 'MiddleCenter'
    $l.Text = "$title`r`n`r`n지정할 키를 누르세요.`r`nEsc: 취소   Backspace: 키 지우기"
    $dlg.Controls.Add($l)
    $dlg.Tag = $null
    $dlg.Add_KeyDown({
        param($s, $e)
        $e.SuppressKeyPress = $true
        $k = $e.KeyCode.ToString()
        if ($k -eq 'Escape') { $s.Tag = $null; $s.Close(); return }
        if ($k -eq 'Back') { $s.Tag = ''; $s.Close(); return }
        $p = Convert-KeyToPath $k
        if ($p) { $s.Tag = $p; $s.Close() }
    })
    [void]$dlg.ShowDialog($form)
    return $dlg.Tag
}

$grid.Add_CellDoubleClick({
    param($s, $e)
    if ($e.RowIndex -lt 0) { return }
    $bi = [int]$grid.Rows[$e.RowIndex].Tag
    $b = $script:Bindings[$bi]
    $title = "$($b.GroupName) / $(Get-ActionLabel $b.Action $script:Names)"
    if ($b.Modifier) { $title += "`r`n($(Format-Path $b.Modifier) 는 그대로 두고 함께 누를 키만 바뀝니다)" }
    $new = Read-KeyDialog $title
    if ($null -eq $new) { return }
    $b.Path = $new
    $script:Dirty = $true
    Refresh-Grid
    Select-Binding $bi
})

$pnl = New-Object Windows.Forms.FlowLayoutPanel
$pnl.Location = '10,525'; $pnl.Size = '860,45'
$tabKey.Controls.Add($pnl)
function Add-KeyButton($text) {
    $b = New-Object Windows.Forms.Button; $b.Text = $text; $b.Size = '200,36'
    $pnl.Controls.Add($b); return $b
}
$btnSave = Add-KeyButton '저장 (자동 백업 후)'
$ctx = New-Object Windows.Forms.ContextMenuStrip
$miRename = $ctx.Items.Add('이름 바꾸기')
$miReset = $ctx.Items.Add('기본 이름으로')
$grid.ContextMenuStrip = $ctx
$grid.Add_CellMouseDown({
    param($s, $e)
    if ($e.Button -eq 'Right' -and $e.RowIndex -ge 0) { $grid.ClearSelection(); $grid.Rows[$e.RowIndex].Selected = $true; $grid.CurrentCell = $grid.Rows[$e.RowIndex].Cells[0] }
})
$miRename.Add_Click({
    if (-not $grid.CurrentRow) { return }
    $bi = [int]$grid.CurrentRow.Tag
    $b = $script:Bindings[$bi]
    Add-Type -AssemblyName Microsoft.VisualBasic
    $cur = Get-ActionLabel $b.Action $script:Names
    $new = [Microsoft.VisualBasic.Interaction]::InputBox("'$($b.Action)' 의 표시 이름 (게임 키 설정에는 영향 없음)", '이름 바꾸기', $cur)
    if ($new -and $new -ne $cur) { Save-ActionName $b.Action $new.Trim(); Refresh-Grid; Select-Binding $bi }
})
$miReset.Add_Click({
    if (-not $grid.CurrentRow) { return }
    $bi = [int]$grid.CurrentRow.Tag; Save-ActionName $script:Bindings[$bi].Action ''; Refresh-Grid; Select-Binding $bi
})

$btnReload = Add-KeyButton '파일에서 다시 읽기'
$btnApply = Add-KeyButton "'내 단축키' 다시 적용"

$btnSave.Add_Click({
    if (Test-GameRunning) { Show-Info '게임을 종료한 뒤 저장하세요. (실행 중이면 게임이 파일을 다시 덮어쓸 수 있습니다)'; return }
    try {
        $d = New-SettingsBackup '단축키저장전_자동'
        Save-Bindings $script:Bindings
        Save-DesiredLayout $script:Bindings
        $chkApply.Checked = $true
        $script:Dirty = $false
        Update-BackupList; Load-Grid
        Show-Info "저장했습니다. 저장 전 상태는 '$(Split-Path $d -Leaf)' 에 백업했습니다.`r`n`r`n주의: 게임 안의 키 설정 메뉴에서 다시 저장하면 게임이 중복 키를 지울 수 있습니다. 그럴 때는 이 런처로 실행하거나 '내 단축키 다시 적용'을 누르세요."
    } catch { Show-Info "오류: $_" }
})
$btnReload.Add_Click({ Load-Grid })
$btnApply.Add_Click({
    if (-not (Test-Path $DesiredFile)) { Show-Info "아직 저장한 '내 단축키'가 없습니다. 먼저 편집 후 저장하세요."; return }
    if (Test-GameRunning) { Show-Info '게임을 종료한 뒤 적용하세요.'; return }
    try { $n = Apply-DesiredLayout; Load-Grid; Update-BackupList; Show-Info "$n 개 키를 다시 적용했습니다." } catch { Show-Info "오류: $_" }
})

# ---------- 탭 4: 자원창 패치 ----------
$tabMod = New-Object Windows.Forms.TabPage; $tabMod.Text = '모드 설치 (리플레이 + HUD)'
$tabs.TabPages.Add($tabMod)

$lblMod = New-Object Windows.Forms.Label
$lblMod.Location = '20,10'; $lblMod.Size = '840,80'
$lblMod.Text = "[모두 설치] 한 번으로 리플레이/관전 플러그인(Dow4Observer, 공식 사이트에서 최신판을 받음)과 HUD 패치(자원창 이동, 부대창 2행, 리플레이 한국어)를 함께 설치합니다.`r`n게임 원본 파일은 덮어쓰지 않고 파일을 추가만 하며, '제거'를 누르면 추가한 파일을 지웁니다. 리플레이 단축키: F10 리플레이 목록, F9 관전 막대, F7 게임 HUD 끄기.`r`n주의: 멀티플레이 파일 검사에 걸리지 않는다고 보장할 수 없습니다. 관전 슬롯을 쓰려면 방의 모두가 같은 리플레이 플러그인 버전이어야 합니다."
$tabMod.Controls.Add($lblMod)

$lblModState = New-Object Windows.Forms.Label
$lblModState.Location = '20,115'; $lblModState.Size = '840,24'
$lblModState.Font = New-Object Drawing.Font('맑은 고딕', 10, [Drawing.FontStyle]::Bold)
$tabMod.Controls.Add($lblModState)

function Update-ModState {
    if (-not $GameExeDir) { $st = '상태: 게임 폴더를 찾지 못함 → [게임 폴더 선택]을 누르세요' }
    else {
        $hud = if (Test-ModInstalled) { '설치됨' } else { '설치 안 됨' }
        $rv = Get-ReplayVersion
        $rp = if ($rv) { "설치됨 ($rv)" } elseif (Test-ReplayInstalled) { '설치됨' } else { '설치 안 됨' }
        $sp = if (-not (Test-ReplayInstalled)) { '-' } elseif (Test-SpectatorInstalled) { '설치됨' } else { '설치 안 됨' }
        $st = "HUD 패치: $hud    ·    리플레이/관전 플러그인: $rp    ·    관전 슬롯: $sp"
    }
    $lblModState.Text = $st
    if (-not $txtGameDir.Focused) { $txtGameDir.Text = $(if ($GameExeDir) { $GameExeDir } else { '' }) }
}

$btnAllInstall = New-Object Windows.Forms.Button; $btnAllInstall.Location = '20,145'; $btnAllInstall.Size = '200,40'; $btnAllInstall.Text = '모두 설치 / 업데이트'
$btnAllInstall.Font = New-Object Drawing.Font('맑은 고딕', 10, [Drawing.FontStyle]::Bold)
$btnModInstall = New-Object Windows.Forms.Button; $btnModInstall.Location = '230,147'; $btnModInstall.Size = '150,36'; $btnModInstall.Text = 'HUD 패치만 설치'
$btnReplayInstall = New-Object Windows.Forms.Button; $btnReplayInstall.Location = '390,147'; $btnReplayInstall.Size = '150,36'; $btnReplayInstall.Text = '리플레이만 설치'
$btnGameDir = New-Object Windows.Forms.Button; $btnGameDir.Location = '550,147'; $btnGameDir.Size = '150,36'; $btnGameDir.Text = '게임 폴더 선택'
$btnModRemove = New-Object Windows.Forms.Button; $btnModRemove.Location = '230,189'; $btnModRemove.Size = '150,30'; $btnModRemove.Text = 'HUD 패치 제거'
$btnReplayRemove = New-Object Windows.Forms.Button; $btnReplayRemove.Location = '390,189'; $btnReplayRemove.Size = '150,30'; $btnReplayRemove.Text = '리플레이 제거'
$lnkReplay = New-Object Windows.Forms.LinkLabel; $lnkReplay.Location = '22,196'; $lnkReplay.Size = '200,20'; $lnkReplay.Text = '리플레이 플러그인 공식 사이트'
$lnkReplay.Add_LinkClicked({ Start-Process $ReplayPage })
# 게임 폴더: 경로를 붙여넣고 [적용] (또는 Enter). [게임 폴더 선택]은 주소창에 경로를 붙여넣을 수 있는 파일 찾기 창
$lblGameDir = New-Object Windows.Forms.Label; $lblGameDir.Location = '20,94'; $lblGameDir.Size = '70,20'; $lblGameDir.Text = '게임 폴더:'
$txtGameDir = New-Object Windows.Forms.TextBox; $txtGameDir.Location = '92,91'; $txtGameDir.Size = '608,23'
$btnGameDirApply = New-Object Windows.Forms.Button; $btnGameDirApply.Location = '706,90'; $btnGameDirApply.Size = '70,24'; $btnGameDirApply.Text = '적용'
$btnLog = New-Object Windows.Forms.Button; $btnLog.Location = '710,147'; $btnLog.Size = '150,36'; $btnLog.Text = '로그 파일 위치 열기'
$btnSpecInstall = New-Object Windows.Forms.Button; $btnSpecInstall.Location = '550,189'; $btnSpecInstall.Size = '150,30'; $btnSpecInstall.Text = '관전 슬롯 설치'
$btnSpecRemove = New-Object Windows.Forms.Button; $btnSpecRemove.Location = '710,189'; $btnSpecRemove.Size = '150,30'; $btnSpecRemove.Text = '관전 슬롯 제거'
$tipSpec = New-Object Windows.Forms.ToolTip
$specTip = "[모두 설치]에는 들어가지 않고 이 버튼으로만 설치합니다.`r`n1대1 맵에 세 번째 자리 'Spectator'(관전석)를 붙이는 맵 파일입니다 (BepInEx\observer\maps, maps_solo).`r`n제거하면 맵이 원래대로 2자리가 되고, 리플레이 보기(F10)는 그대로 됩니다.`r`n같은 방의 모두가 같은 상태여야 합니다. 다르면 게임이 어긋날 수 있습니다."
$tipSpec.SetToolTip($btnSpecInstall, $specTip); $tipSpec.SetToolTip($btnSpecRemove, $specTip)
$tabMod.Controls.AddRange(@($btnSpecInstall, $btnSpecRemove))
$tabMod.Controls.AddRange(@($btnAllInstall, $btnModInstall, $btnReplayInstall, $btnGameDir, $btnModRemove, $btnReplayRemove, $lnkReplay, $lblGameDir, $txtGameDir, $btnGameDirApply, $btnLog))
function Set-GameDirFromPath([string]$path) {
    $path = $path.Trim().Trim('"')
    if (-not $path) { Show-Info '게임 폴더 경로를 입력하세요.'; return }
    if ($path -match '\.exe$') { $path = Split-Path $path -Parent }   # DawnOfWar4.exe 경로를 붙여넣어도 됨
    $d = Resolve-GameExeDir $path
    if (-not $d) { Show-Info "그 폴더에서 DawnOfWar4.exe 를 찾지 못했습니다.`r`n$path"; return }
    Set-GameDir $d
    $s = Get-ModSettings; $s.GameDir = $d; Save-ModSettings $s
    $txtGameDir.Text = $d
    Update-ModState
}
$btnGameDirApply.Add_Click({ Set-GameDirFromPath $txtGameDir.Text })
$txtGameDir.Add_KeyDown({ param($o, $e) if ($e.KeyCode -eq 'Enter') { $e.SuppressKeyPress = $true; Set-GameDirFromPath $txtGameDir.Text } })
$btnLog.Add_Click({
    if (-not $GameExeDir) { Show-Info '게임 폴더를 먼저 지정하세요.'; return }
    $log = Join-Path $GameExeDir 'BepInEx\LogOutput.log'
    if (Test-Path $log) { Start-Process explorer.exe "/select,`"$log`"" }
    elseif (Test-Path (Join-Path $GameExeDir 'BepInEx')) { Start-Process explorer.exe "`"$(Join-Path $GameExeDir 'BepInEx')`""; Show-Info "아직 로그 파일이 없습니다. 모드를 설치한 뒤 게임을 한 번 켜면 생깁니다.`r`n$log" }
    else { Show-Info "모드가 아직 설치되지 않아 로그가 없습니다.`r`n설치 후 게임을 한 번 켜면 여기에 생깁니다: $log" }
})
$btnGameDir.Add_Click({
    # 파일 찾기 창: 위쪽 주소창에 게임 폴더 경로를 붙여넣고 DawnOfWar4.exe 를 고르면 됨
    $dlg = New-Object Windows.Forms.OpenFileDialog
    $dlg.Title = 'DawnOfWar4.exe 를 고르세요 (주소창에 게임 폴더 경로를 붙여넣어도 됩니다)'
    $dlg.Filter = 'Dawn of War 4 (DawnOfWar4.exe)|DawnOfWar4.exe|실행 파일 (*.exe)|*.exe'
    $dlg.CheckFileExists = $true
    if ($GameExeDir -and (Test-Path $GameExeDir)) { $dlg.InitialDirectory = $GameExeDir }
    if ($dlg.ShowDialog($form) -ne 'OK') { return }
    Set-GameDirFromPath $dlg.FileName
})

$ms = Get-ModSettings
$modFields = @{}
$yy = 232
foreach ($f in @(@('TargetPath', '자원창 오브젝트 경로'), @('AnchorPath', '부대창 오브젝트 경로'), @('OffsetX', '가로 보정(픽셀, +오른쪽)'), @('OffsetY', '세로 보정(픽셀, +위쪽)'))) {
    $l = New-Object Windows.Forms.Label; $l.Location = New-Object Drawing.Point(20, ($yy + 3)); $l.Size = '190,22'; $l.Text = $f[1]
    $tb = New-Object Windows.Forms.TextBox; $tb.Location = New-Object Drawing.Point(215, $yy); $tb.Size = '640,24'; $tb.Text = [string]$ms[$f[0]]
    $tabMod.Controls.AddRange(@($l, $tb)); $modFields[$f[0]] = $tb; $yy += 32
}
$chkModOn = New-Object Windows.Forms.CheckBox; $chkModOn.Location = New-Object Drawing.Point(20, $yy); $chkModOn.Size = '300,24'; $chkModOn.Text = '자원창 이동 켜기'; $chkModOn.Checked = [bool]$ms.Enabled
$btnModSave = New-Object Windows.Forms.Button; $btnModSave.Location = New-Object Drawing.Point(20, ($yy + 32)); $btnModSave.Size = '200,36'; $btnModSave.Text = '설정 저장'
$lblModHint = New-Object Windows.Forms.Label; $lblModHint.Location = New-Object Drawing.Point(230, ($yy + 38)); $lblModHint.Size = '630,40'
$lblModHint.Text = '게임이 켜져 있어도 몇 초 안에 반영됩니다. 게임 중 Ctrl+F10: UI 구조를 BepInEx\ui_dump.txt 에 저장'
$chkGrid = New-Object Windows.Forms.CheckBox; $chkGrid.Location = New-Object Drawing.Point(330, $yy); $chkGrid.Size = '260,24'; $chkGrid.Text = '부대창 2행 10열 배치 켜기'; $chkGrid.Checked = [bool]$ms.GridEnabled
$chkSide = New-Object Windows.Forms.CheckBox; $chkSide.Location = New-Object Drawing.Point(600, $yy); $chkSide.Size = '280,24'; $chkSide.Text = '선택 정보창을 부대창 옆에'; $chkSide.Checked = [bool]$ms.SideEnabled
$tabMod.Controls.AddRange(@($chkModOn, $chkGrid, $chkSide, $btnModSave, $lblModHint))

function Read-ModForm {
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $s = Get-ModSettings
    $s.Enabled = $chkModOn.Checked
    $s.GridEnabled = $chkGrid.Checked
    $s.SideEnabled = $chkSide.Checked
    $s.TargetPath = $modFields['TargetPath'].Text.Trim()
    $s.AnchorPath = $modFields['AnchorPath'].Text.Trim()
    $s.OffsetX = [double]::Parse($modFields['OffsetX'].Text.Trim(), $inv)
    $s.OffsetY = [double]::Parse($modFields['OffsetY'].Text.Trim(), $inv)
    return $s
}

# 오래 걸리는 작업 중에는 버튼을 잠그고 상태 줄에 진행 상황 표시
$ModButtons = @($btnAllInstall, $btnModInstall, $btnReplayInstall, $btnModRemove, $btnReplayRemove, $btnGameDir, $btnSpecInstall, $btnSpecRemove)
$btnSpecInstall.Add_Click({
    if (-not (Ask-YesNo "관전 슬롯(1대1 맵의 관전석)을 설치할까요?`r`n같은 방의 모두가 관전 슬롯을 설치한 상태여야 합니다.")) { return }
    Invoke-ModJob { $n = Install-Spectator $ShowProgress; Show-Info "관전 슬롯을 설치했습니다. (맵 파일 $n 개)`r`n다음에 게임을 켤 때 적용됩니다." }
})
$btnSpecRemove.Add_Click({
    if (-not (Ask-YesNo "관전 슬롯을 제거할까요?`r`n1대1 맵이 원래대로 2자리가 되고, 리플레이 보기(F10)는 그대로 됩니다.")) { return }
    Invoke-ModJob { Remove-Spectator; Show-Info '관전 슬롯을 제거했습니다. 다음에 게임을 켤 때 적용됩니다.' }
})
$ShowProgress = { param($t) $lblModState.Text = $t; [Windows.Forms.Application]::DoEvents() }
function Invoke-ModJob([scriptblock]$job) {
    foreach ($b in $ModButtons) { $b.Enabled = $false }
    $form.Cursor = 'WaitCursor'; [Windows.Forms.Application]::DoEvents()
    try { & $job } catch { Show-Info "오류: $_" }
    finally { foreach ($b in $ModButtons) { $b.Enabled = $true }; $form.Cursor = 'Default'; Update-ModState }
}
$btnAllInstall.Add_Click({
    if (-not (Ask-YesNo "게임 폴더에 모드 로더, HUD 패치, 리플레이/관전 플러그인을 설치할까요?`r`n멀티플레이 파일 검사에 걸리지 않는다고 보장할 수 없습니다.")) { return }
    Invoke-ModJob {
        & $ShowProgress '모드 로더 + HUD 패치 설치 중...'
        Save-ModSettings (Read-ModForm); Install-Mod
        $rv = Install-Replay $ShowProgress
        Show-Info "설치했습니다.`r`n리플레이/관전 플러그인 $rv + HUD 패치`r`n`r`n게임을 실행하면 적용됩니다. 처음 한 번은 모드 로더 준비로 1~5분 더 걸릴 수 있습니다."
    }
})
$btnModInstall.Add_Click({
    if (-not (Ask-YesNo "게임 폴더에 BepInEx 모드 로더와 HUD 패치를 설치할까요?`r`n멀티플레이 파일 검사에 걸리지 않는다고 보장할 수 없습니다.")) { return }
    Invoke-ModJob { Save-ModSettings (Read-ModForm); Install-Mod; Show-Info '설치했습니다. 게임을 실행하면 적용됩니다.' }
})
$btnReplayInstall.Add_Click({
    $src = if (Get-BundledReplayVersion) { "패키지에 든 $(Get-BundledReplayVersion) 버전으로" } else { "공식 사이트($ReplayPage)에서 최신판을 받아" }
    if (-not (Ask-YesNo "리플레이/관전 플러그인을 $src 설치할까요?")) { return }
    Invoke-ModJob { $rv = Install-Replay $ShowProgress; Show-Info "리플레이/관전 플러그인 $rv 을(를) 설치했습니다." }
})
$btnModRemove.Add_Click({
    if (-not (Ask-YesNo 'HUD 패치를 지울까요? (리플레이 플러그인이 없으면 모드 로더도 같이 지워 게임이 원래대로 돌아갑니다)')) { return }
    Invoke-ModJob { Remove-Mod; Show-Info '제거했습니다.' }
})
$btnReplayRemove.Add_Click({
    if (-not (Ask-YesNo "리플레이/관전 플러그인을 지울까요? (저장된 리플레이 파일은 문서\DawnOfWar4\Replays 에 그대로 남습니다)")) { return }
    Invoke-ModJob { Remove-Replay; Show-Info '제거했습니다.' }
})
$btnModSave.Add_Click({
    try { Save-ModSettings (Read-ModForm); Show-Info '저장했습니다.' } catch { Show-Info "오류: $_" }
})
Update-ModState

$form.Add_FormClosing({
    param($s, $e)
    if ($script:Dirty -and -not (Ask-YesNo '저장하지 않은 단축키 변경이 있습니다. 그냥 닫을까요?')) { $e.Cancel = $true }
})

Update-BackupList
Load-Grid
$tabs.SelectedIndex = $StartTab
[void]$form.ShowDialog()
