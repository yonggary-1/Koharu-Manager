# Koharu Manager 배포 묶음 만들기.
#   .\publish.ps1                       → out\Koharu-Manager-win-x64.zip
#   .\publish.ps1 -KoharuDir <폴더>     → 묶음을 만든 뒤 koharu.exe가 있는 폴더에 설치한다
# 설치할 때 Koharu-Manager.data(설정과 작업)와 이미 있는 settings.json은 건드리지 않는다.
param([string]$KoharuDir = "")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out = Join-Path $root "out"
$build = Join-Path $out "build"
$pack = Join-Path $out "pack"
foreach ($d in $build, $pack) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } }

dotnet publish (Join-Path $root "KoharuManager.App\KoharuManager.App.csproj") -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -nologo -v q -o $build
if ($LASTEXITCODE -ne 0) { throw "빌드 실패" }

$app = Join-Path $pack "Koharu-Manager"
$models = Join-Path $pack "Koharu-Manager-models"
New-Item -ItemType Directory -Force $app, $models | Out-Null
Copy-Item (Join-Path $build "Koharu-Manager.exe") $pack
Copy-Item (Join-Path $root "KoharuManager.App\ui") (Join-Path $app "ui") -Recurse
Copy-Item (Join-Path $root "KoharuManager.App\settings.json") $app
foreach ($n in "LICENSE", "THIRD_PARTY_NOTICES.md") { Copy-Item (Join-Path $root $n) $app }
# 모델 실행 라이브러리(onnxruntime)는 실행 파일 안에 넣지 않고 모델 폴더에 둔다
foreach ($n in "onnxruntime.dll", "onnxruntime_providers_shared.dll") { Copy-Item (Join-Path $build $n) $models }
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE ".nuget\packages" }
Copy-Item (Join-Path $nuget "microsoft.ml.onnxruntime\1.32.0\ThirdPartyNotices.txt") (Join-Path $models "onnxruntime-ThirdPartyNotices.txt")

$zip = Join-Path $out "Koharu-Manager-win-x64.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path (Join-Path $pack "*") -DestinationPath $zip
"묶음: $zip"

if ($KoharuDir) {
  if (-not (Test-Path (Join-Path $KoharuDir "koharu.exe"))) { throw "koharu.exe가 없는 폴더: $KoharuDir" }
  if (Get-Process "Koharu-Manager" -ErrorAction SilentlyContinue) { throw "Koharu Manager가 켜져 있음: 끄고 다시" }
  $dst = Join-Path $KoharuDir "Koharu-Manager"
  New-Item -ItemType Directory -Force $dst, (Join-Path $KoharuDir "Koharu-Manager-models") | Out-Null
  Copy-Item (Join-Path $pack "Koharu-Manager.exe") $KoharuDir -Force
  $ui = Join-Path $dst "ui"; if (Test-Path $ui) { Remove-Item -Recurse -Force $ui }
  Copy-Item (Join-Path $app "ui") $ui -Recurse
  foreach ($n in "LICENSE", "THIRD_PARTY_NOTICES.md") { Copy-Item (Join-Path $app $n) $dst -Force }
  if (-not (Test-Path (Join-Path $dst "settings.json"))) { Copy-Item (Join-Path $app "settings.json") $dst }
  Copy-Item (Join-Path $models "*") (Join-Path $KoharuDir "Koharu-Manager-models") -Force
  "설치: $KoharuDir\Koharu-Manager.exe"
}
