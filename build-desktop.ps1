[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Release",
    [switch] $FrameworkDependent,
    [switch] $SkipHookBuild
)

$ErrorActionPreference = "Stop"
$projectRoot = (Resolve-Path -LiteralPath $PSScriptRoot).Path
. (Join-Path $projectRoot 'tools\build-common.ps1')
$desktopProject = Join-Path $projectRoot "src\Zeitlind.Desktop\Zeitlind.Desktop.csproj"
$version = Read-ApplicationVersion -ProjectRoot $projectRoot
$applicationMetadata = Read-ApplicationMetadata -ProjectPath $desktopProject
$fileVersion = ($version -split '-')[0] + '.0'

if (-not $SkipHookBuild) {
    & (Join-Path $projectRoot 'build-hooks.ps1')
}
$hookPaths = Get-EmbeddedHookPaths -ProjectRoot $projectRoot

$intermediate = Join-Path $projectRoot "artifacts\intermediate"
$deployment = if ($FrameworkDependent) { 'framework-dependent' } else { 'self-contained' }
$selfContained = (-not $FrameworkDependent).ToString().ToLowerInvariant()
$staging = Join-Path $intermediate "desktop-$Configuration-$deployment"
Reset-OutputDirectory -ProjectRoot $projectRoot -Path $staging

Write-Host "Publishing WPF $deployment single EXE ($Configuration)..."
& dotnet publish $desktopProject `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained $selfContained `
    --output $staging `
    "-p:ZzzHookBinaryPath=$($hookPaths.Zzz)" `
    "-p:HsrHookBinaryPath=$($hookPaths.Hsr)" `
    "-p:GenshinHookBinaryPath=$($hookPaths.Genshin)" `
    "-p:RequireEmbeddedHook=true" `
    "-p:Version=$version" `
    "-p:AssemblyVersion=$fileVersion" `
    "-p:FileVersion=$fileVersion" `
    "-p:InformationalVersion=$version" `
    "-p:CopyOutputSymbolsToPublishDirectory=false"
if ($LASTEXITCODE -ne 0) {
    throw "Publishing the WPF application failed with exit code $LASTEXITCODE."
}

$files = @(Get-ChildItem -LiteralPath $staging -Recurse -File)
if ($files.Count -ne 1 -or $files[0].Name -ne "Zeitlind.Desktop.exe") {
    throw "Expected exactly one Zeitlind.Desktop.exe, found: $($files.Name -join ', ')"
}
Assert-ExecutableMetadata -Path $files[0].FullName -Metadata $applicationMetadata -Version $version

# Only replace this named build artifact; preserve any user exports or logs beside it.
$outputDirectory = Join-Path $projectRoot "artifacts\desktop"
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$assetName = Get-DesktopAssetName -Version $version -Configuration $Configuration -FrameworkDependent:$FrameworkDependent
$output = Join-Path $outputDirectory $assetName
Copy-Item -LiteralPath $files[0].FullName -Destination $output -Force
$currentVersionNames = @(
    foreach ($buildConfiguration in 'Release', 'Debug') {
        Get-DesktopAssetName -Version $version -Configuration $buildConfiguration
        Get-DesktopAssetName -Version $version -Configuration $buildConfiguration -FrameworkDependent
        "Zeitlind_v$($version)_$($buildConfiguration)_desktop.exe"
    }
)
$desktopAssetPattern = '^Zeitlind-v.+-win-x64(?:-debug)?(?:-with-dotnet11-runtime)?\.exe$'
$legacyAssetPattern = '^Zeitlind_v.+_(?:WPF_(?:Release|Debug)|(?:Release|Debug)_desktop)\.exe$'
foreach ($oldBuild in Get-ChildItem -LiteralPath $outputDirectory -File | Where-Object {
    ($_.Name -match $desktopAssetPattern -or $_.Name -match $legacyAssetPattern) -and
        $_.Name -notin $currentVersionNames
}) {
    try {
        Remove-Item -LiteralPath $oldBuild.FullName -Force
        Write-Host "Removed old desktop build: $($oldBuild.FullName)"
    }
    catch [System.IO.IOException] {
        Write-Warning "Could not remove old desktop build '$($oldBuild.FullName)': $($_.Exception.Message)"
    }
}
$hash = Get-FileHash -LiteralPath $output -Algorithm SHA256
Write-Host "Built single EXE: $output"
Write-Host "Size: $([math]::Round((Get-Item -LiteralPath $output).Length / 1MB, 2)) MiB"
Write-Host "SHA-256: $($hash.Hash)"
