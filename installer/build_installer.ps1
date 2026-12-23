# MacDockLauncher Inno Setup インストーラ ローカルビルドスクリプト
# 使い方: powershell -ExecutionPolicy Bypass -File installer\build_installer.ps1

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

# .csproj からバージョンを読み取り（2.0.0 → 2.00 のように表示整形）
[xml]$csproj = Get-Content 'MacDockLauncher.csproj' -Encoding UTF8
$rawVer = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$verObj = [Version]$rawVer
$displayVer = if ($verObj.Major -ge 2 -and $verObj.Build -eq 0) {
    "$($verObj.Major).$($verObj.Minor.ToString('00'))"
} else {
    $rawVer
}

Write-Host "=== MacDockLauncher v$displayVer インストーラ ビルド開始 ===" -ForegroundColor Cyan

# ISCC.exe（Inno Setup 6 コンパイラ）を自動検出
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe'
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw 'Inno Setup 6 (ISCC.exe) が見つかりません。winget install JRSoftware.InnoSetup でインストールしてください。'
}
Write-Host "Inno Setup: $iscc"

# 1. 自己完結型 Release ビルドをステージングフォルダへ出力
$stageDir = Join-Path $repoRoot 'release_stage'
if (Test-Path $stageDir) {
    Remove-Item $stageDir -Recurse -Force
}

dotnet publish MacDockLauncher.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o (Join-Path $stageDir 'app')

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish が失敗しました (ExitCode=$LASTEXITCODE)"
}

# 2. Inno Setup コンパイル実行
& $iscc "/DMyAppVersion=$displayVer" "/DSourceDir=$stageDir\app" (Join-Path $PSScriptRoot 'MacDockLauncher.iss')
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe のコンパイルが失敗しました (ExitCode=$LASTEXITCODE)"
}

# 3. SHA256 チェックサムを生成し、ステージングフォルダを掃除
$setupExe = Join-Path $PSScriptRoot 'MacDockLauncher_Setup.exe'
$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash
$shaPath = Join-Path $PSScriptRoot 'SHA256.txt'
[System.IO.File]::WriteAllText($shaPath, "$hash  MacDockLauncher_Setup.exe", [System.Text.UTF8Encoding]::new($false))

Remove-Item $stageDir -Recurse -Force

$sizeMb = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host "=== 完了 ===" -ForegroundColor Green
Write-Host "出力EXE: $setupExe ($sizeMb MB)"
Write-Host "SHA256 : $hash"

