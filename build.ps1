param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'build'),
    [switch]$SkipTests,
    [switch]$Preview
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework 4.8 (64-bit) compiler was not found.' }
$framework = Split-Path -Parent $compiler
$wpf = Join-Path $framework 'WPF'
$release = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
$build = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force -Path $release, $build | Out-Null
$app = Join-Path $release 'NowCodingTaskbar.exe'
$common = @('/nologo', '/codepage:65001', '/optimize+', '/warn:4', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Net.Http.dll', '/r:System.Security.dll', '/r:System.Web.Extensions.dll')
$common += 'UIAutomationClient.dll', 'UIAutomationTypes.dll', 'WindowsBase.dll' | ForEach-Object { '/r:' + (Join-Path $wpf $_) }
$sources = 'QuotaData.cs', 'QuotaTray.cs', 'TaskbarStrip.cs', 'TaskbarGlass.cs', 'GitHubUpdater.cs', 'StartupRegistration.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }

& $compiler @common '/target:winexe' "/out:$app" @sources
if ($LASTEXITCODE -ne 0) { throw "Application build failed: $LASTEXITCODE" }

if (-not $SkipTests) {
    $tests = Join-Path $build 'QuotaTests.exe'
    & $compiler @common '/target:exe' '/main:NowCodingQuotaTray.QuotaTests' "/out:$tests" @sources (Join-Path $PSScriptRoot 'QuotaTests.cs')
    if ($LASTEXITCODE -ne 0) { throw "Test build failed: $LASTEXITCODE" }
    if ($Preview) { & $tests '--preview' $build } else { & $tests }
    if ($LASTEXITCODE -ne 0) { throw "Tests failed: $LASTEXITCODE" }
}
Write-Output $app
