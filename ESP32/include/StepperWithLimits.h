#pragma once

#include <FastNonAccelStepper.h>
#include "isv57communication.h"
#include "DiyActivePedal_types.h"
#include "Main.h"

// ==============================================================================
// Physical Stepper Properties & Limits
// ==============================================================================
static const int32_t MAXIMUM_STEPPER_ACCELERATION = INT32_MAX / 10; // Maximum acceleration in steps/s²
static const int32_t MAXIMUM_STEPPER_IDLE_TIMEOUT = 1800000;        // Timeout in ms before the servo goes idle
static const float STEPPER_WAKEUP_FORCE = 1.0f;                     // Force in kg required to wake up the servo

// ==============================================================================
// Enumerations
// ==============================================================================
// The active servo alarm changes rarely, so it is read far less often than the
// cyclic servo states to keep the Modbus bus free for the control loop.
#define SERVO_ALARM_POLL_INTERVAL_MS 2000u

// While no servo is found: interval between discovery attempts, and every how
// many attempts the slow sweep over all slave IDs runs (~1 min)
#define SERVO_REDISCOVERY_INTERVAL_MS 2000u
#define SERVO_REDISCOVERY_SWEEP_EVERY_N 30u

// Boards with a servo power switch (SERVO_POWER_PIN): power-up sequence, ONCE
// per boot (setup() switches the servo off, StepperWithLimits powers it up).
#define SERVO_POWER_OFF_TIME_MS 500u          // min. off time, servo logic must drop out
#define SERVO_POWER_ON_DELAY_AFTER_TX_MS 5u   // UART idle level set before power-on
#define SERVO_BOOT_TIME_MS 3000u              // servo power-on self-test before UART traffic
// millis() when setup() switched the servo off; only defined and used on
// boards with SERVO_POWER_PIN (declared unconditionally)
extern uint32_t g_servoPowerOffMs_u32;

enum ServoStatus
{
    SERVO_NOT_CONNECTED,
    SERVO_CONNECTED,
    SERVO_IDLE_NOT_CONNECTED,
    SERVO_FORCE_STOP
};

class FunctionProfiler; // Forward declaration for the performance profiler

// Command struct for UI-triggered iSV57 register access.
// Supports WRITE of consecutive registers and READ of up to 10 (possibly non-consecutive) registers.
struct ServoModbusCmd_t {
    uint16_t startAddr_u16;     // first Modbus holding-register address (used for WRITE)
    uint16_t readAddresses[10]; // individual register addresses for READ mode (up to 10)
    uint8_t  count_u8;          // number of registers (1..10)
    bool     isWrite_b;         // true = WRITE, false = READ
    int16_t  values[10];        // write values (used only when isWrite_b == true)
};

// ==============================================================================
// Class Definition: StepperWithLimits
// Handles the physical stepper motor, virtual endstops, and Modbus communication 
// with the iSV57 servo drive.
// ==============================================================================
class StepperWithLimits {
private:
    FastNonAccelStepper* _stepper;                 // Pointer to the high-speed pulse generator
    int32_t _endstopLimitMin, _endstopLimitMax;    // Absolute stepper positions at the physical hard limits
    int32_t _posMin, _posMax;                      // Configured minimum and maximum travel positions (soft limits)

    Isv57Communication isv57;                      // Handles serial Modbus communication with the servo
    
    // --- Servo State and Control Flags ---
    bool isv57LifeSignal_b = false;                // True if communication with servo is established
    bool invertMotorDir_global_b = false;          // True if the motor direction is mechanically inverted
    volatile int32_t servoPos_i16 = 0;                               // Raw servo position read via Modbus
    volatile int32_t servo_offset_compensation_steps_i32 = 0; // Steps to inject to recover from lost steps; volatile: 32-bit aligned → atomic on ESP32-S3
    
    bool restartServo = false;                     // Flag to trigger a servo restart cycle
    bool enableSteplossRecov_b = true;             // Toggles automatic step-loss recovery
    bool enableCrashDetection_b = true;            // Toggles endstop crash detection

    uint16_t posCommandSmoothingFactor_u16 = 0;    // Smoothing parameter for the iSV57 internal trajectory generator

    volatile bool servoVelocityReadoutRequested_b = false; // Debug: stream servo velocity instead of current
    // Internal bleeder: off (with a raised threshold) while a hardware brake resistor
    // circuit clamps the bus. Requested by the pedal task, applied on the servo task;
    // invalidated whenever the connection setup rewrites Pr7.31 / Pr7.32.
    volatile bool internalBleederOffRequested_b = false;
    bool internalBleederOffApplied_b = false;
    volatile bool internalBleederConfigValid_b = false;
    bool clearAllServoAlarms_b = false;            // Trigger flag to clear servo fault states
    bool resetServoRegistersToFactoryValues_b = false; // Trigger flag to perform a factory reset
    bool updateServoParams_b = false;              // Trigger flag to push new parameters to the servo

