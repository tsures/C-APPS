$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'Suron.ProjectTracker\Suron.ProjectTracker.csproj'
$output = Join-Path $root 'publish'

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:PublishTrimmed=false `
    -o $output

if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Write-Host "Published to $output"
