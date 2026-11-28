# MuseDashLowLatency - インストーラー
# install.bat から実行されます。直接実行する場合:
#   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 [-GameDir "D:\...\Muse Dash"]
param([string]$GameDir = "")

$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$MelonVersion = "0.7.3"
$MelonUrl = "https://github.com/LavaGang/MelonLoader/releases/download/v$MelonVersion/MelonLoader.x64.zip"

function Say([string]$msg, [string]$color = "Gray") { Write-Host $msg -ForegroundColor $color }
function Ask([string]$q, [bool]$defaultYes) {
    $hint = if ($defaultYes) { "[Y/n]" } else { "[y/N]" }
    $a = Read-Host "$q $hint"
    if ([string]::IsNullOrWhiteSpace($a)) { return $defaultYes }
    return $a.Trim().ToLower().StartsWith("y")
}
function Fail([string]$msg) {
    Say ""
    Say "インストールを中止しました: $msg" Red
    Say "うまくいかない場合は README.md の「困ったとき」を見てください。" Yellow
    exit 1
}

Say "=============================================" Cyan
Say "  MuseDashLowLatency  インストーラー" Cyan
Say "=============================================" Cyan
Say "非公式のモッドです。利用は自己責任でお願いします。"
Say ""

# ---------- 1. ゲームの場所を探す ----------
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
            foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) {
                $libs += ($m.Groups[1].Value -replace "\\\\", "\")
            }
        }
    }
    foreach ($l in ($libs | Select-Object -Unique)) {
        $d = Join-Path $l "steamapps\common\Muse Dash"
        if (Test-Path (Join-Path $d "MuseDash.exe")) { return $d }
    }
    return $null
}

if ($GameDir -eq "") { $GameDir = Find-GameDir }
if (-not $GameDir -or -not (Test-Path (Join-Path $GameDir "MuseDash.exe"))) {
    Say "Muse Dash のフォルダが自動で見つかりませんでした。" Yellow
    Say "Steam でゲームを右クリック → 管理 → ローカルファイルを閲覧 で開いたフォルダのパスを貼り付けてください。"
    $GameDir = (Read-Host "Muse Dash のフォルダ").Trim('"', ' ')
    if (-not (Test-Path (Join-Path $GameDir "MuseDash.exe"))) { Fail "そのフォルダに MuseDash.exe がありません。" }
}
Say "ゲームのフォルダ: $GameDir" Green

# ---------- 2. ゲームが起動していないか ----------
while (Get-Process -Name "MuseDash" -ErrorAction SilentlyContinue) {
    Say "Muse Dash が起動中です。ゲームを終了してから Enter を押してください。" Yellow
    [void](Read-Host)
}

# ---------- 3. MelonLoader ----------
$mlDll = Join-Path $GameDir "MelonLoader\net6\MelonLoader.dll"
$hasMelon = (Test-Path (Join-Path $GameDir "version.dll")) -and (Test-Path $mlDll)
if ($hasMelon) {
    $v = (Get-Item $mlDll).VersionInfo.FileVersion
    Say "MelonLoader $v が入っています。" Green
    if (-not $v.StartsWith("0.7.")) {
        Say "※ 動作確認は MelonLoader 0.7.x で行っています。このバージョンで動かない場合は 0.7.x を入れ直してください。" Yellow
    }
} else {
    Say ""
    Say "モッドを動かすための土台「MelonLoader」が入っていません。" Yellow
    Say "公式配布 (GitHub: LavaGang/MelonLoader) から v$MelonVersion を自動でダウンロードして入れます。"
    if (-not (Ask "MelonLoader を入れますか?" $true)) { Fail "MelonLoader が必要です。" }
    $zip = Join-Path $env:TEMP "MelonLoader.x64.$MelonVersion.zip"
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Say "ダウンロード中..."
        Invoke-WebRequest -Uri $MelonUrl -OutFile $zip -UseBasicParsing
        Expand-Archive -Path $zip -DestinationPath $GameDir -Force
        Remove-Item $zip -ErrorAction SilentlyContinue
    } catch { Fail "MelonLoader のダウンロード/展開に失敗しました: $($_.Exception.Message)" }
    if (-not (Test-Path (Join-Path $GameDir "version.dll"))) { Fail "MelonLoader の展開結果が想定と違います。" }
    Say "MelonLoader $MelonVersion を入れました。" Green
}

