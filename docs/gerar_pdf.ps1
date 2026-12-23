# Gera docs/Manual_PDF2MD.pdf a partir de docs/MANUAL.md com Pandoc + Microsoft Edge headless
$ErrorActionPreference = "Stop"

$docsDir = $PSScriptRoot
$mdFile = Join-Path $docsDir "MANUAL.md"
$cssFile = Join-Path $docsDir "pdf\estilo.css"
$capaFile = Join-Path $docsDir "pdf\capa.html"
$tempHtml = Join-Path $env:TEMP "Manual_PDF2MD_build.html"
$pdfOut = Join-Path $docsDir "Manual_PDF2MD.pdf"

$edgeCandidates = @(
    "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    "C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    "C:\Program Files\Google\Chrome\Application\chrome.exe"
)
$browser = $edgeCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $browser) {
    throw "Microsoft Edge ou Google Chrome nao encontrado para impressao em PDF."
}

Write-Host "1/2 Convertendo MANUAL.md em HTML com Pandoc..." -ForegroundColor Cyan
Push-Location $docsDir
try {
    pandoc $mdFile `
        --from=gfm+implicit_figures `
        --to=html5 `
        --standalone `
        --embed-resources `
        --css=$cssFile `
        --include-before-body=$capaFile `
        --metadata title="PDF2MD v2.0 - Manual de Uso" `
        --output=$tempHtml
}
finally {
    Pop-Location
}

Write-Host "2/2 Gerando PDF com $browser..." -ForegroundColor Cyan
$fileUri = ([System.Uri]$tempHtml).AbsoluteUri
& $browser --headless=new --disable-gpu --no-sandbox --no-pdf-header-footer "--print-to-pdf=$pdfOut" $fileUri | Out-Null

if (Test-Path $pdfOut) {
    $kb = [Math]::Round((Get-Item $pdfOut).Length / 1KB, 1)
    Write-Host "Manual gerado com sucesso: $pdfOut ($kb KB)" -ForegroundColor Green
}
else {
    throw "Falha ao gerar $pdfOut"
}
