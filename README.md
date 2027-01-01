# ReTrack – Driver for Magic Trackpad

讓第一代 Apple Magic Trackpad（藍牙，`05AC:030E`）在 Windows 11 x64 上支援多指手勢。

![Trackpad menu screenshot](README-assets/Screenshot-2027-01-01-18-10-36.png)

| 手勢 | 效果 |
|---|---|
| 單指滑動 / 輕觸 / 按壓 | 移動游標 / 左鍵 / 左鍵，按住滑動可拖曳 |
| 單指輕觸後，再碰一下並按住 | 按住左鍵，可拖曳；手指離開就放開 |
| 雙指上下滑 / 輕觸 / 按壓 | 捲動，放開後有慣性，碰一下就停 / 右鍵 / 右鍵 |
| 雙指左右滑 | 水平捲動（可改） |
| 三指輕觸 | 中鍵（可改） |
| 三指右滑、左滑 | 上一頁、下一頁（可改） |
| 三指上、下滑 | 工作檢視、顯示桌面（可改） |
| 四指輕觸 | 通知中心（可改） |
| 四指左滑、右滑 | 下一個桌面、上一個桌面（可改） |
| 四指上、下滑 | 工作檢視、顯示桌面（可改） |

三指和四指的輕觸和四個滑動方向，都能從系統匣選單各自指定動作：滑鼠中鍵、Windows 搜尋、控制中心、通知中心、播放／暫停媒體、上一頁、下一頁、切換到上一個應用程式、工作檢視、顯示桌面、隱藏其他視窗、上一個／下一個桌面、建立／移除桌面、視窗貼齊左邊／右邊、最大化視窗。選「自訂按鍵…」可以指定任何按鍵組合，例如 `Ctrl+Shift+T`；Windows 不讓程式送出 `Ctrl+Alt+Delete` 和 `Win+L`。勾選「四指移動視窗」後，四指滑動改為移動游標所在的視窗，四個方向的動作就不作用。貼齊、最大化和隱藏其他視窗，都以使用中的視窗為準，不是游標下的視窗。Windows 搜尋需要啟用 Windows Search 服務。

除了基本的移動、按壓和上下捲動，其他手勢都能從系統匣選單調整或關閉。

在圖示上停留或按右鍵，可以看到觸控板的剩餘電量，每 10 分鐘更新一次。

## 語言

系統匣程式和 `Setup.exe` 內建英文、繁體中文、簡體中文、日文、韓文、德文、法文和西班牙文，預設跟隨 Windows 的顯示語言，沒有對應的語言時用英文。在系統匣選單的「語言」可以改選，立即生效。

新增語言：

1. 選「語言」>「開啟語言檔資料夾…」。它會開啟 `%APPDATA%\TrackpadMouse\Languages`，並放入最新的英文範本 `en.json.sample`。
2. 複製範本，改名為語言代碼加 `.json`，例如 `it.json` 或 `pt-BR.json`，用 UTF-8 儲存。
3. 把 `language.name` 改成選單要顯示的名稱，再翻譯冒號右邊的文字。`{0}` 這類記號要保留，`\n` 是換行。
4. 重新開啟選單，就能選到新語言。之後修改檔案時，再選一次就會重新讀取。

沒翻譯的文字會顯示英文；格式錯誤的檔案會列在選單裡，並指出行號。檔名和內建語言相同時（例如 `en.json`），會取代檔案裡有寫的文字。

`Setup.exe` 選 5 可以改語言，也可以加上 `--language en`。它只讀取它旁邊的 `Languages` 資料夾，安裝時會一併複製給系統匣程式。要把語言內建到程式裡，把檔案放進專案的 `Languages` 再建置即可。`DescriptorPatch` 和 `TrackpadProbe` 是開發工具，只有中文。

## 更新

系統匣程式每週到 GitHub 檢查一次新版本。有新版本時會顯示通知，選單最上面也會出現「下載 … 版」，按下後開啟下載頁面。下載並解壓縮後，執行 `Setup.exe` 選 1 就會更新，設定和自己加的語言會保留；安裝失敗時會還原成原本的版本。在選單的「更新」可以立即檢查，或關閉自動檢查。檢查時不會送出個人資料。

v0.1.0 沒有檢查功能，要自行下載新版。

## 運作原理

觸控板收到 `D7 01` 後會改送多指報告 `0x28` 和 `0xF7`，但 Windows 有兩個障礙：

1. **報告沒有宣告**：觸控板的 HID 描述沒有列出這些報告，Windows 會丟掉。`DescriptorPatch` 在 Windows 的藍牙快取裡補上宣告。它也把電量報告 `0x47` 從滑鼠裝置移到多指裝置，因為 Windows 不讓程式讀取滑鼠裝置。
2. **報告長度不固定**：長度隨手指數改變，比宣告短的報告也會被丟掉。`TrackpadFilter` 在 `HidBth` 下層把報告補零到 11 指的長度。

