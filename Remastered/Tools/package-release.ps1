<#
.SYNOPSIS
Builds an AssetRipperRemastered release archive locally, the same way the Remastered Release workflow does.

.DESCRIPTION
Publishes AssetRipper.GUI.Free with Native AOT into an empty folder, writes compile_time.txt, and packs the
executable, its native libraries and compile_time.txt into a flat archive laid out like the official AssetRipper
release assets, named with an AssetRipperRemastered_ prefix: a zip for Windows and a tar.xz for Linux and macOS.

Only the files AssetRipper's own release archives contain are packed. Symbol files, appsettings*.json,
staticwebassets files, logs, settings and temp folders never go into the archive.

Native AOT cannot build for another operating system, so build each platform on that operating system.
Needs the .NET 11 SDK. On Windows it uses the tar.exe that ships with Windows 10 and later.

.PARAMETER Runtime
The runtime identifier to build: win-x64 (default), win-arm64, linux-x64, linux-arm64, osx-x64 or osx-arm64.

.PARAMETER VersionSuffix
The Remastered version suffix, for example remastered.2. The build reports <AssetRipper version>-<suffix>.
Defaults to remastered.local, which marks a build that was not made by the release workflow.

.PARAMETER OutputDirectory
Where the publish folder and the archive go. Defaults to Source/0Bins/RemasteredRelease in this repository.
The publish folder is <OutputDirectory>/<Runtime>/publish and is emptied first.

.PARAMETER Dotnet
The dotnet executable to use. Defaults to the one on PATH.

.EXAMPLE
./Remastered/Tools/package-release.ps1

