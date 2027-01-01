<#
  製作 Microsoft Store 版的 MSIX 套件。
  用法：pwsh store/build-msix.ps1 -PublishDir out/folder -OutDir out/store [-SelfSign]
  - 不加 -SelfSign：產生未簽章的 .msix，上傳到 Partner Center 後由商店簽章。
  - 加 -SelfSign：另外用自簽憑證簽一份（檔名帶 -test），只用來在本機或測試機安裝試跑。
#>
param(
  [Parameter(Mandatory)] [string] $PublishDir,
  [Parameter(Mandatory)] [string] $OutDir,
  [switch] $SelfSign
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$id = Get-Content (Join-Path $PSScriptRoot 'identity.json') -Raw -Encoding utf8 | ConvertFrom-Json
$v = [version](Select-Xml -Path (Join-Path $root 'DeskWidget.csproj') -XPath '//Version').Node.InnerText
if ($v.Major -lt 1) { throw "商店套件的版本號第一段不能是 0（目前 $v）" }
$version = "$($v.Major).$($v.Minor).$([Math]::Max($v.Build, 0)).0"

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Directory -Filter '10.*' |
  Where-Object { Test-Path (Join-Path $_.FullName 'x64\makeappx.exe') } | Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdk) { throw '找不到 Windows SDK（makeappx.exe）' }
$bin = Join-Path $sdk.FullName 'x64'

New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$layout = Join-Path $OutDir 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
Copy-Item $PublishDir $layout -Recurse
Copy-Item (Join-Path $PSScriptRoot 'Assets') (Join-Path $layout 'Assets') -Recurse
if (-not (Test-Path (Join-Path $layout 'licenses'))) { Copy-Item (Join-Path $root 'licenses') (Join-Path $layout 'licenses') -Recurse }
Copy-Item (Join-Path $root 'PRIVACY.md') $layout

$esc = { param($s) [System.Security.SecurityElement]::Escape($s) }
$manifest = (Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw -Encoding utf8).
  Replace('{IdentityName}', (& $esc $id.identityName)).
  Replace('{Publisher}', (& $esc $id.publisher)).
  Replace('{PublisherDisplayName}', (& $esc $id.publisherDisplayName)).
  Replace('{DisplayName}', (& $esc $id.displayName)).
  Replace('{Description}', (& $esc $id.description)).
  Replace('{Version}', $version)
[System.IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object System.Text.UTF8Encoding $false))

# 資源索引：讓 Windows 依縮放比例與工作列樣式挑選對應的圖示
Push-Location $layout
try {
  & "$bin\makepri.exe" createconfig /cf "$OutDir\priconfig.xml" /dq zh-TW /o | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'makepri createconfig 失敗' }
  & "$bin\makepri.exe" new /pr $layout /cf "$OutDir\priconfig.xml" /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'makepri new 失敗' }
} finally { Pop-Location }

$msix = Join-Path $OutDir "DeskWidget-$($v.Major).$($v.Minor).$($v.Build)-store.msix"
& "$bin\makeappx.exe" pack /d $layout /p $msix /o | Select-Object -Last 3 | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'makeappx 失敗' }
Write-Host "商店套件：$msix（版本 $version，身分 $($id.identityName)，發行者 $($id.publisher)）"

if ($SelfSign) {
  $test = $msix -replace '-store\.msix$', '-store-test.msix'
  Copy-Item $msix $test -Force
  $cert = New-SelfSignedCertificate -Type Custom -Subject $id.publisher -KeyUsage DigitalSignature -FriendlyName 'DeskWidget test' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
  Export-Certificate -Cert $cert -FilePath (Join-Path $OutDir 'DeskWidget-test.cer') | Out-Null
  & "$bin\signtool.exe" sign /fd SHA256 /sha1 $cert.Thumbprint $test | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'signtool 失敗' }
  Write-Host "測試用（自簽）套件：$test"
}
Remove-Item $layout -Recurse -Force
"MSIX=$msix" | Out-File (Join-Path $OutDir 'result.txt') -Encoding utf8
