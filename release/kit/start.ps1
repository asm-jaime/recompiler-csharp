$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    $env:PSModulePath = [Environment]::GetEnvironmentVariable('PSModulePath', 'Machine')
}
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem
Set-Location -LiteralPath $PSScriptRoot
$tools = Join-Path $PSScriptRoot 'tools'

function Update-SessionPath {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'User') + ';' +
        [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + $env:Path
}

function Get-Download($url, $file) {
    (New-Object System.Net.WebClient).DownloadFile($url, $file)
}

function Find-Python {
    foreach ($candidate in @('py -3', 'python')) {
        $parts = $candidate -split ' '
        $command = Get-Command $parts[0] -ErrorAction SilentlyContinue
        if ($null -eq $command) {
            continue
        }
        $extra = @()
        if ($parts.Count -gt 1) {
            $extra = @($parts[1..($parts.Count - 1)])
        }
        & $command.Source @extra -c 'import sys; sys.exit(sys.version_info < (3, 9))' 2>$null
        if ($LASTEXITCODE -eq 0) {
            return ,(@($command.Source) + $extra)
        }
    }
    return $null
}

function Test-Sdk {
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $command) {
        return $false
    }
    $sdks = @(& $command.Source --list-sdks 2>$null)
    return @($sdks -match '^10\.').Count -gt 0
}

$python = Find-Python
if ($null -eq $python) {
    Write-Host 'Installing Python 3.12 for your user. This happens once.'
    $installer = Join-Path $env:TEMP 'python-3.12.8-amd64.exe'
    Get-Download 'https://www.python.org/ftp/python/3.12.8/python-3.12.8-amd64.exe' $installer
    Start-Process -FilePath $installer -Wait -ArgumentList @('/quiet', 'InstallAllUsers=0', 'PrependPath=1',
        'Include_test=0', 'Include_launcher=1', 'InstallLauncherAllUsers=0')
    Remove-Item $installer
    Update-SessionPath
    $python = Find-Python
    if ($null -eq $python) {
        throw 'Python did not install. Install Python 3.9 or later from python.org, then run start.ps1 again.'
    }
}

$dotnetFolder = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
if (-not (Test-Sdk) -and (Test-Path (Join-Path $dotnetFolder 'dotnet.exe'))) {
    $env:Path = "$dotnetFolder;$env:Path"
    $env:DOTNET_ROOT = $dotnetFolder
}
if (-not (Test-Sdk)) {
    Write-Host "Installing the .NET 10 SDK into $dotnetFolder. This happens once."
    $installer = Join-Path $env:TEMP 'dotnet-install.ps1'
    Get-Download 'https://dot.net/v1/dotnet-install.ps1' $installer
    & $installer -Channel 10.0 -InstallDir $dotnetFolder | Out-Null
    Remove-Item $installer
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    if (($userPath -split ';') -notcontains $dotnetFolder) {
        [Environment]::SetEnvironmentVariable('Path', "$dotnetFolder;$userPath", 'User')
    }
    $env:Path = "$dotnetFolder;$env:Path"
    $env:DOTNET_ROOT = $dotnetFolder
}

$sdl = Join-Path $tools 'SDL2.dll'
if (-not (Test-Path $sdl)) {
    Write-Host 'Downloading SDL2 for the game window. This happens once.'
    $archive = Join-Path $env:TEMP 'SDL2-win32-x64.zip'
    $folder = Join-Path $env:TEMP 'SDL2-win32-x64'
    Get-Download 'https://github.com/libsdl-org/SDL/releases/download/release-2.32.10/SDL2-2.32.10-win32-x64.zip' $archive
    if (Test-Path $folder) {
        Remove-Item $folder -Recurse -Force
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $folder)
    Copy-Item (Join-Path $folder 'SDL2.dll') $sdl
    Remove-Item $archive
    Remove-Item $folder -Recurse
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NES_KIT_START = 'powershell -ExecutionPolicy Bypass -File start.ps1'
$extra = @()
if ($python.Count -gt 1) {
    $extra = @($python[1..($python.Count - 1)])
}
& $python[0] @extra (Join-Path $tools 'kit.py') @args
exit $LASTEXITCODE
