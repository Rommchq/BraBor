param([string]$Dotnet="dotnet", [string]$Compiler="$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$ErrorActionPreference="Stop"
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!(Test-Path -LiteralPath $Compiler)) { $Compiler="${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
    if (!(Test-Path -LiteralPath $Compiler)) { throw "Inno Setup 6 is required." }
    & $Dotnet restore BraBor.sln --locked-mode -p:NuGetAuditMode=all
    if ($LASTEXITCODE) { throw "Restore failed" }
    & $Dotnet test BraBor.sln -c Release --no-restore
    if ($LASTEXITCODE) { throw "Tests failed" }
    $stage=Join-Path $PWD ("out\stage-"+[guid]::NewGuid().ToString("N"))
    & $Dotnet publish src/BraBor.csproj -c Release --no-restore -o $stage
    if ($LASTEXITCODE) { throw "Publish failed" }
    & $Compiler /Q "/DStage=$stage" packaging/BraBor.iss
    if ($LASTEXITCODE) { throw "Installer build failed" }
    Get-FileHash out/BraBor-Setup.exe
} finally {
    Pop-Location
}
