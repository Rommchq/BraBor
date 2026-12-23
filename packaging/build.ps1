param([string]$DesktopRuntime="", [string]$Dotnet="dotnet", [string]$Compiler="$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$ErrorActionPreference="Stop"
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!(Test-Path -LiteralPath $Compiler)) { $Compiler="${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
    if (!(Test-Path -LiteralPath $Compiler)) { throw "Inno Setup 6 is required." }
    & $Dotnet restore Brenido.sln --locked-mode -p:NuGetAuditMode=all
    if ($LASTEXITCODE) { throw "Restore failed" }
    & $Dotnet test Brenido.sln -c Release --no-restore
    if ($LASTEXITCODE) { throw "Tests failed" }
    $stage=Join-Path $PWD ("out\stage-"+[guid]::NewGuid().ToString("N"))
    & $Dotnet publish src/Brenido.csproj -c Release --no-restore -o $stage
    if ($LASTEXITCODE) { throw "Publish failed" }
    $pm=Join-Path $PWD "out/PresentMon-2.6.1-x64.exe"
    if (!(Test-Path -LiteralPath $pm)) {
        Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe" -OutFile $pm
    }
    if ((Get-FileHash $pm).Hash -ne "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A" -or (Get-AuthenticodeSignature $pm).Status -ne "Valid") { throw "Invalid PresentMon" }
    Copy-Item -LiteralPath $pm -Destination (Join-Path $stage "PresentMon.exe")
    & $Compiler /Q "/DStage=$stage" packaging/Brenido.iss
    if ($LASTEXITCODE) { throw "Installer build failed" }
    Get-FileHash out/Brenido-Setup.exe
    if ($DesktopRuntime) {
        $runtime=(Resolve-Path -LiteralPath $DesktopRuntime).Path
        if ((Get-FileHash $runtime).Hash -ne "CB64D47D25E65B95D9A33ACACABC8742BF432DB2CC687E0642765566FC3A3FD3" -or
            (Get-AuthenticodeSignature $runtime).Status -ne "Valid") { throw "Invalid .NET Desktop Runtime" }
        & $Compiler /Q "/DStage=$stage" "/DDesktopRuntime=$runtime" packaging/Brenido.iss
        if ($LASTEXITCODE) { throw "Offline build failed" }
        Get-FileHash out/Brenido-Offline.exe
    }
} finally {
    Pop-Location
}
