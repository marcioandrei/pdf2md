$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "src\PDF2MD.App\PDF2MD.App.csproj"
$outDir = Join-Path $root "dist"

Write-Host "Executando testes automatizados..." -ForegroundColor Cyan
dotnet test (Join-Path $root "PDF2MD.sln") -c Debug --nologo
if ($LASTEXITCODE -ne 0) { throw "Testes falharam ($LASTEXITCODE)" }

Write-Host "Publicando PDF2MD.exe (single-file, self-contained win-x64)..." -ForegroundColor Cyan
dotnet publish $proj -c Release -r win-x64 --self-contained true -m:1 `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $outDir
if ($LASTEXITCODE -ne 0) { throw "Publish falhou ($LASTEXITCODE)" }

$exe = Join-Path $outDir "PDF2MD.exe"
if (Test-Path $exe) {
    $mb = [Math]::Round((Get-Item $exe).Length / 1MB, 2)
    Write-Host "Concluído: $exe ($mb MB)" -ForegroundColor Green
}
