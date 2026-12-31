<#
安裝 TrackpadMouse 到 Program Files，並給它 UIAccess 權限，讓手勢在系統管理員視窗也有效。
同時安裝系統服務 TrackpadMouseSecureDesktop，讓觸控板在 UAC 確認畫面和登入畫面也能用。
請用系統管理員 PowerShell 執行。-StageOnly 只建置、簽署到指定資料夾，不安裝。
#>
param([string]$StageOnly)
$ErrorActionPreference = 'Stop'

$target = Join-Path $env:ProgramFiles 'TrackpadMouse'
$service = 'TrackpadMouseSecureDesktop'
$stage = if ($StageOnly) { $StageOnly } else { Join-Path $PSScriptRoot 'TrackpadMouse\bin\Install' }

if (-not $StageOnly) {
    $me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw '請用系統管理員 PowerShell 執行。' }
    if (Get-Process TrackpadMouse -ErrorAction SilentlyContinue) { throw 'TrackpadMouse 正在執行，請先從系統匣選單按「結束」。' }
}

# The WDK's own test certificate, and only if this computer already trusts it for the driver.
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.HasPrivateKey -and $_.Subject -like '*WDKTestCert*' -and $_.NotAfter -gt (Get-Date) -and (Test-Path "Cert:\LocalMachine\Root\$($_.Thumbprint)") } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) { throw '找不到已受信任的 WDKTestCert 憑證。請先完成 README 的驅動安裝步驟。' }

& dotnet publish (Join-Path $PSScriptRoot 'TrackpadMouse') -c Release -o $stage -p:UiAccess=true --nologo
if ($LASTEXITCODE -ne 0) { throw '建置失敗。' }
& dotnet publish (Join-Path $PSScriptRoot 'TrackpadService') -c Release -o (Join-Path $stage 'service') --nologo
if ($LASTEXITCODE -ne 0) { throw '服務建置失敗。' }
$exe = Join-Path $stage 'TrackpadMouse.exe'
if (-not [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($exe)).Contains('uiAccess="true"')) { throw '執行檔沒有 UIAccess 設定。' }

$signature = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert -HashAlgorithm SHA256
if ($signature.Status -ne 'Valid') { throw "簽署失敗：$($signature.StatusMessage)" }
Write-Host "已簽署：$($cert.Subject)"
if ($StageOnly) { return }

if (Get-Service $service -ErrorAction SilentlyContinue) { Stop-Service $service }
for ($i = 0; (Get-Process TrackpadService -ErrorAction SilentlyContinue) -and $i -lt 20; $i++) { Start-Sleep -Milliseconds 500 }

New-Item -ItemType Directory -Force $target | Out-Null
# Setup.exe installs programs with their own .NET. If its files stayed here, this version would look for .NET only among them and not start.
$oldService = Join-Path $target 'service'
if (Test-Path $oldService) { Get-ChildItem $oldService | Where-Object Extension -ne '.log' | Remove-Item -Recurse -Force }
Copy-Item (Join-Path $stage '*') $target -Recurse -Force
$installed = Join-Path $target 'TrackpadMouse.exe'
if ((Get-AuthenticodeSignature $installed).Status -ne 'Valid') { throw '安裝後的簽章無效。' }

# The quotes matter: without them Windows would also try C:\Program.exe.
if (-not (Get-Service $service -ErrorAction SilentlyContinue)) {
    New-Service $service -BinaryPathName "`"$target\service\TrackpadService.exe`"" -DisplayName 'TrackpadMouse secure desktop' -StartupType Automatic `
        -Description 'Lets the Magic Trackpad work on the administrator prompt and the sign-in screen.' | Out-Null
}
Start-Service $service

# Starting at sign-in may still name the copy that Setup.exe installed.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Get-ItemProperty $run).TrackpadMouse -eq "`"$target\app\TrackpadMouse.exe`"") { Set-ItemProperty $run TrackpadMouse "`"$installed`"" }

# Started through Explorer, so it does not inherit this window's administrator rights.
& explorer.exe $installed
Write-Host "已安裝到 $target 並啟動。請看右下角的系統匣。"