# ---------- 4. モッド本体のコピー ----------
$files = @(
    @{ src = "Mods\MuseDashLowLatency.dll"; dst = "Mods" },
    @{ src = "UserLibs\NAudio.Core.dll"; dst = "UserLibs" },
    @{ src = "UserLibs\NAudio.Asio.dll"; dst = "UserLibs" },
    @{ src = "UserLibs\NAudio.Wasapi.dll"; dst = "UserLibs" },
    @{ src = "UserLibs\NVorbis.dll"; dst = "UserLibs" }
)
foreach ($f in $files) {
    $s = Join-Path $Here $f.src
    if (-not (Test-Path $s)) { Fail "$($f.src) が見つかりません。zip を全部展開してから実行してください。" }
}
try {
    foreach ($f in $files) {
        $d = Join-Path $GameDir $f.dst
        New-Item -ItemType Directory -Force -Path $d | Out-Null
        $s = Join-Path $Here $f.src
        Copy-Item $s $d -Force
        Unblock-File (Join-Path $d (Split-Path $s -Leaf)) -ErrorAction SilentlyContinue
    }
} catch { Fail "ファイルのコピーに失敗しました: $($_.Exception.Message)" }
Say "モッドをコピーしました。" Green

# ---------- 5. 出力方式 (ASIO を使うか) ----------
function Set-Pref([string]$cfg, [hashtable]$values) {
    # MelonPreferences.cfg (TOML) の [MuseDashLowLatency] セクションの値を書き換える (無ければ追加)
    $section = "[MuseDashLowLatency]"
    $lines = New-Object System.Collections.Generic.List[string]
    if (Test-Path $cfg) { foreach ($l in (Get-Content $cfg -Encoding UTF8)) { $lines.Add($l) } }
    $start = $lines.IndexOf($section)
    if ($start -lt 0) { $lines.Add(""); $lines.Add($section); $start = $lines.Count - 1 }
    foreach ($k in $values.Keys) {
        $end = $lines.Count
        for ($i = $start + 1; $i -lt $lines.Count; $i++) { if ($lines[$i].StartsWith("[")) { $end = $i; break } }
        $found = $false
        for ($i = $start + 1; $i -lt $end; $i++) {
            if ($lines[$i] -match "^\s*$k\s*=") { $lines[$i] = "$k = $($values[$k])"; $found = $true }
        }
        if (-not $found) { $lines.Insert($start + 1, "$k = $($values[$k])") }
    }
    New-Item -ItemType Directory -Force -Path (Split-Path $cfg) | Out-Null
    [IO.File]::WriteAllLines($cfg, $lines, (New-Object Text.UTF8Encoding($false)))
}

# ASIO ドライバ名と機器名の照合 / 既定の再生デバイス名の取得
$GenericAsio = 'ASIO4ALL|FlexASIO|Realtek|Generic|FL Studio|Voicemeeter|ASIO2WASAPI|Virtual'
$StopWords = @('asio','usb','audio','driver','device','speakers','speaker','line','output','outputs','digital','interface','series','and','the','high','definition','headphones','headphone')
function Get-NameTokens([string]$s) {
    @(($s.ToLower() -split '[^a-z0-9]+') | Where-Object { $_.Length -ge 3 -and $StopWords -notcontains $_ -and $_ -notmatch '^\d+$' })
}
function Test-AsioMatchesDevice([string]$asio, [string]$device) {
    if (-not $device -or $asio -match $GenericAsio) { return $false }
    $d = Get-NameTokens $device
    foreach ($t in (Get-NameTokens $asio)) { if ($d -contains $t) { return $true } }
    return $false
}

