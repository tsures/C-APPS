$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
& dotnet run --project .\tests\ExcelLinkManager.Tests\ExcelLinkManager.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "Regression checks failed ($LASTEXITCODE)." }
