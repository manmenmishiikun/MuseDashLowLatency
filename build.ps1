# 配布用 zip を作る:  powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 [-GameDir "...\Muse Dash"]
# 必要なもの: .NET SDK 6 以降、MelonLoader を一度起動済みの Muse Dash (Il2Cpp アセンブリの参照のため)
param([string]$GameDir = "")
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Proj = Join-Path $Root "src\MuseDashLowLatency\MuseDashLowLatency.csproj"
$Version = ([xml](Get-Content $Proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

$bargs = @("build", $Proj, "-c", "Release", "-nologo", "-v", "q")
if ($GameDir -ne "") { $bargs += "-p:GameDir=$GameDir" }
& dotnet @bargs
if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました" }
$Bin = Join-Path $Root "src\MuseDashLowLatency\bin\Release\net6.0"

$Name = "MuseDashLowLatency-v$Version"
$Stage = Join-Path $Root "dist\$Name"
if (Test-Path $Stage) { Remove-Item $Stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path "$Stage\Mods", "$Stage\UserLibs", "$Stage\docs" | Out-Null

Copy-Item "$Bin\MuseDashLowLatency.dll" "$Stage\Mods\"
foreach ($d in "NAudio.Core.dll", "NAudio.Asio.dll", "NAudio.Wasapi.dll", "NVorbis.dll") { Copy-Item "$Bin\$d" "$Stage\UserLibs\" }
Copy-Item "$Root\installer\*" $Stage
foreach ($f in "README.md", "README_EN.md", "LICENSE", "THIRD_PARTY_NOTICES.md", "CHANGELOG.md") { Copy-Item "$Root\$f" $Stage }
Copy-Item "$Root\docs\*" "$Stage\docs\"

$Zip = Join-Path $Root "dist\$Name.zip"
if (Test-Path $Zip) { Remove-Item $Zip -Force }
# Compress-Archive (PowerShell 5.1) はパス区切りが "\" になり展開ソフトによっては崩れるので、"/" で自前作成
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zs = [IO.Compression.ZipFile]::Open($Zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $Stage -Recurse -File) {
        $rel = $f.FullName.Substring($Stage.Length + 1).Replace("\", "/")
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zs, $f.FullName, "$Name/$rel", [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $zs.Dispose() }
Write-Host "作成しました: $Zip" -ForegroundColor Green
Get-FileHash $Zip -Algorithm SHA256 | ForEach-Object { Write-Host "SHA256: $($_.Hash)" }
