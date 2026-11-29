param(
    [string]$HaMeRArchive,
    [string]$Python = 'py',
    [string]$SevenZip = "$env:ProgramFiles/7-Zip/7z.exe"
)

$ErrorActionPreference = 'Stop'
$runtime = Join-Path $PSScriptRoot 'Runtime'
$worker = Join-Path $PSScriptRoot 'Worker'
$scratch = Join-Path $PSScriptRoot '.build'
$hamerModel = Join-Path $runtime 'reHand-HaMeR/data/hamer.ckpt'
$pythonArgs = @()
if ($Python -eq 'py') { $pythonArgs = @('-3.12') }
New-Item -ItemType Directory -Path $runtime,$scratch -Force | Out-Null

if ($HaMeRArchive) {
    $archive = (Resolve-Path -LiteralPath $HaMeRArchive).Path
    & $SevenZip x $archive "-o$runtime" -aoa -bsp0 '-x!reHand-HaMeR\bin\*' `
        '-x!reHand-HaMeR\__pycache__\*' '-x!reHand-HaMeR\StartHaMeR.bat' `
        '-x!reHand-HaMeR\setup_hamer.py' '-x!reHand-HaMeR\README.txt' '-x!reHand-HaMeR\data\test-frame.png'
    if ($LASTEXITCODE -ne 0) { throw "7-Zip завершился с кодом $LASTEXITCODE" }
}
if (-not (Test-Path -LiteralPath $hamerModel -PathType Leaf)) {
    throw 'Укажите локальный полный архив reHand HaMeR через -HaMeRArchive.'
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'HaMeR/hamer_inference.py') `
    -Destination (Join-Path $runtime 'reHand-HaMeR/worker/hamer_inference.py')

& $Python @pythonArgs -m PyInstaller --noconfirm --onedir --console --noupx `
    --name TileVerse.HandTracking --distpath $runtime --workpath $scratch --specpath $scratch `
    --paths $worker --collect-binaries mediapipe --collect-data mediapipe `
    --hidden-import mediapipe.tasks.python.vision.hand_landmarker --hidden-import cv2_enumerate_cameras `
    --exclude-module PySide6 --exclude-module PyQt6 --exclude-module torch --exclude-module onnxruntime `
    --exclude-module tkinter --add-data "$(Join-Path $worker 'assets/hand_landmarker.task'):assets" `
    --add-data "$(Join-Path $worker 'assets/scrcpy'):runtime/scrcpy" `
    --add-data "$(Join-Path $worker 'THIRD_PARTY_NOTICES.md'):." `
    (Join-Path $worker 'tileverse_worker.py')
if ($LASTEXITCODE -ne 0) { throw "PyInstaller завершился с кодом $LASTEXITCODE" }
