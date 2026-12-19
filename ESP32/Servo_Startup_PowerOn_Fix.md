# iSV57 Servo Simultaneous Power-On Fix & Standby Power-Cycle Recovery

## 1. Overview & Problem Description

When the **ESP32** and the **iSV57 integrated closed-loop servo** are powered on simultaneously from the same DC bus power supply (e.g., 36V or 48V rail), or when the servo is power-cycled dynamically via hardware switching (`SERVO_POWER_PIN`), the iSV57 can enter an **alarm/error state** (transient undervoltage, communication timeout, position deviation, or drive disabled) and lose its configured internal volatile registers.

This document details the startup safeguards, the 3.5-second discovery and stabilization window, transient alarm wiping, and the **full register re-configuration pipeline** executed after every cold boot or dynamic hardware power cycle.

---

## 2. Hardware Power Pin (`SERVO_POWER_PIN`) vs. Software Standby

The firmware supports two distinct standby / sleep architectures across different PCB revisions:

| Architecture | PCB Variants | Standby Mechanism (`servoIdleAction`) | Wakeup Mechanism (`servoWakeAction`) |
| :--- | :--- | :--- | :--- |
| **Software Modbus Standby** | `ControlBoard_V7` (PCB 14)<br>`ControlBoard_V6` (PCB 13)<br>`ControlBoard_V5` (PCB 12) | Axis disabled via Modbus (`isv57.disableAxis()`). Motor unenergized, but servo DSP and RS485 communication remain powered and alive. | Axis enabled via Modbus (`isv57.enableAxis()`). Telemetry and registers remain persistent; instant wake. |
| **Servo power switch, on once** | `ControlBoard_PCBA_V2X` (PCB 9)<br>(Boards with `SERVO_POWER_PIN` defined) | Same software standby as above. The servo power MOSFET is switched on **once** in `setup()` and stays on (no power cycling, see section 5). | Same as above. The UART starts only `SERVO_BOOT_TIME_MS` (3 s) after the switch-on. |

---

## 3. Root Cause Analysis & Fix Matrix

