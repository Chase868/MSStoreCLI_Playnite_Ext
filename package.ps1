$ErrorActionPreference = "Stop"

$projectPath = Join-Path $PSScriptRoot "StoreCliInstaller.csproj"
$artifactPath = Join-Path $PSScriptRoot "artifacts"
$outputPath = Join-Path $artifactPath "build"
$packagePath = Join-Path $artifactPath "MicrosoftStoreCliInstaller.pext"
$archivePath = Join-Path $artifactPath "MicrosoftStoreCliInstaller.zip"

New-Item -ItemType Directory -Force -Path $artifactPath | Out-Null
dotnet build $projectPath -c Release "-p:OutDir=$outputPath\"
if ($LASTEXITCODE -ne 0) {
    throw "Plugin build failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path (Join-Path $outputPath "StoreCliInstaller.dll"))) {
    throw "Expected plugin assembly was not produced at $outputPath."
}

$packageFiles = @(
    (Join-Path $outputPath "StoreCliInstaller.dll"),
    (Join-Path $outputPath "extension.yaml")
)
Compress-Archive -Path $packageFiles -DestinationPath $archivePath -Force
Move-Item -Path $archivePath -Destination $packagePath -Force
Write-Output "Created $packagePath"
