param(
    [switch]$ResetData
)

# Builds a dev-only variant with deterministic fixture services (UI_FIXTURE) so the real WPF UI
# can be exercised without touching real applications or the real profile. Never used for release.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'

& $dotnet build 'src\AppButler\AppButler.csproj' -c Release -p:RequireElevation=false -p:DefineConstants=UI_FIXTURE --nologo -v minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$src = Join-Path $root 'src\AppButler\bin\Release\net8.0-windows'
$dst = Join-Path $root 'artifacts\ui-fixture\app'
if (Test-Path -LiteralPath $dst) { Remove-Item -LiteralPath $dst -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Copy-Item -Path (Join-Path $src '*') -Destination $dst -Recurse -Force

if ($ResetData) {
    $data = Join-Path ([IO.Path]::GetTempPath()) 'AppButlerUiFixture'
    if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }
}

# Restore the normal dev build so the default output folder never contains fixture services.
& $dotnet build 'src\AppButler\AppButler.csproj' -c Release -p:RequireElevation=false --nologo -v quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "UI 验收夹具已生成：$dst\AppButler.exe（仅用于界面验收，不会真实安装软件）" -ForegroundColor Green
