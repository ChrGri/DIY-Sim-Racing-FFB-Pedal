set(COMMON_LIBS_DIR "${CMAKE_CURRENT_LIST_DIR}/../../Common_Libs")

idf_component_register(
    SRCS
        "src/main.cpp"
        "src/BridgeShared.cpp"
        "src/NvsStorage.cpp"
        "src/UartSerial.cpp"
        "src/LedStatus.cpp"
        "src/PedalDiagnostics.cpp"
        "src/WifiChannelManager.cpp"
        "src/TinyusbJoystick.cpp"
        "src/JoystickController.cpp"
        "src/WirelessCommunication_bridge.cpp"
        "${COMMON_LIBS_DIR}/TaskScheduler/src/TaskScheduler.cpp"
    INCLUDE_DIRS
        "include"
        "compat"
        "${COMMON_LIBS_DIR}/DiyActivePedal_types/src"
        "${COMMON_LIBS_DIR}/TaskScheduler/src"
        "${COMMON_LIBS_DIR}/CubicInterpolatorFloat/src"
        "${COMMON_LIBS_DIR}/MovingAverageFilter/src"
    REQUIRES
        esp_driver_uart
        esp_driver_gpio
        esp_timer
        esp_wifi
        nvs_flash
        esp_netif
        esp_event
)

target_compile_options(${COMPONENT_LIB} PRIVATE -Wno-missing-field-initializers)

execute_process(
    COMMAND "${PYTHON}" -c "import datetime; y,w,d=datetime.date.today().isocalendar(); print(f'{str(y)[-2:]}.{w:02d}.{d:02d}', end='')"
    OUTPUT_VARIABLE AUTO_BRIDGE_VERSION
    RESULT_VARIABLE AUTO_BRIDGE_VERSION_RES
)
if(AUTO_BRIDGE_VERSION_RES EQUAL 0 AND NOT "${AUTO_BRIDGE_VERSION}" STREQUAL "")
    message(STATUS "Bridge firmware version (auto): ${AUTO_BRIDGE_VERSION}")
    target_compile_definitions(${COMPONENT_LIB} PRIVATE BRIDGE_FIRMWARE_VERSION=\"${AUTO_BRIDGE_VERSION}\")
endif()