function Get-DefaultRenderDeviceName {
    try {
        if (-not ("MDLLDefaultDevice" -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class MDLLDefaultDevice {
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, out IntPtr o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int i, out PropKey key);
        [PreserveSig] int GetValue(ref PropKey key, out PropVariant value);
    }
    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct PropVariant { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }
    public static string Name() {
        var en = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        IMMDevice dev;
        if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0) return null;
        IPropertyStore ps;
        if (dev.OpenPropertyStore(0, out ps) != 0) return null;
        var key = new PropKey { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        PropVariant v;
        if (ps.GetValue(ref key, out v) != 0 || v.vt != 31) return null;
        return Marshal.PtrToStringUni(v.p);
    }
}
'@
        }
        return [MDLLDefaultDevice]::Name()
    } catch { return $null }
}

$cfg = Join-Path $GameDir "UserData\MelonPreferences.cfg"
$asio = @()
try { $asio = @(Get-ChildItem "HKLM:\SOFTWARE\ASIO" -ErrorAction Stop | ForEach-Object { $_.PSChildName }) } catch {}
$mode = "WASAPI"; $driver = ""
if ($asio.Count -gt 0) {
    # いま音を聞いている機器 (Windows の既定の再生デバイス) と名前が一致する ASIO ドライバをおすすめにする
    $defName = Get-DefaultRenderDeviceName
    $recommend = -1
    for ($i = 0; $i -lt $asio.Count; $i++) {
        if (Test-AsioMatchesDevice $asio[$i] $defName) { $recommend = $i; break }
    }
    Say ""
    if ($defName) { Say "いま音が出ている機器 (Windows の既定の再生デバイス): $defName" }
    Say "この PC には ASIO ドライバがあります:" Cyan
    for ($i = 0; $i -lt $asio.Count; $i++) {
        $n = $asio[$i]
        $note = ""
        if ($i -eq $recommend) { $note = "  ← あなたの環境へのおすすめ (いま音が出ている機器のドライバです)" }
        elseif ($n -match $GenericAsio) { $note = "  (非推奨: ゲームのボイス等が鳴らなくなる場合があります)" }
        Say ("  {0}. {1}{2}" -f ($i + 1), $n, $note)
    }
    Say ""
    Say "ASIO は、オーディオインターフェースから音を聞いている人向けの、さらに速い出力方式です。"
    if ($recommend -ge 0) {
        Say "あなたの環境へのおすすめのドライバを使うなら、そのまま Enter を押してください。"
        $a = Read-Host "使う ASIO ドライバの番号 (Enter = $($recommend + 1) を使う / 0 = 使わない)"
        if ([string]::IsNullOrWhiteSpace($a)) { $a = "$($recommend + 1)" }
    } else {
        Say "いま音が出ている機器と一致する ASIO ドライバは見つかりませんでした。"
        Say "よく分からなければ Enter (使わない) で OK です。通常モード / 高速モードでも十分に遅延は減ります。"
        $a = Read-Host "使う ASIO ドライバの番号 (Enter = 使わない)"
    }
    if ($a -match '^\d+$' -and [int]$a -ge 1 -and [int]$a -le $asio.Count) {
        $mode = "ASIO"; $driver = $asio[[int]$a - 1]
    }
}
try {
    Set-Pref $cfg @{ "OutputMode" = "`"$mode`""; "AsioDriver" = "`"$driver`"" }
    if ($mode -eq "ASIO") { Say "出力方式: ASIO ($driver)" Green } else { Say "出力方式: 通常モード / 高速モード (WASAPI。機器が対応していれば自動で高速モード)" Green }
} catch { Say "設定ファイルの書き込みに失敗しました (後で手動で設定できます): $($_.Exception.Message)" Yellow }

# ---------- 完了 ----------
Say ""
Say "インストール完了！" Green
Say "  - Steam から普通に Muse Dash を起動してください。"
if (-not $hasMelon) { Say "  - 初回だけ MelonLoader の準備で起動に数分かかります (黒い画面のまま待つ)。" Yellow }
Say "  - 音の遅れが減った分、ゲーム内の「判定調整 (オフセット)」はマイナス方向に合わせ直してください。"
Say "  - 元に戻したいときは uninstall.bat を実行します。"
Say ""
