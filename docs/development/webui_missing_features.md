# WebAPI / WebUI 移除 WPF UI 缺口清單

本文件整理目前 DIY FFB Pedal SimHub 外掛中，若要**完全移除 WPF UI（`DIYFFBPedalControlUI`、`UICallback`、`UIFunction`、`UIElement`）**並改為純 WebAPI / WebUI 運作時，仍需處理的**底層架構耦合**與**尚未實作的功能缺口**。

---

## 已完成項目

- [x] **踏板硬體機械與安全設定**（對應 `GeneralSetting_PedalSetting.xaml`）
  - 已加入 `GET/POST /api/config` 的 `hardware` 欄位與 WebUI Config Editor → Settings 分頁，並與 `HardwareLocked` / `HardwareGuard` 整合：
    - `loadcell_rating`（Load cell capacity, 2–510 kg）
    - `spindlePitch_mmPerRev_u8`（導程 1–10 mm/rev）
    - `invertLoadcellReading_u8`（反轉荷重元訊號）
    - `invertMotorDirection_u8`（反轉伺服方向）
    - `enableBrakeResistor_u8` / `brakeResistorResistance_Ohm_u8`（回生煞車電阻模式與阻值）
    - `stepLossFunctionFlags_u8`（失步恢復、終點防撞保護）
    - `wakeOnPluginOnly_u8`（等待 SimHub 連線後才回原點）

---

## 一、底層架構耦合（移除 WPF UI 前的必要重構）

目前部分核心通訊與背景服務仍綁定在 `DIYFFBPedalControlUI` 與 `UICallback/`，若直接移除 WPF UI 會導致硬體通訊失效或拋出例外。

### 1. 硬體通訊與背景計時器抽離
- [ ] **自動連線計時器（`connect_timer`）**：從 `DIYFFBPedalControlUI.xaml.cs` / `UICallback/AutoConnectTimer.cs` 抽離至 `PluginCallback/` 背景服務（改用 `System.Threading.Timer` 或背景 `Task`，移除 `System.Windows.Forms.Timer` 依賴）。
- [ ] **踏板 Serial 讀取迴圈（`pedal_serial_read_timer`）**：從 `UICallback/SerialTImer.cs` 抽離至純背景 Service。
- [ ] **Bridge Serial 讀取迴圈（`ESP_host_serial_timer`）**：從 `UICallback/BridgeSerialTimer.cs` 抽離至純背景 Service。
- [ ] **Bridge HID 接收訂閱**：`Plugin.BridgeHidService.OnDataReceived += HidRecieveCallback;` 目前僅在 `DIYFFBPedalControlUI` 建構子註冊，需改至 `DIY_FFB_Pedal.Init()` 並將 `UICallback/HidRecieveCallback.cs` 去 UI 化。

### 2. vJoy 生命週期與軸值寫入
- [ ] **vJoy Acquire / Relinquish**：將 `AcquireVJD()` / `RelinquishVJD()` 從 `UIFunction/SettingSection_System.xaml.cs` 與 `DIYFFBPedal.cs` (`wpfHandle.PedalSettingsSection._joystick`) 抽離至獨立服務，讓 `POST /api/system/settings` 切換 `vjoyOutput` / `vjoyOrder` 時能即時生效。
- [ ] **vJoy 軸值更新**：確保抽離 `SerialTImer` 與 `BridgeSerialTimer` 後仍持續寫入 vJoy 軸值。

### 3. `wpfHandle` 空參考防護與共用類別搬移
- [ ] **SimHub Actions 空參考修正**：`DIYFFBPedal.cs` 中 `ApplyProfile`、6 組 Profile Shortcut Actions 與 `Log Pedal State` 直接呼叫 `wpfHandle`（未檢查 `null`），需改為條件呼叫或移除 UI 依賴。
- [ ] **I/O 錯誤處理去 UI 化**：`PluginCallback/PedalIoCallback.cs` 發生錯誤時直接存取 `wpfHandle.TextBox2.Text`，需改為寫入 Log 或狀態緩衝區。
- [ ] **搬移 `ServoLedIndicator`**：`PluginCallback/EffectPipelineEngine.cs` 與 `PluginCallback/WebApiServer.cs` 直接引用 `UIFunction.ServoLedIndicator`，需搬移至 `PluginCallback/` 或 `VariablesStruct/`。

### 4. 現有 WebAPI 端點解除 `wpfHandle` 依賴
- [ ] `POST /api/pedal/connect`：抽離 `ConnectPedalSerial` / `DisconnectPedalSerial`（目前無 `wpfHandle` 會回傳 `409 Conflict`）。
- [ ] `POST /api/bridge/connect`：抽離 `ConnectBridgeSerial` / `DisconnectBridgeSerial`（目前無 `wpfHandle` 會回傳 `409 Conflict`）。
- [ ] `GET /api/bridge/log` & `POST /api/bridge/log/clear`：將 Bridge Serial Log 改為存放在背景 Ring Buffer（如 `CalculationVariables`），不再讀取 `wpf.TextBox_serialMonitor_bridge`。
- [ ] `GET /api/wireless/telemetry`：將 ESP-NOW Delay / Rate / Jitter 統計從 `DIYFFBPedalControlUI.UpdateRudderLatency` 移至背景服務（且不應受限於 `Tab_Rudder.IsSelected`）。
- [ ] `GET /api/wireless/spectrum` & `POST /api/wireless/scan`：將 Wi-Fi 頻譜快照與掃描指令（`SendWifiChannelCommand`）抽離至背景服務。
- [ ] `POST /api/rudder/toggle` & `POST /api/rudder`：將 `RudderActions()`（2/3 踏板偵測、下發 Rudder Config、關閉時還原原踏板設定）與 `RudderParameterLiveUpdate()` 抽離至背景服務。
- [ ] `GetThemeAccentHex()`：移除對 `System.Windows.Application.Current` 的依賴或提供純設定值 fallback。

