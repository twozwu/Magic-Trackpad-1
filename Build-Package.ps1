<#
製作給別人用的安裝包：dist\MagicTrackpad1-Setup.zip。不需要系統管理員，也不會改變這台電腦的設定。
包裡的檔案都沒有簽章，由 Setup.exe 在對方的電腦上用當場產生的憑證簽署。
#>
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$package = Join-Path $dist 'MagicTrackpad1-Setup'
$zip = "$package.zip"
$work = Join-Path $dist 'build'
foreach ($old in $package, $work, $zip) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Force "$package\files\driver", $work | Out-Null

function Invoke-Tool([string]$Tool, [string[]]$Arguments) {
    & $Tool @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "失敗：$Tool $Arguments" }
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
# The 64-bit one: this WDK has no x86 InfVerif.dll, which the 32-bit MSBuild would load.
$msbuild = & $vswhere -latest -products * -find 'MSBuild\Current\Bin\amd64\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw '找不到 MSBuild。' }
Invoke-Tool $msbuild @("$root\TrackpadFilter\TrackpadPad.vcxproj", '/t:Rebuild', '/p:Configuration=Release', '/p:Platform=x64', '/p:SignMode=Off',
    "/p:OutDir=$work\driver\", "/p:IntDir=$work\driver-obj\", '/nologo', '/v:minimal')
foreach ($name in 'TrackpadPad.sys', 'TrackpadPad.inf', 'TrackpadBase.inf', 'TrackpadPad.cat') {
    $file = Get-ChildItem "$work\driver" -Recurse -Filter $name | Sort-Object { $_.FullName.Length } -Descending | Select-Object -First 1
    if (-not $file) { throw "驅動建置結果缺少 $name。" }
    Copy-Item $file.FullName "$package\files\driver\$name"
}

$common = '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '--nologo', '-p:DebugType=none', "-p:PathMap=$root=/src"
Invoke-Tool dotnet (@('publish', "$root\TrackpadMouse", '-o', "$package\files\app", '-p:UiAccess=true', "-p:BaseOutputPath=$work\app-bin\") + $common)
Invoke-Tool dotnet (@('publish', "$root\TrackpadService", '-o', "$package\files\service", "-p:BaseOutputPath=$work\service-bin\") + $common)
Invoke-Tool dotnet (@('publish', "$root\Setup", '-o', $package, '-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true', "-p:BaseOutputPath=$work\setup-bin\") + $common)
Copy-Item "$root\Setup\sign.ps1" "$package\files"
Copy-Item "$root\Setup\說明.txt" $package
Copy-Item "$root\Setup\README.txt" $package
New-Item -ItemType Directory "$package\Languages" | Out-Null
Copy-Item "$root\Languages\en.json" "$package\Languages\en.json.sample"   # for adding a language
$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$dotnet\LICENSE.txt" "$package\files\dotnet-license.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$package\files\dotnet-notices.txt"

# Nothing of the builder may leave this computer: no signature, no certificate, no personal paths.
$all = Get-ChildItem $package -Recurse -File
if ($all | Where-Object Extension -in '.pdb', '.cer', '.pfx') { throw '安裝包裡有不該分享的檔案。' }
foreach ($file in "$package\Setup.exe", "$package\files\app\TrackpadMouse.exe", "$package\files\service\TrackpadService.exe", "$package\files\driver\TrackpadPad.sys", "$package\files\driver\TrackpadPad.cat") {
    if ((Get-AuthenticodeSignature $file).SignerCertificate) { throw "$file 已有簽章。" }
}
$latin = [Text.Encoding]::GetEncoding(28591)
foreach ($file in $all) {
    $bytes = $latin.GetString([IO.File]::ReadAllBytes($file.FullName))
    foreach ($secret in $env:USERPROFILE, $env:USERPROFILE.Replace('\', '/'), 'WDKTestCert') {
        foreach ($form in $secret, $latin.GetString([Text.Encoding]::Unicode.GetBytes($secret))) {
            if ($bytes.IndexOf($form, [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "$($file.FullName) 含有個人資料：$secret" }
        }
    }
}

Compress-Archive $package $zip
Remove-Item $work -Recurse -Force
Write-Host "完成：$zip（$([math]::Round((Get-Item $zip).Length / 1MB)) MB）"
Write-Host "SHA256：$((Get-FileHash $zip).Hash)"
