$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$env:PATH = "$PSScriptRoot\artifacts\release\sdl2-2.32.10;$env:PATH"
dotnet run -c Release --project Game.csproj -- rom.nes --play @args
if ($LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "Game stopped with exit code $LASTEXITCODE."
    Read-Host "Press Enter to close"
}