    // Pending servo register command written by serialCommunicationTaskRx,
    // consumed by processPendingCommands() on the servo task.
    volatile bool         servoModbusCmdPending_b  = false;
    ServoModbusCmd_t      servoModbusPendingCmd_st = {};

    // Result buffer for READ replies; written by processPendingCommands(),
    // polled by serialCommunicationTaskRx via tryGetServoModbusReadResult().
    volatile bool         servoModbusReadReady_b      = false;
    int16_t               servoModbusReadResult[10]   = {};
    uint16_t              servoModbusReadAddresses[10] = {};
    uint8_t               servoModbusReadCount_u8     = 0;
    uint16_t              servoModbusReadAddr_u16     = 0;

    volatile int32_t servoPos_local_corrected_i32 = 0;               // Fully unwrapped and corrected servo position
                                                                       // volatile: 32-bit aligned → atomic on ESP32-S3, no mutex needed
    uint32_t stepsPerMotorRev_u32 = 3200u;         // Configured microsteps per full motor revolution
    bool brakeResistorState_b = false;             // True if the external brake resistor circuit is active

    // --- Variables Refactored from Global Scope for Thread Safety ---
    int64_t timeNow_isv57SerialCommunicationTask_l = 0;
    int64_t cycleTimeLastCall_lifelineCheck = 0;
    bool previousIsv57LifeSignal_b = true;
    uint32_t servoLastStateCycleCounter_u32 = 0;
    uint32_t servoLastTimeStampInMs_u32 = 0;
    int32_t lastTrackingError_i32 = 0;
    float trackingErrorChangeInStepsPerS_fl32 = 0;
    bool servoPosInitialized_b = false;            // True once unwrapper has synchronized with servo
    uint32_t servoLastUnwrapCycleCounter_u32 = 0;  // Tracks servo cycle count to guard against stale frames
    uint32_t servoLastSafetyCycleCounter_u32 = 0;  // Tracks cycle count for safety checks
    uint32_t servoLastCycleCounterWhenPositionWasCorrected_u32 = 0; // Tracks cycle of last crash correction
    uint32_t overcurrentSinceMs_u32 = 0;            // millis() timestamp since current first crossed the trip threshold; 0 = currently below it
    volatile bool overcurrentTripped_b = false;     // One-shot: set when the overcurrent protection just latched the axis off
    int16_t servoLastRawPos_i16 = 0;               // Previous raw 16-bit servo position reading
    int32_t servoLastEspPos_i32 = 0;               // Previous 32-bit ESP pulse generator position
    int16_t servoPos_last_i16 = 0;
    int64_t timeSinceLastServoPosChange_l = 0;
    int64_t timeDiff = 0;

    // --- Private Helper Methods ---
    void configureServoRegistersAfterPowerOn();
    void setLifelineSignal();
    void processPendingCommands();
    void updateLifeline();
    void processActiveServo(FunctionProfiler* profiler);
    void handleConnectionLoss();
    void pollServoAlarm();
    bool finishServoConnection();
    void retryServoDiscovery();
    uint32_t lastServoDiscoveryAttemptMs_u32 = 0;  // millis() of the last discovery attempt while no servo is found
    uint32_t servoDiscoveryAttempts_u32 = 0;       // discovery attempts since the servo went missing
    uint32_t lastServoAlarmPollMs_u32 = 0;         // millis() of the last current-alarm readout
    void readAndFormatServoPosition();
    void unwrapServoPosition();
    void calculateTrackingErrorChange();
    void performSafetyChecks();

public:
    volatile uint8_t servoStatus = 0;              // Current global state of the servo — volatile: written Core 0 (servoCommunicationTask) and Core 1 (pedalUpdateTask)
    volatile bool servoFound_b = false;            // Servo discovered and configured; false = still waiting for it (no ESP restart)
    volatile uint16_t servoAlarmCode_u16 = 0;      // Active iSV57 alarm (0 = none, red ALM LED on the drive), polled every SERVO_ALARM_POLL_INTERVAL_MS
    uint8_t endstopDetectionThreshold_u8 = 30;     // Current threshold (in percent) to detect a physical block

    // Constructor
    StepperWithLimits(uint8_t pinStep, uint8_t pinDirection, bool invertMotorDir_b, uint32_t stepsPerMotorRev_arg_u32, uint8_t _endstopDetectionThreshold);
    
    // Core validity check
    bool hasValidStepper() const { return NULL != _stepper; }