`TrackpadFilter` 有兩個 INF：`TrackpadPad.inf` 加上過濾驅動；`TrackpadBase.inf` 指定這個觸控板使用微軟的 `HidBth`，讓 Windows 優先選它，而不是其他廠商的驅動。相符程度相同時，Windows 選日期最新的。

`TrackpadMouse` 再讀取報告、判斷手勢，並模擬滑鼠和鍵盤輸入。

| 資料夾 | 內容 |
|---|---|
| `DescriptorPatch` | 修改、還原藍牙快取裡的 HID 描述 |
| `TrackpadFilter` | KMDF 核心過濾驅動和補零測試 |
| `TrackpadMouse` | 系統匣程式和手勢判斷 |
| `TrackpadProbe` | 診斷工具，也包含共用的解析器 |
| `Languages` | 內建的語言檔和讀取語言的程式 |
| `Setup` | 安裝和移除程式 |
| `ParserTests` | 所有 C# 測試，包含真實擷取的資料 |

`Pad.h` 的長度必須和 `HidDescriptor.cs` 宣告的一致，測試會檢查。座標的 Y 往使用者的方向增加。

## 建置需求

- .NET SDK 和 .NET 8 桌面執行階段
- Visual Studio 2026：「使用 C++ 的桌面開發」、Spectre 緩解程式庫、Windows Driver Kit 元件
- Windows SDK 和 WDK，**兩者的組建編號必須相同**，目前用 28000：
  ```
  winget install Microsoft.WindowsSDK.10.0.28000
  winget install Microsoft.WindowsWDK.10.0.28000
  ```

換用其他版本時，要修改 `TrackpadPad.vcxproj` 的 `WindowsTargetPlatformVersion`。

## 測試

```
dotnet run --project ParserTests
```
結束代碼 0 表示全部通過。`TrackpadFilter/PadTests.c` 可用任何 C 編譯器單獨編譯執行。

## 安裝

> ⭐⭐⭐**注意**：==這會載入自行簽署的核心驅動，並開啟測試模式、信任測試憑證，三者都會降低系統安全性==，部分反作弊程式也會拒絕執行。請先建立還原點並接好另一支滑鼠；有用 BitLocker 的話，先備份修復金鑰。必須關閉安全開機。

都要用**系統管理員 PowerShell**，並先切換到專案資料夾。

1. 觸控板先完成藍牙配對，再修改描述並開啟測試模式，然後**重新開機**：
   ```
   dotnet run --project DescriptorPatch -- apply 11
   bcdedit /set testsigning on
   ```
2. 用 Visual Studio 以 `Release`、`x64` 建置 `TrackpadFilter\TrackpadPad.vcxproj`。
3. 信任憑證並安裝驅動：
   ```
   cd TrackpadFilter\x64\Release
   certutil -addstore Root TrackpadPad.cer
   certutil -addstore TrustedPublisher TrackpadPad.cer
   pnputil /add-driver TrackpadPad\TrackpadBase.inf /install
   pnputil /add-driver TrackpadPad\TrackpadPad.inf /install
   ```
