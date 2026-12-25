param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "dist\xbot-deployer-skill"
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
$source = Join-Path $PSScriptRoot "xbot-deployer"
$stage = Join-Path $OutputDir "xbot-deployer"
$scriptsDir = Join-Path $stage "scripts"
$referencesDir = Join-Path $stage "references"

if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $scriptsDir, $referencesDir | Out-Null
Copy-Item -LiteralPath (Join-Path $source "SKILL.md") -Destination (Join-Path $stage "SKILL.md")
Copy-Item -LiteralPath (Join-Path $source "references\cli-reference.md") -Destination (Join-Path $referencesDir "cli-reference.md")

$dotnet = Get-Command dotnet -ErrorAction Stop
& $dotnet.Source publish (Join-Path $repoRoot "XbotDeployer.Cli\XbotDeployer.Cli.csproj") `
    -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
    -o $scriptsDir --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exe = Join-Path $scriptsDir "xbot-deployer.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Expected executable not found: $exe"
}
# The project reference can leave the GUI app's runtimeconfig.json beside the
# self-contained CLI. It is not needed by the bundled executable; keep only the exe.
Get-ChildItem -LiteralPath $scriptsDir -File | Where-Object { $_.Name -ne "xbot-deployer.exe" } | Remove-Item -Force

$zip = Join-Path $OutputDir ("xbot-deployer-skill-" + $Runtime + ".zip")
if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip -Force
}
Compress-Archive -Path $stage -DestinationPath $zip -Force

Write-Host "Skill staged at: $stage"
Write-Host "Archive: $zip"
Write-Host ("Archive SHA256: " + (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash)
Write-Host ("EXE SHA256: " + (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash)