.EXAMPLE
./Remastered/Tools/package-release.ps1 -Runtime win-arm64 -VersionSuffix remastered.2 -OutputDirectory ../release
#>
[CmdletBinding()]
param(
	[ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
	[string]$Runtime = 'win-x64',

	# (?-i): ValidatePattern ignores case by default; the release workflow accepts only a lowercase "remastered".
	[ValidatePattern('(?-i)^remastered(\.[0-9A-Za-z-]+)*$')]
	[string]$VersionSuffix = 'remastered.local',

	[string]$OutputDirectory,

	[string]$Dotnet = 'dotnet'
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

# The same platforms, executable names and archive formats as upstream's publish.yml.
$platforms = @{
	'win-x64'     = @{ Name = 'win_x64'; Executable = 'AssetRipper.GUI.Free.exe'; Archive = 'zip'; Os = 'Windows' }
	'win-arm64'   = @{ Name = 'win_arm64'; Executable = 'AssetRipper.GUI.Free.exe'; Archive = 'zip'; Os = 'Windows' }
	'linux-x64'   = @{ Name = 'linux_x64'; Executable = 'AssetRipper.GUI.Free'; Archive = 'tar'; Os = 'Linux' }
	'linux-arm64' = @{ Name = 'linux_arm64'; Executable = 'AssetRipper.GUI.Free'; Archive = 'tar'; Os = 'Linux' }
	'osx-x64'     = @{ Name = 'mac_x64'; Executable = 'AssetRipper.GUI.Free'; Archive = 'tar'; Os = 'MacOS' }
	'osx-arm64'   = @{ Name = 'mac_arm64'; Executable = 'AssetRipper.GUI.Free'; Archive = 'tar'; Os = 'MacOS' }
}
$platform = $platforms[$Runtime]

function Get-HostOs
{
	if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)
	{
		return 'Windows'
	}
	if (Get-Variable -Name IsMacOS -ValueOnly -ErrorAction SilentlyContinue)
	{
		return 'MacOS'
	}
	return 'Linux'
}

function Format-Size([long]$Bytes)
{
	return '{0:N0} B ({1:N1} MiB)' -f $Bytes, ($Bytes / 1MB)
}

$hostOs = Get-HostOs
if ($hostOs -ne $platform.Os)
{
	throw "$Runtime must be built on $($platform.Os); this machine runs $hostOs. Native AOT does not cross-compile between operating systems."
}

$repositoryRoot = (Resolve-Path (Join-Path (Join-Path $PSScriptRoot '..') '..')).ProviderPath
$project = [IO.Path]::Combine($repositoryRoot, 'Source', 'AssetRipper.GUI.Free', 'AssetRipper.GUI.Free.csproj')
if (-not (Test-Path -LiteralPath $project))
{
	throw "Project not found: $project"
}
if (-not $OutputDirectory)
{
	$OutputDirectory = [IO.Path]::Combine($repositoryRoot, 'Source', '0Bins', 'RemasteredRelease')
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$publishDirectory = [IO.Path]::Combine($OutputDirectory, $Runtime, 'publish')

$sdkVersion = (& $Dotnet --version | Select-Object -Last 1).Trim()
if ($LASTEXITCODE -ne 0 -or [int]($sdkVersion.Split('.')[0]) -lt 11)
{
	throw "The .NET 11 SDK is required; '$Dotnet --version' printed '$sdkVersion'."
}

$propsText = [IO.File]::ReadAllText([IO.Path]::Combine($repositoryRoot, 'Source', 'Directory.Build.props'))
$versionPrefix = [regex]::Match($propsText, '<VersionPrefix>([^<]+)</VersionPrefix>').Groups[1].Value
Write-Host "Building AssetRipperRemastered $versionPrefix-$VersionSuffix for $Runtime with .NET SDK $sdkVersion"

# A clean publish folder, so files from earlier runs (logs, settings, temp folders) cannot end up in the archive.
if (Test-Path -LiteralPath $publishDirectory)
{
	Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

# Same command as the release workflow. DebugType=none writes no symbol files and embeds no symbol path in the
# executable; SatelliteResourceLanguages=en leaves out compiler message translations that are never loaded.
$publishArguments = @(
	'publish', $project,
	'-c', 'Release',
	'-r', $Runtime,
	'-o', $publishDirectory,
	"-p:VersionSuffix=$VersionSuffix",
	'-p:DebugType=none',
	'-p:SatelliteResourceLanguages=en'
)
& $Dotnet @publishArguments
if ($LASTEXITCODE -ne 0)
{
	throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$executable = [IO.Path]::Combine($publishDirectory, $platform.Executable)
if (-not (Test-Path -LiteralPath $executable))
{
	throw "The publish folder has no $($platform.Executable)."
}

# compile_time.txt holds the output of `date -u`, for example "Mon Dec  7 18:48:30 UTC 2026".
$now = [DateTime]::UtcNow
$invariant = [Globalization.CultureInfo]::InvariantCulture
$compileTime = '{0} {1} {2,2} {3} UTC {4}' -f $now.ToString('ddd', $invariant), $now.ToString('MMM', $invariant), $now.Day, $now.ToString('HH:mm:ss', $invariant), $now.Year.ToString($invariant)
[IO.File]::WriteAllText([IO.Path]::Combine($publishDirectory, 'compile_time.txt'), "$compileTime`n", (New-Object Text.UTF8Encoding $false))

# Upstream's whitelist: the executable, the native libraries next to it and compile_time.txt.
$libraries = @(Get-ChildItem -LiteralPath $publishDirectory -File | Where-Object { $_.Extension -in '.dll', '.so', '.dylib' } | Sort-Object Name | ForEach-Object { $_.Name })
if ($platform.Archive -eq 'zip')
{
	$entries = @($platform.Executable) + $libraries + @('compile_time.txt')
}
else
{
	$entries = @($platform.Executable, 'compile_time.txt') + $libraries
}
$forbidden = @($entries | Where-Object { $_ -match '\.(pdb|dbg|json|log|xml)$|\.dSYM' })
if ($forbidden.Count -gt 0)
{
	throw "Refusing to pack development files: $($forbidden -join ', ')"
}

$archiveName = "AssetRipperRemastered_$($platform.Name)" + $(if ($platform.Archive -eq 'zip') { '.zip' } else { '.tar.xz' })
$archive = [IO.Path]::Combine($OutputDirectory, $archiveName)
if (Test-Path -LiteralPath $archive)
{
	Remove-Item -LiteralPath $archive -Force
}

if ($hostOs -eq 'Windows')
{
	$tar = [IO.Path]::Combine($env:SystemRoot, 'System32', 'tar.exe')
}
else
{
	$tar = 'tar'
}
if ($platform.Archive -eq 'zip')
{
	# A flat zip with Deflate at level 9, the level the release workflow uses.
	& $tar -a -c -f $archive --options zip:compression-level=9 -C $publishDirectory @entries
}
else
{
	# A flat tar.xz at xz's default preset, like upstream's `tar cvJf`.
	& $tar -c -J -f $archive -C $publishDirectory @entries
}
if ($LASTEXITCODE -ne 0)
{
	throw "tar failed with exit code $LASTEXITCODE."
}

$listed = @(& $tar -t -f $archive)
if ($LASTEXITCODE -ne 0 -or $listed.Count -eq 0 -or (Compare-Object -ReferenceObject $entries -DifferenceObject $listed))
{
	throw "The archive contains '$($listed -join ', ')' instead of '$($entries -join ', ')'."
}

$excluded = @(Get-ChildItem -LiteralPath $publishDirectory -Recurse -File | Where-Object { $_.DirectoryName -ne $publishDirectory -or $entries -notcontains $_.Name } | ForEach-Object { $_.FullName.Substring($publishDirectory.Length + 1) })

Write-Host ''
Write-Host "Archive: $archive"
Write-Host "Size:    $(Format-Size (Get-Item -LiteralPath $archive).Length)"
Write-Host "SHA-256: $((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant())"
Write-Host 'Contents:'
foreach ($entry in $listed)
{
	Write-Host ("  {0,-28} {1}" -f $entry, (Format-Size (Get-Item -LiteralPath ([IO.Path]::Combine($publishDirectory, $entry))).Length))
}
if ($excluded.Count -gt 0)
{
	Write-Host "Left out of the archive: $($excluded -join ', ')"
}