4. 把觸控板關機再開，並[確認驅動堆疊](#確認驅動堆疊)。
5. 安裝系統匣程式：
   ```
   powershell -ExecutionPolicy Bypass -File .\Install-TrackpadMouse.ps1
   ```
   在圖示上按右鍵可以調整設定，也可以開啟「登入時自動啟動」。更新時先「結束」程式，再執行同一個指令。

   腳本會用驅動的測試憑證簽署程式，裝到 `C:\Program Files\TrackpadMouse`，並給它 **UIAccess** 權限。Windows 只允許這樣的程式控制系統管理員視窗；程式本身仍以一般使用者的身分啟動。

### 安全桌面的系統服務

UAC 確認畫面和登入畫面在 Windows 的「安全桌面」上，一般程式不能在那裡控制游標。安裝腳本會加入系統服務 `TrackpadMouseSecureDesktop`，它以 SYSTEM 身分在目前的工作階段啟動一個助手。助手只在安全桌面出現時動作，只送出移動、左右鍵和捲動，速度和方向用預設值。它不接受其他程式的指令，也不讀取使用者的設定檔。

## 製作安裝包

```
powershell -ExecutionPolicy Bypass -File .\Build-Package.ps1
```
會產生 `dist\MagicTrackpad1-Setup.zip`，內含 `Setup.exe`（安裝、移除、檢查、刪除其他廠商的驅動）和 .NET，對方不用另外安裝任何東西。包裡沒有你的簽章或憑證：`Setup.exe` 會在對方的電腦上產生專用憑證，簽署後刪除私鑰。對方仍須關閉安全開機，`Setup.exe` 會開啟測試模式。

### 發佈新版本

1. 修改 `Directory.Build.props` 的 `Version`。驅動有修改時，把兩個 INF 的 `DriverRevision` 都加 1，否則 `Setup.exe` 會沿用舊驅動；測試會提醒。
2. 執行測試，再執行 `Build-Package.ps1`。
3. 在 GitHub 發佈並上傳 `dist\MagicTrackpad1-Setup.zip`。標籤必須是 `v` 加版本號，例如 `v0.1.1`，而且**不能標為 Pre-release**，否則程式找不到。

## 疑難排解

先執行檢查，它會指出常見的原因：
```
dotnet run --project TrackpadMouse -- --check
```

### 確認驅動堆疊

```
Get-PnpDevice -PresentOnly | ? InstanceId -match '^BTHENUM\\\{00001124.*030e' | % { (Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_Stack).Data }
```
應該剛好是 `\Driver\HidBth`、`\Driver\TrackpadPad`、`\Driver\BthEnum`。

### 被其他廠商的驅動搶走

堆疊裡出現 `applewtp`（Apple Boot Camp）、`MagicTrackpad`（MagicUtilities）或其他名稱時，用 `Setup.exe` 選 4，或在系統管理員 PowerShell 執行：
```
dotnet run --project Setup -- drivers
```
它會列出指定這個觸控板的其他驅動，逐一詢問，備份到 `C:\ProgramData\TrackpadProbe\driver-backup` 後才刪除。完成後把觸控板關機再開機。

廠商的程式更新或重新安裝時，可能會再裝回驅動。如果它的日期比 `TrackpadBase.inf` 新，就會再次搶走，重做一次即可。

### 其他狀況

| 狀況 | 處理方式 |
|---|---|
| 重新配對後失效 | 重做 `apply 11`，再重新開機 |
| 輸入長度不是 208 | 重做 `apply 11`，再重新開機 |
| 少了 `TrackpadPad` | 確認測試模式還開著，再重做安裝步驟 3、4 |
| 程式結束後觸控板沒反應 | 正常，它還在多指模式；關機再開即可 |
| 系統管理員視窗在最前面時游標失效 | 程式沒有 UIAccess 權限；用 `Install-TrackpadMouse.ps1` 安裝，不要直接執行建置出來的檔案 |
| UAC 確認畫面或登入畫面沒反應 | 看 `C:\Program Files\TrackpadMouse\service` 裡的 `service.log` 和 `helper.log`。服務沒有執行時，觸控板在那裡會變成一般滑鼠：可以移動和按壓，沒有輕觸和捲動 |
| 開機時藍畫面 | 關掉觸控板再開機；不行就進安全模式執行下面的移除步驟 |
| 建置時找不到 `ntddk.h` | WDK 沒裝，或版本和 `WindowsTargetPlatformVersion` 不同 |
| 建置時無法載入 `x86\InfVerif.dll` | 用到 32 位元的 MSBuild；改用 `MSBuild\Current\Bin\amd64\MSBuild.exe` |

看 HID 裝置和原始報告，用 `dotnet run --project TrackpadProbe`；只看手勢、不控制滑鼠，用 `dotnet run --project TrackpadMouse -- --dry-run`。

## 移除

1. 從系統匣選單取消「登入時自動啟動」，按「結束」。
2. 用 `pnputil /enum-drivers` 找出原始名稱是 `trackpadpad.inf` 和 `trackpadbase.inf` 的兩個 `oemXX.inf`，然後在系統管理員 PowerShell 執行：
   ```
   sc.exe stop TrackpadMouseSecureDesktop
   sc.exe delete TrackpadMouseSecureDesktop
   pnputil /delete-driver oemXX.inf /uninstall   # 兩個都要
   dotnet run --project DescriptorPatch -- restore
   $t = (Get-PfxCertificate TrackpadFilter\x64\Release\TrackpadPad.cer).Thumbprint
   certutil -delstore Root $t
   certutil -delstore TrustedPublisher $t
   bcdedit /set testsigning off
   ```
3. 刪除 `C:\Program Files\TrackpadMouse` 和 `%APPDATA%\TrackpadMouse`，再重新開機。

描述的備份在 `C:\ProgramData\TrackpadProbe\descriptor-backup.txt`。`restore` 失敗時，移除觸控板再重新配對也能復原。

**重新建置驅動可能會產生新的測試憑證**，移除時要刪的是安裝當時的那一張。

## 已知問題

- 驅動應該每 5 秒把統計數字寫到 `HKLM\SYSTEM\CurrentControlSet\Services\TrackpadPad\Parameters`，但實際上沒有寫入，原因未確認。不影響觸控。
- 每個 HID 報告最多 11 指，超過會被截掉。

## 圖示

觸控板圖示來自 [Icons8](https://icons8.com)，檔案在 `TrackpadMouse/Icons`。未連線時圖示會變淡。

## 授權

程式碼採用 [MIT 授權](LICENSE)。`TrackpadMouse/Icons` 裡的圖示來自 Icons8，不在此授權範圍內，使用時請遵守 Icons8 的條款。