    // --- Movement & Limit Setup ---
    void checkLimitsAndResetIfNecessary();
    void updatePedalMinMaxPos(uint8_t pedalStartPosPct, uint8_t pedalEndPosPct);
    void findMinMaxSensorless(DapConfig_t dap_config_st);
    void forceStop();
    int8_t moveTo(int32_t position, bool blocking = false);
    void moveSlowlyToPos(int32_t targetPos_ui32, uint8_t spindlePitch_mmPerRev_u8);
    void moveToPosWithSpeed(int32_t targetPos_ui32, uint32_t speedInHz_u32);
    void moveToPosWithSpeedBlocking(int32_t targetPos_ui32, uint32_t speedInHz_u32);
    void moveToWithSpeed(int32_t targetPos_i32, uint32_t speed_u32);
    void setSpeedLive(uint32_t speedInHz_u32);
    void setSpeed(uint32_t speedInStepsPerSecond);
    void keepRunningInDir(bool forwardDir_b, uint32_t speed_u32);
    
    // --- Position Getters ---
    int32_t getHardEndstopMinPosition() const { return _endstopLimitMin; }
    int32_t getHardEndstopMaxPosition() const { return _endstopLimitMax; }
    int32_t getCurrentPositionFromMin() const;
    int32_t getMinPosition() const;
    int32_t getMaxPosition() const;
    int32_t getCurrentPosition() const;
    float getCurrentPositionFraction() const;
    float getCurrentPositionFractionFromExternalPos(int32_t extPos_i32) const;
    int32_t getTargetPositionSteps() const;
    int32_t getLimitMin() const { return _endstopLimitMin; }
    int32_t getLimitMax() const { return _endstopLimitMax; }
    int32_t getTravelSteps() const { return _posMax - _posMin; }
    
    // --- Speed Getters ---
    int32_t getCurrentSpeedInHz();
    uint32_t getMaxSpeedInHz();
    
    // --- Status Checks ---
    bool isRunning();
    bool isAtMinPos();
    bool getLifelineSignal();
    bool getBrakeResistorState();
    float getBrakeResistorActivationVoltage(void);
    
    // --- Advanced Safety & Correction ---
    void correctPos();
    void setMinPosition();
    int32_t getPositionDeviation();

    // One-shot: true exactly once when the sustained-overcurrent protection
    // (see performSafetyChecks()) just latched the axis off. Clears itself
    // on read, so the caller (Main.cpp) can drive a beep/LED/log exactly once
    // per trip instead of every loop iteration.
    bool consumeOvercurrentTripFlag();
    
    // --- Servo Telemetry Data ---
    int32_t getServosInternalPosition();
    uint32_t getServoCycleCounter();
    int32_t getServosVoltage();
    int32_t getServosCurrent();
    int32_t getServosVelocityRpm();
    int32_t getServosPos();
    int32_t getServosPosError();
    uint32_t getServoCycleTimestamp();
    int32_t getServosPosErrorChangeRateInStepsPerSecond();
    
    // --- Configuration Triggers ---
    void configSteplossRecovAndCrashDetection(uint8_t flags_u8);
    // Debug: the servo's cyclic current reading is replaced by its feedback
    // velocity. While active, everything that needs the current (overcurrent
    // trip, crash relief, homing endstop detection) is disabled.
    void requestServoVelocityReadout(bool request_b);
    bool isServoVelocityReadoutActive() const;
    // Regen mode "hardware brake resistor circuit only": switch the servo's internal
    // bleeder off and raise its threshold; false restores the tuned bleeder settings.
    void requestInternalBleederOff(bool off_b);
    void clearAllServoAlarms();
    void resetServoParametersToFactoryValues();
    void configSetProfilingFlag(bool proFlag_b);

    // Schedule a register access to be executed by the servo task.
    // Non-blocking: returns immediately; actual Modbus IO happens later.
    void scheduleServoModbusCmd(const ServoModbusCmd_t& cmd);

    // Poll for a completed READ result. Returns true and fills output params
    // if a result is available. Clears the ready-flag after reading.
    // addrsOut (optional): if non-null, receives the individual register addresses (array of countOut entries).
    bool tryGetServoModbusReadResult(uint16_t& addrOut,
                                     int16_t*  valuesOut,
                                     uint8_t&  countOut,
                                     uint16_t* addrsOut = nullptr);

    // --- Internal Thread-Safe Setters/Getters ---
    void setServosInternalPositionCorrected(int32_t posCorrected_i32);
    int32_t getServosInternalPositionCorrected();

    // --- FreeRTOS Task ---
    static void servoCommunicationTask(void * pvParameters);
    void pauseTask();
    bool servoIdleAction();
    bool servoWakeAction();
};

void setDirection(bool forwardDir_b);