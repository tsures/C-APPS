$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
& dotnet run --project .\src\ExcelLinkManager.Wpf\ExcelLinkManager.Wpf.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "Application exited with code $LASTEXITCODE." }
