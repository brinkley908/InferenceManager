<#
.SYNOPSIS
	Cross-publishes the Inference Manager Avalonia application from Windows to
	Linux x64 as a self-contained deployment (no .NET runtime installation
	required on the target machine).

.DESCRIPTION
	Runs `dotnet publish` for the linux-x64 runtime into publish\linux-x64 in
	the project root. The published output contains the application binary,
	the complete .NET 10 runtime, Avalonia native assets (libSkiaSharp.so) and
	all managed assemblies.

	The Windows development workflow is unaffected: normal Windows builds and
	`dotnet run` continue to use the default host RID.

.PARAMETER Configuration
	Build configuration to publish. Defaults to Release.

.PARAMETER Runtime
	Target runtime identifier. Defaults to linux-x64.

.PARAMETER OutputPath
	Directory receiving the published output. Defaults to
	<project root>\publish\linux-x64.

.PARAMETER BuildId
	Unique build identifier embedded into the published binary (typically a
	UTC publish timestamp such as 20261218163500Z). Passed explicitly to
	dotnet publish via -p:BuildId so it is always recompiled into the
	assembly even with incremental builds. When omitted, the application
	falls back to an explicit "development build" footer; no value is
	invented.

.EXAMPLE
	.\publish-linux-x64.ps1
.EXAMPLE
	.\publish-linux-x64.ps1 -BuildId ([DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + 'Z')
#>
[CmdletBinding()]
param(
	[ValidateSet('Debug', 'Release')]
	[string]$Configuration = 'Release',

	[string]$Runtime = 'linux-x64',

	[string]$OutputPath = '',

	[string]$BuildId = ''
)

$ErrorActionPreference = 'Stop'

$projectRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($projectRoot)) {
	$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
}
if ([string]::IsNullOrEmpty($OutputPath)) {
	$OutputPath = Join-Path $projectRoot 'publish\linux-x64'
}

$project = Join-Path $projectRoot 'InferenceManager.UI\InferenceManager.UI.csproj'

Write-Host "Publishing Inference Manager -> $Runtime (self-contained, $Configuration)" -ForegroundColor Cyan
Write-Host "Project: $project"
Write-Host "Output:  $OutputPath"
if (-not [string]::IsNullOrWhiteSpace($BuildId)) {
	Write-Host "BuildId: $BuildId"
}
Write-Host ''

$publishArguments = @(
	$project,
	'--configuration', $Configuration,
	'--runtime', $Runtime,
	'--self-contained', 'true',
	'--output', $OutputPath
)
if (-not [string]::IsNullOrWhiteSpace($BuildId)) {
	$publishArguments += "--property:BuildId=$BuildId"
}

dotnet publish @publishArguments

if ($LASTEXITCODE -ne 0) {
	throw "dotnet publish failed with exit code $LASTEXITCODE."
}

# --- Verification of the published output -------------------------------

$applicationBinary = Join-Path $OutputPath 'InferenceManager.UI'
$managedAssembly = Join-Path $OutputPath 'InferenceManager.UI.dll'

Write-Host ''
Write-Host 'Publish verification:' -ForegroundColor Cyan

if (-not (Test-Path -LiteralPath $applicationBinary)) {
	throw "Expected Linux application binary not found: $applicationBinary"
}
Write-Host "  [OK] Linux application binary: $applicationBinary"

if (-not (Test-Path -LiteralPath $managedAssembly)) {
	throw "Expected managed assembly not found: $managedAssembly"
}
Write-Host "  [OK] Managed assembly:           $managedAssembly"

$requiredAssemblies = @(
	'InferenceManager.Core.dll',
	'InferenceManager.Infrastructure.Hardware.dll',
	'InferenceManager.Infrastructure.LlamaCpp.dll',
	'InferenceManager.Infrastructure.Linux.dll',
	'Avalonia.dll',
	'Avalonia.Desktop.dll',
	'Avalonia.Themes.Fluent2.dll',
	'Avalonia.Fonts.Inter.dll',
	'SkiaSharp.dll'
)

foreach ($name in $requiredAssemblies) {
	$path = Join-Path $OutputPath $name
	if (-not (Test-Path -LiteralPath $path)) {
		throw "Required assembly missing from published output: $name"
	}
	Write-Host "  [OK] $name"
}

# Avalonia's Skia rendering ships native Linux libraries (libSkiaSharp.so,
# libHarfBuzzSharp.so). A single-RID self-contained publish places them
# flat next to the application binary (or under runtimes/<rid>/native for
# portable deployments); accept either layout.
$nativeRoot = @(Get-ChildItem -LiteralPath $OutputPath -File | Where-Object { $_.Name -like '*.so*' })
$nativeRuntimeDir = Join-Path $OutputPath "runtimes\$Runtime\native"
if (Test-Path -LiteralPath $nativeRuntimeDir) {
	$nativeRoot += Get-ChildItem -LiteralPath $nativeRuntimeDir -File
}

if ($nativeRoot.Count -gt 0) {
	Write-Host "  [OK] Native Linux dependencies ($($nativeRoot.Count) files):"
	foreach ($file in ($nativeRoot | Sort-Object Name)) {
		Write-Host "       - $($file.Name) ($([math]::Round($file.Length / 1KB, 0)) KB)"
	}
}
else {
	throw "No native Linux libraries (*.so) found in the published output."
}

$size = (Get-ChildItem -LiteralPath $OutputPath -Recurse -File | Measure-Object -Property Length -Sum).Sum
Write-Host ''
Write-Host ("Published output size: {0:N1} MB" -f ($size / 1MB))
Write-Host ''
Write-Host 'Launch on Ubuntu (after transferring this directory):' -ForegroundColor Green
Write-Host '  chmod +x InferenceManager.UI'
Write-Host '  ./InferenceManager.UI'