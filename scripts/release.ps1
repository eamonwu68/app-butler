param(
    [string]$Version,
    [switch]$SkipTests,
    [switch]$SkipInstaller,
    [switch]$SkipLive
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
$iscc = Join-Path $root '.tools\InnoSetup6\ISCC.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { throw "找不到本地 .NET 8 SDK：$dotnet" }
if (-not (Test-Path -LiteralPath $iscc)) { throw "找不到本地 Inno Setup 6：$iscc" }

$versionFile = Join-Path $root 'version.txt'
$current = (Get-Content -LiteralPath $versionFile -Raw -Encoding UTF8).Trim()
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = $current
} else {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "版本号必须为 SemVer 三段式（如 1.0.1），收到：$Version" }
    if ($Version -ne $current) {
        if ([version]$Version -le [version]$current) { throw "新版本 $Version 必须高于当前版本 $current" }
        [IO.File]::WriteAllText($versionFile, $Version + "`n", [Text.UTF8Encoding]::new($false))
        Write-Host "==> 版本从 $current 升至 $Version" -ForegroundColor Yellow
    }
}

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "version.txt 内容无效：$Version" }
$changelog = Get-Content -LiteralPath (Join-Path $root 'CHANGELOG.md') -Raw -Encoding UTF8
if ($changelog -notmatch ("(?m)^## \[" + [regex]::Escape($Version) + "\]")) {
    throw "CHANGELOG.md 中缺少 [$Version] 发布说明章节，请先补充后再发布。"
}

if (-not $SkipTests) {
    Write-Host '==> 自动化测试' -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot 'test.ps1')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if (-not $SkipLive) {
        Write-Host '==> 实时更新源冒烟检查' -ForegroundColor Cyan
        & $dotnet 'tests\AppButler.Tests\bin\Release\net8.0-windows\AppButler.Tests.dll' --live
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}

$distDir = Join-Path $root "dist\AppButler-$Version\win-x64"
if (Test-Path -LiteralPath $distDir) { Remove-Item -LiteralPath $distDir -Recurse -Force }
Write-Host "==> 发布自包含单文件应用 v$Version" -ForegroundColor Cyan
& $dotnet publish 'src\AppButler\AppButler.csproj' -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
    -o $distDir --nologo -v minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$appExe = Join-Path $distDir 'AppButler.exe'
if (-not (Test-Path -LiteralPath $appExe)) { throw "发布输出缺少 AppButler.exe：$distDir" }

$releaseDir = Join-Path $root 'release'
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
$setupName = "AppButler-Setup-$Version.exe"
$setupPath = Join-Path $releaseDir $setupName

if (-not $SkipInstaller) {
    Write-Host '==> 编译中文安装包（Inno Setup）' -ForegroundColor Cyan
    if (Test-Path -LiteralPath $setupPath) { Remove-Item -LiteralPath $setupPath -Force }
    $env:APPBUTLER_VERSION = $Version
    & $iscc (Join-Path $root 'installer\AppButler.iss') /Q
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if (-not (Test-Path -LiteralPath $setupPath)) { throw "Inno Setup 未生成预期安装包：$setupPath" }
}

$appHash = (Get-FileHash -LiteralPath $appExe -Algorithm SHA256).Hash.ToLowerInvariant()
$appSize = (Get-Item -LiteralPath $appExe).Length
$portableName = "AppButler-$Version-portable.exe"
$portablePath = Join-Path $releaseDir $portableName
Copy-Item -LiteralPath $appExe -Destination $portablePath -Force
$releaseDate = (Get-Date).ToString('yyyy-MM-dd')
$notesLines = New-Object System.Collections.Generic.List[string]
$notesLines.Add("# 应用管家 v$Version")
$notesLines.Add('')
$notesLines.Add("发布日期：$releaseDate")
$notesLines.Add('')
$inSection = $false
foreach ($line in ($changelog -split "`r?`n")) {
    if ($line -match '^## \[') {
        $inSection = $line -match ("^## \[" + [regex]::Escape($Version) + "\]")
        continue
    }
    if ($inSection) {
        if ($line -match '^### ') { continue }
        $notesLines.Add($line)
    }
}
$releaseNotes = ($notesLines -join "`n").Trim() + "`n"
[IO.File]::WriteAllText((Join-Path $releaseDir 'RELEASE_NOTES.md'), $releaseNotes, [Text.UTF8Encoding]::new($false))

