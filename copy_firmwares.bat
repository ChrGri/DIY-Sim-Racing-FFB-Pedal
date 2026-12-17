@echo off
setlocal enabledelayedexpansion

:: Set destination paths
set "DEST_DIR=SimHubPlugin\Resources\Firmware"
set "MANIFEST_FILE=%DEST_DIR%\manifest.txt"

:: Define all source directories to scan for PlatformIO builds (pedals only)
set "SOURCE_DIRS=ESP32\.pio\build"

echo Cleaning old firmware resources...
if exist "%DEST_DIR%" rmdir /s /q "%DEST_DIR%"
mkdir "%DEST_DIR%"

:: Create an empty manifest file
type nul > "%MANIFEST_FILE%"

echo Scanning for PlatformIO builds...

:: Loop through each defined source directory
for %%S in (%SOURCE_DIRS%) do (
    echo.
    echo --- Checking directory: %%S ---
    
    if exist "%%S\*" (
        for /d %%D in ("%%S\*") do (
            if exist "%%D\firmware.bin" (
                set "BOARD_NAME=%%~nxD"
                echo Found firmware for: !BOARD_NAME!
                
                :: Create target directory for this specific board
                mkdir "%DEST_DIR%\!BOARD_NAME!"
                
                :: Copy the 4 required binaries
                copy /y "%%D\bootloader.bin" "%DEST_DIR%\!BOARD_NAME!\" >nul
                copy /y "%%D\partitions.bin" "%DEST_DIR%\!BOARD_NAME!\" >nul
                copy /y "%%D\boot_app0.bin" "%DEST_DIR%\!BOARD_NAME!\" >nul
                copy /y "%%D\firmware.bin" "%DEST_DIR%\!BOARD_NAME!\" >nul
                
                :: Append the folder name to the manifest
                echo !BOARD_NAME!>>"%MANIFEST_FILE%"
            )
        )
    ) else (
        echo Directory not found or empty: %%S
    )
)

echo.
echo --- Checking directory: Bridge-ESP-IDF\build ---
set "BRIDGE_IDF_DIR=Bridge-ESP-IDF\build"
if exist "%BRIDGE_IDF_DIR%\bridge_esp_idf.bin" (
    echo Found ESP-IDF firmware for: BridgeESP32S3
    mkdir "%DEST_DIR%\BridgeESP32S3"
    copy /y "%BRIDGE_IDF_DIR%\bootloader\bootloader.bin" "%DEST_DIR%\BridgeESP32S3\bootloader.bin" >nul
    copy /y "%BRIDGE_IDF_DIR%\partition_table\partition-table.bin" "%DEST_DIR%\BridgeESP32S3\partitions.bin" >nul
    copy /y "%BRIDGE_IDF_DIR%\bridge_esp_idf.bin" "%DEST_DIR%\BridgeESP32S3\firmware.bin" >nul
) else (
    echo ESP-IDF Bridge firmware not found in: %BRIDGE_IDF_DIR%
)

echo.
echo --- Checking directory: Bridge-ESP-IDF\build_pcba_v2 ---
set "BRIDGE_IDF_PCBA_V2_DIR=Bridge-ESP-IDF\build_pcba_v2"
if exist "%BRIDGE_IDF_PCBA_V2_DIR%\bridge_esp_idf.bin" (
    echo Found ESP-IDF firmware for: BridgeESP32S3_PCBA_V2
    mkdir "%DEST_DIR%\BridgeESP32S3_PCBA_V2"
    copy /y "%BRIDGE_IDF_PCBA_V2_DIR%\bootloader\bootloader.bin" "%DEST_DIR%\BridgeESP32S3_PCBA_V2\bootloader.bin" >nul
    copy /y "%BRIDGE_IDF_PCBA_V2_DIR%\partition_table\partition-table.bin" "%DEST_DIR%\BridgeESP32S3_PCBA_V2\partitions.bin" >nul
    copy /y "%BRIDGE_IDF_PCBA_V2_DIR%\bridge_esp_idf.bin" "%DEST_DIR%\BridgeESP32S3_PCBA_V2\firmware.bin" >nul
) else (
    echo ESP-IDF Bridge pcbaV2.x-as-Bridge firmware not found in: %BRIDGE_IDF_PCBA_V2_DIR%
)

echo.
echo Firmware extraction complete! Manifest updated.
if not defined CI pause