---

## 二、WebAPI / WebUI 尚未實作的功能缺口

### 1. 踏板動態與 ABS 進階參數
- [ ] **Soft Endstop 動態設定**（對應 `UIFunction/GeneralSetting_Dynamics.xaml`）
  - `endstopTravelRange_mm_u8`（Soft endstop travel, 0–10 mm）
  - `endstopStiffness_kg_mm_u8`（Soft endstop stiffness, 10–200 kg/mm）
- [ ] **ABS 測試與力道門檻模擬**（對應 `UIFunction/EffectsTab_ABS.xaml`）
  - `Test ABS/TC` 即時震動測試開關
  - `Simulate_ABS_trigger`（ABS above force threshold）與 `Simulate_ABS_value`（門檻值）

### 2. 伺服馬達 Modbus 暫存器管理
（對應 `UIFunction/ServoRegisterWindow.xaml.cs`、`UICallback/ServoCallbacks.cs`）
- [ ] 讀取 / 批次讀取伺服 Modbus 暫存器
- [ ] 單筆 / 批次寫入伺服 Modbus 暫存器
- [ ] 套用推薦參數組（Smooth / Standard 等）
- [ ] 寫入伺服 Flash（`FlashToServo`）
- [ ] 清除伺服警報（`ClearServoAlarms`）
- [ ] 恢復伺服原廠設定（`ResetToFactory`）
- [ ] 伺服參數匯入 / 匯出

### 3. Live Telemetry Plotter（Extended State 即時示波器）
（對應 `UIFunction/LivePlot_ExtendedState.xaml`）
- [ ] 透過 WebSocket 或專屬端點推播 Extended State 訊號（伺服電流、速度、目標位置、濾波前後力道、母線電壓、回生功率等）
- [ ] 前端示波器介面（訊號選擇、縮放/平移、Latency Check / Power 預設模式與觸發標記）
- [ ] 匯出顯示區間的 Pedal State Log（`.txt` + 設定 `.json`）

### 4. Config 檔案進階管理
（對應 `UIFunction/Listbox_PedalConfig.xaml`、`UICallback/btnCallbacks.cs`）
- [ ] 刪除 Config 檔案（Delete）
- [ ] 重新命名 Config 檔案（Rename）
- [ ] 從踏板讀取目前設定（Read Config from Pedal）
- [ ] 重設為預設設定（Reset to Default）
- [ ] 匯入 / 匯出單一 Config JSON 檔案
- [ ] Rudder Config 匯入 / 匯出
- [ ] 舊版 Config 批次升級工具（對應 `ConfigUpdateWIndow.xaml`）

### 5. Bridge 進階功能與韌體更新缺口
（對應 `UICallback/btnCallbacks.cs`、`UIFunction/SettingSection_System.xaml`）
- [ ] **Fanatec Vibration 切換**：讀寫 Bridge 的 Fanatec 震動開關（`FanatecVibrationToggle`）
- [ ] **Bridge OTA 更新**：透過 Wi-Fi 更新 Bridge 韌體
- [ ] **Bridge 進入 Bootloader 模式**
- [ ] **Bridge Debug Log 列印**
- [ ] **Bridge Joystick Flashing / Debug**
- [ ] **USB 刷寫自訂本地韌體**：目前 `POST /api/firmware/usb/flash` 拒絕 `board == "CUSTOM_LOCAL"`，需支援上傳自訂 `.bin` 檔案刷寫

### 6. Script Pipeline 輔助工具
（對應 `UIFunction/EffectPipelinePlotWindow.cs`、`EffectTestWindow.cs`、`AskAiScriptWindow.cs`）
- [ ] 即時效果波形繪圖（Effect Pipeline Plot）
- [ ] 內建測試情境模擬器（`EffectTestScenarios` 連續模擬測試，目前 `/api/scripts/test` 僅為單次靜態求值）
- [ ] AI 產生腳本輔助（Ask AI Script）

### 7. 外掛系統與線上功能
- [ ] **WebServer 自身設定**：Port、Localhost Only、mDNS Hostname、啟用/停用開關（移除 WPF 後需能由 WebUI 或獨立設定頁修改）
- [ ] **外掛自動更新檢查與安裝**（對應 `PluginUpdaterWindow.xaml`、`UpdateSettingWindow.xaml`）
- [ ] **線上 Profile 瀏覽、預覽與下載**（對應 `OnlineProfile.xaml`）
- [ ] **多語系語言包下載與切換**（對應 `LanguageDownloadWindow.xaml`）