$historyPath = Join-Path $releaseDir 'release-history.json'
$history = @()
if (Test-Path -LiteralPath $historyPath) {
    try {
        $loadedHistory = @(Get-Content -LiteralPath $historyPath -Raw -Encoding UTF8 | ConvertFrom-Json)
        # Windows PowerShell 5.1 emits a one-element JSON array as a nested array object.
        if ($loadedHistory.Count -eq 1 -and $loadedHistory[0] -is [System.Array]) {
            $history = @($loadedHistory[0])
        } else {
            $history = @($loadedHistory)
        }
    } catch { $history = @() }
}
$history = @($history | ForEach-Object { $_ } | Where-Object { $_ -isnot [System.Array] -and $_.version -ne $Version })

$setupInfo = $null
$setupSha = $null
if (Test-Path -LiteralPath $setupPath) {
    $setupHash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $setupSize = (Get-Item -LiteralPath $setupPath).Length
    $setupSha = $setupHash
    $setupInfo = [ordered]@{
        file = $setupName
        bytes = $setupSize
        sha256 = $setupHash
    }
    [IO.File]::WriteAllText((Join-Path $releaseDir ($setupName + '.sha256')), "$setupHash  $setupName`n", [Text.UTF8Encoding]::new($false))
}

$existingBuild = 0
foreach ($entry in $history) {
    if ($null -ne $entry.build -and [int]$entry.build -gt $existingBuild) { $existingBuild = [int]$entry.build }
}
$build = $existingBuild + 1
$entry = [ordered]@{
    version = $Version
    build = $build
    channel = 'stable'
    releaseDate = $releaseDate
    installer = $setupInfo
    portable = [ordered]@{ file = $portableName; bytes = $appSize; sha256 = $appHash }
    notes = 'RELEASE_NOTES.md'
}
$historyList = @($history) + @([pscustomobject]$entry)
$historyJson = ConvertTo-Json -InputObject @($historyList) -Depth 8
[IO.File]::WriteAllText($historyPath, $historyJson + "`n", [Text.UTF8Encoding]::new($false))

$latest = [ordered]@{
    name = 'AppButler'
    displayName = '应用管家'
    version = $Version
    build = $build
    channel = 'stable'
    releaseDate = $releaseDate
    minimumWindows = 'Windows 10 1809 (x64)'
    architecture = 'x64'
    installer = $setupInfo
    portable = $entry.portable
    notes = 'RELEASE_NOTES.md'
    downloadUrl = $null
    selfUpdateConfigured = $false
}
$latestJson = ConvertTo-Json -InputObject $latest -Depth 8
[IO.File]::WriteAllText((Join-Path $releaseDir 'latest.json'), $latestJson + "`n", [Text.UTF8Encoding]::new($false))

$sumLines = @()
if ($setupSha) { $sumLines += "$setupSha  $setupName" }
$sumLines += "$appHash  $portableName"
$sumLines += "$appHash  dist/AppButler-$Version/win-x64/AppButler.exe"
[IO.File]::WriteAllText((Join-Path $releaseDir 'SHA256SUMS.txt'), ($sumLines -join "`n") + "`n", [Text.UTF8Encoding]::new($false))

Write-Host ''
Write-Host '发布完成' -ForegroundColor Green
Write-Host "  版本：$Version（build $build）"
if ($setupInfo) { Write-Host ("  安装包：{0}（{1:N1} MB）" -f $setupPath, ($setupInfo.bytes / 1MB)) }
Write-Host "  便携版：$portablePath（$([math]::Round($appSize/1MB,1)) MB）"
Write-Host "  安装包 SHA-256：$setupSha"
Write-Host "  便携版 SHA-256：$appHash"
Write-Host "  发布清单：$(Join-Path $releaseDir 'latest.json')"
