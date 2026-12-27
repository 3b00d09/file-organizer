# Downloads the picture model (90 MB, Apache 2.0) from Hugging Face and checks it. The app also works without it.
$ErrorActionPreference = 'Stop'
$url = 'https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX/resolve/dedd1e35000301332db9d8d769b3c0f9d5af72ad/onnx/vision_model_quantized.onnx'
$expected = '5f2b401c1a4fc095702a5d45348e17ad46c4f87064085365b43c6e8eaa5c0070'
$folder = Join-Path $PSScriptRoot '..\models'
$target = Join-Path $folder 'siglip2-vision.onnx'
New-Item -ItemType Directory -Force $folder | Out-Null
if (-not (Test-Path $target)) {
    $ProgressPreference = 'SilentlyContinue' # the progress bar makes Windows PowerShell downloads very slow
    Invoke-WebRequest $url -OutFile "$target.part" -UseBasicParsing
    if ((Get-FileHash "$target.part" -Algorithm SHA256).Hash -ne $expected) { Remove-Item "$target.part"; throw 'The download was damaged. Try again.' }
    Move-Item "$target.part" $target
}
if ((Get-FileHash $target -Algorithm SHA256).Hash -ne $expected) { throw "Not the expected model: $target" }
'The picture model is ready.'
