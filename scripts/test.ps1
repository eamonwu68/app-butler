param(
    [switch]$Live,
    [switch]$SkipFixture
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    throw "找不到本地 .NET 8 SDK：$dotnet。请参考 README 的「构建环境」步骤安装。"
}

if (-not $SkipFixture) {
    Write-Host '==> 发布单文件测试安装器（FakeInstaller）' -ForegroundColor Cyan
    & $dotnet publish 'tests\Fixtures\FakeInstaller\FakeInstaller.csproj' -c Release -o 'tests\Fixtures\FakeInstaller\bin\publish' --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host '==> 构建测试套件' -ForegroundColor Cyan
& $dotnet build 'tests\AppButler.Tests\AppButler.Tests.csproj' -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$testArgs = @('tests\AppButler.Tests\bin\Release\net8.0-windows\AppButler.Tests.dll')
if ($Live) { $testArgs += '--live' }

Write-Host '==> 执行测试' -ForegroundColor Cyan
& $dotnet @testArgs
exit $LASTEXITCODE
