# MuseDashLowLatency - アンインストーラー
param([string]$GameDir = "")
$ErrorActionPreference = "Stop"
function Say([string]$msg, [string]$color = "Gray") { Write-Host $msg -ForegroundColor $color }

function Find-GameDir {
    $roots = @()
    foreach ($k in @("HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam")) {
        try {
            $p = Get-ItemProperty -Path $k -ErrorAction Stop
            if ($p.SteamPath) { $roots += ($p.SteamPath -replace "/", "\") }
            if ($p.InstallPath) { $roots += $p.InstallPath }
        } catch {}
    }
    $roots += "C:\Program Files (x86)\Steam"
    $libs = @()
    foreach ($r in ($roots | Select-Object -Unique)) {
        $libs += $r
        $vdf = Join-Path $r "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) { $libs += ($m.Groups[1].Value -replace "\\\\", "\") }
        }
    }
    foreach ($l in ($libs | Select-Object -Unique)) {
        $d = Join-Path $l "steamapps\common\Muse Dash"
        if (Test-Path (Join-Path $d "MuseDash.exe")) { return $d }
    }
    return $null
}

Say "MuseDashLowLatency  アンインストーラー" Cyan
if ($GameDir -eq "") { $GameDir = Find-GameDir }
if (-not $GameDir -or -not (Test-Path (Join-Path $GameDir "MuseDash.exe"))) {
    $GameDir = (Read-Host "Muse Dash のフォルダのパスを貼り付けてください").Trim('"', ' ')
    if (-not (Test-Path (Join-Path $GameDir "MuseDash.exe"))) { Say "MuseDash.exe が見つかりません。" Red; exit 1 }
}
while (Get-Process -Name "MuseDash" -ErrorAction SilentlyContinue) {
    Say "Muse Dash が起動中です。ゲームを終了してから Enter を押してください。" Yellow
    [void](Read-Host)
}

$mod = Join-Path $GameDir "Mods\MuseDashLowLatency.dll"
if (Test-Path $mod) { Remove-Item $mod -Force; Say "modを削除しました。" Green } else { Say "modは入っていませんでした。" }

Say ""
Say "補助ファイル (UserLibs の NAudio*.dll / NVorbis.dll) も削除しますか?"
Say "他のmodが使っている可能性があるので、よく分からなければ残して問題ありません (残しても何も起きません)。"
$a = Read-Host "削除する? [y/N]"
if ($a.Trim().ToLower().StartsWith("y")) {
    foreach ($n in @("NAudio.Core.dll", "NAudio.Asio.dll", "NAudio.Wasapi.dll", "NVorbis.dll")) {
        $p = Join-Path $GameDir "UserLibs\$n"
        if (Test-Path $p) { Remove-Item $p -Force }
    }
    Say "削除しました。" Green
}
Say ""
Say "完了しました。MelonLoader 自体は残っています (他のmodを使わないなら、"
Say "ゲームを終了してから、ゲームフォルダの version.dll と MelonLoader フォルダを削除すれば完全に元に戻せます)。"
