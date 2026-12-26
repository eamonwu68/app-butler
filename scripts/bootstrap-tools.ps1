# Downloads the build tools used by scripts/test.ps1 and scripts/release.ps1 into .tools/.
# Network access is required. Nothing is installed system-wide.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$tools = Join-Path $root '.tools'
New-Item -ItemType Directory -Force -Path $tools | Out-Null

$dotnet = Join-Path $tools 'dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    Write-Host 'Downloading .NET 8 SDK into .tools/dotnet ...' -ForegroundColor Cyan
    $installScript = Join-Path $env:TEMP 'dotnet-install.ps1'
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installScript -UseBasicParsing
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $installScript -Channel 8.0 -InstallDir (Join-Path $tools 'dotnet') -NoPath
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
    Write-Host '.NET 8 SDK already present.' -ForegroundColor Green
}

$iscc = Join-Path $tools 'InnoSetup6\ISCC.exe'
if (-not (Test-Path -LiteralPath $iscc)) {
    Write-Host 'Downloading Inno Setup 6.7.4 into .tools/InnoSetup6 ...' -ForegroundColor Cyan
    $setup = Join-Path $env:TEMP 'innosetup-6.7.4.exe'
    Invoke-WebRequest -Uri 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe' -OutFile $setup -UseBasicParsing
    $installDir = Join-Path $tools 'InnoSetup6'
    $process = Start-Process -FilePath $setup -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CURRENTUSER',("/DIR=`"$installDir`""),'/NOICONS') -PassThru -Wait -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "Inno Setup installer failed with exit code $($process.ExitCode)." }
} else {
    Write-Host 'Inno Setup 6 already present.' -ForegroundColor Green
}

Write-Host ''
Write-Host 'Tools ready:' -ForegroundColor Green
& $dotnet --version
Write-Host $iscc