| Aspect | Previous State / Issue | Resolution & Architecture |
| :--- | :--- | :--- |
| **Power-On DSP Stabilization** | ESP32 booted faster than iSV57 internal DSP/rails, causing immediate Modbus timeout and infinite reboot loop. | Added a **3.5-second discovery retry window** (`isv57.findServosSlaveId()`) in `StepperWithLimits` and `servoWakeAction()` to allow power rails to charge and DSP firmware to stabilize. |
| **Transient Boot Alarms** | iSV57 frequently booted with transient line-noise or undervoltage alarms that blocked step execution. | Added double `isv57.clearServoAlarms()` (writing `0x1111` to `0x019A` / `Pr0.25`) immediately upon discovery. |
| **Volatile Register Loss on Power Cycle** | On boards with `SERVO_POWER_PIN`, turning power off cleared the servo's RAM registers (telemetry addresses, microsteps, gains, voltage limits). | Implemented [`configureServoRegistersAfterPowerOn()`](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/src/StepperWithLimits.cpp#L904-L939) which runs after **every** hardware power cycle: <br>1. Wipes startup alarms (`clearServoAlarms()`)<br>2. Reads alarm history (`readAlarmHistory()`)<br>3. Configures cyclic telemetry (`setupServoStateReading()` → `0x0191`–`0x0194`)<br>4. Re-programs tuned parameters (`sendTunedServoParameters()`)<br>5. Sets braking resistor voltage threshold (`setServoVoltage()`)<br>6. Re-establishes lifeline & enables axis (`enableAxis()`). |
| **UART RX Floating Noise / Missing RX Pull-Up** | Floating RX lines during boot injected false start bits / framing errors into the ESP32 UART buffer. Without the internal pull-up, PCBA V2 does not receive the servo's replies at all: `Serial2.begin()` only enables RX as input and keeps the existing pull state. | `ISV57_RXPIN` is set to `INPUT_PULLUP` and `ISV57_TXPIN` is driven HIGH (UART idle) in `Isv57Communication::begin()`, right before `Serial2.begin()`. `begin()` is called in the `StepperWithLimits` constructor after the 2 s DSP delay and the SRDY wait. |
| **Solid Red LED Without Alarm Code (TX Back-Feed)** | The servo's tuning UART is not isolated. TX driven HIGH while the servo is unpowered back-feeds its logic, so it misses its power-on reset. A slow-ramping or late DC bus (e.g. inrush current limiter, ESP32 on USB) widens that window, and the slave ID sweep held TX HIGH for ~27 s without a servo. | Both UART pins stay high-Z in `setup()`. During discovery the UART runs only for each attempt at the default slave ID (`Isv57Communication::end()` releases the pins in between). The sweep over all IDs runs once after the window with a 20 ms reply timeout (~6 s), and on boards with `ALM_PORT_GPIO` only after a stable SRDY. |
| **Restart Loop Without Servo (ESP32 on USB first)** | With the ESP32 powered over USB and the servo powered later, the firmware restarted the ESP every ~12 s while searching for the servo. The USB COM port kept disappearing, and each boot drove TX into the still unpowered servo again. | No `ESP.restart()` when the servo is not found. The pedal goes to standby (LED orange, error code 12 "Servo not responding" in the plugin), and the servo task retries the discovery every 2 s at the default slave ID with the UART released in between (all-ID sweep only every ~60 s). Once found, the servo is configured and homing starts automatically (not with "wake on plugin only"). |
| **Standby Communication Collisions** | While the servo was unpowered (`SERVO_IDLE_NOT_CONNECTED`), background tasks flooded UART with pings and false alarms. | Gated [`updateLifeline()`](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/src/StepperWithLimits.cpp#L641-L649) and [`handleConnectionLoss()`](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/src/StepperWithLimits.cpp#L651-L668) to bypass execution while in `SERVO_IDLE_NOT_CONNECTED`. |
| **DC Voltage Verification** | Power supply voltage check allowed only 1.0s before aborting. | Extended loop to 30 iterations (3.0s) to support slow-ramping / soft-start power supplies. |

---

## 4. Key Implementation References

### Firmware Source Files
- [StepperWithLimits.h](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/include/StepperWithLimits.h#L99): Declaration of `configureServoRegistersAfterPowerOn()`.
- [StepperWithLimits.cpp](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/src/StepperWithLimits.cpp#L904-L1012):
  - `configureServoRegistersAfterPowerOn()`: Complete register setup pipeline.
  - `servoWakeAction()`: Power-pin activation, 3.5s discovery retry, alarm clearing, and register initialization.
  - `servoIdleAction()`: Power-pin shutdown and quiet standby state transition.
  - `updateLifeline()` & `handleConnectionLoss()`: Standby-aware connection validation.
- [Main.cpp](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/src/Main.cpp#L687-L725):
  - Early GPIO clamping in `setup()`.
  - `performPedalHomingSequence()` executing `servoWakeAction()` before homing sweep.
- [isv57communication.cpp](file:///c:/Users/chris/OneDrive/Desktop/GIT/DIY-Sim-Racing-FFB-Pedal_Takeover_From_V7/ESP32/src/isv57communication.cpp):
  - `clearServoAlarms()` (Register `0x019A = 0x1111`).
  - `setupServoStateReading()` (Registers `0x0191`–`0x0194`).
  - `sendTunedServoParameters()`.

---

## 5. PCBA V2: One Defined Power-Up per Boot, No Cycling on Retries

Between 26.48.06 and 26.51.03 the PCBA V2 power-cycled the servo through its power MOSFET (`SERVO_POWER_PIN`): off 500 ms → on at boot, **and again on every discovery retry** (~every 2.5 s) while no servo answered. Every switch-on hard-charges the servo's bulk capacitors, a large inrush current through the board ground near the USB hub. Burned USB hub ICs (SL2.1S, U9) were reported on PCBA V2 with these versions.

26.51.05 switched the servo on once in `setup()` with the UART pins still released (high-Z). That broke the start-up: the iSV57 powered up with a floating RX line and went into alarm (solid red LED, no homing), even after a full power cycle.

Now (after 26.51.05): `setup()` switches the servo off as early as possible. The servo init then powers it up **once per boot** from a defined state: at least `SERVO_POWER_OFF_TIME_MS` (500 ms) off, UART started with TX at its idle level, 5 ms later power on, then `SERVO_BOOT_TIME_MS` (3 s) before any UART traffic. Discovery retries only restart the UART and never switch the servo power.

### Servo TX never released (all boards)

The servo TX is now driven at its idle level at all times, on every board (`ISV57_UART_KEEP_TX_IDLE` is set globally in `Main.h`). Releasing it (high-Z, since 26.48) was meant against back-feed into an unpowered servo, but:

- on boards with the servo wired directly the UART is inverted and TX idles **LOW**: 0 V cannot back-feed; the original back-feed came from TX driven HIGH there,
- on boards with an RS232 transceiver (PCBA V2: MAX3232, V5–V7: RS232 module, V8: SP3232) TX idles HIGH into the transceiver, which decouples the servo. A released TX left the transceiver input floating: undefined output / permanent break on the servo RX (servo powered up into alarm, red LED), and a floating CMOS input may oscillate.

