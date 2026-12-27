using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DiyFfbPedal.PluginCallback
{
    /// <summary>
    /// Writes pedal axis values directly to SimHub 9.13.14+ native Control Mapper virtual controllers
    /// via late-bound reflection against BA63Driver.SimHubVirtualController.
    ///
    /// Using reflection keeps zero compile-time dependency on BA63Driver.dll so the plugin still loads
    /// cleanly on older SimHub versions (&lt; 9.13.14) without TypeLoadException / MissingMethodException.
    ///
    /// Slots are 1-based: SH ControlMapper 1 = slot 1 (VID 0x8888, PID 0x9781), up to MaxSlot (6).
    /// Axis indices are 0..5 (X, Y, Z, Rx, Ry, Rz).
    /// Normalized axis values are in [0.0, 1.0] and mapped by BA63Driver to Int16 [-32767, +32767].
    /// </summary>
    public sealed class SimHubVirtualControllerOutputService : IDisposable
    {
        public static readonly string[] AxisDisplayNames = { "X", "Y", "Z", "Rx", "Ry", "Rz" };
        public const int AxisCount = 6;

        private static readonly object _backendLock = new object();
        private static bool _backendProbed;
        private static bool _backendAvailable;
        private static string _backendError = string.Empty;
        private static int _maxSlot = 6;

        private static MethodInfo _getDeviceMethod;
        private static MethodInfo _sendDataMethod;
        private static MethodInfo _clearMethod;
        private static MethodInfo _disposeMethod;
        private static PropertyInfo _isConnectedProp;
        private static Type _stateType;
        private static FieldInfo _axisField;
        private static MethodInfo _resetMethod;

        public static bool IsBackendAvailable
        {
            get
            {
                EnsureBackendProbed();
                return _backendAvailable;
            }
        }

        public static int MaxSlot
        {
            get
            {
                EnsureBackendProbed();
                return _maxSlot;
            }
        }

        private readonly object _lock = new object();
        private object _device;
        private Func<bool> _deviceIsConnectedGetter;
        private object _stateObj;
        private double[] _stateAxis;
        private readonly object[] _sendArgs = new object[2];
        private int _slot = 1;
        private int[] _pedalAxisMap = new int[3] { 3, 4, 5 }; // Default: Clutch->Rx, Brake->Ry, Throttle->Rz
        private int _rudderAxisIndex = 0; // Default: X
        private int _toeBrakeAxisIndex = 1; // Default: Y
        private bool _enabled;
        private string _lastError = string.Empty;

        public int Slot
        {
            get { lock (_lock) { return _slot; } }
        }

        public bool IsEnabled
        {
            get { lock (_lock) { return _enabled; } }
        }

        public bool IsConnected
        {
            get { lock (_lock) { return IsDeviceConnectedNoLock(); } }
        }

        public string LastError
        {
            get { lock (_lock) { return _lastError; } }
        }

        private static void EnsureBackendProbed()
        {
            lock (_backendLock)
            {
                if (_backendProbed) return;
                _backendProbed = true;

                try
                {
                    Assembly ba63Asm = AppDomain.CurrentDomain
                        .GetAssemblies()
                        .FirstOrDefault(a => string.Equals(a.GetName().Name, "BA63Driver", StringComparison.OrdinalIgnoreCase));

                    if (ba63Asm == null)
                    {
                        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                        string candidate = Path.Combine(baseDir, "BA63Driver.dll");
                        if (File.Exists(candidate))
                        {
                            ba63Asm = Assembly.LoadFrom(candidate);
                        }
                    }

                    if (ba63Asm == null)
                    {
                        _backendAvailable = false;
                        _backendError = "SimHub 9.13.14+ required (BA63Driver.dll not found)";
                        return;
                    }

                    Type svcType = ba63Asm.GetType("BA63Driver.SimHubVirtualController", throwOnError: false);
                    Type stateType = ba63Asm.GetType("BA63Driver.SimHubControllerRemapperBridgeState", throwOnError: false);
                    if (svcType == null || stateType == null)
                    {
                        _backendAvailable = false;
                        _backendError = "SimHub 9.13.14+ required (SimHubVirtualController not available)";
                        return;
                    }

                    MethodInfo getDevice = svcType.GetMethod("GetDevice", new[] { typeof(int), typeof(int), typeof(bool) });
                    MethodInfo sendData = svcType.GetMethod("SendData", new[] { stateType, typeof(bool) });
                    MethodInfo clear = svcType.GetMethod("Clear", Type.EmptyTypes);
                    MethodInfo dispose = svcType.GetMethod("Dispose", Type.EmptyTypes);
                    PropertyInfo isConnected = svcType.GetProperty("IsConnected", BindingFlags.Public | BindingFlags.Instance);
                    FieldInfo axisField = stateType.GetField("Axis", BindingFlags.Public | BindingFlags.Instance);
                    MethodInfo resetMethod = stateType.GetMethod("Reset", Type.EmptyTypes);

                    if (getDevice == null || sendData == null || isConnected == null || axisField == null || resetMethod == null)
                    {
                        _backendAvailable = false;
                        _backendError = "SimHub virtual controller API mismatch (unsupported SimHub version)";
                        return;
                    }

                    FieldInfo maxSlotField = svcType.GetField("MaxSlot", BindingFlags.Public | BindingFlags.Static);
                    if (maxSlotField != null)
                    {
                        object raw = maxSlotField.GetValue(null);
                        if (raw is int ms && ms > 0) _maxSlot = ms;
                    }

                    _getDeviceMethod = getDevice;
                    _sendDataMethod = sendData;
                    _clearMethod = clear;
                    _disposeMethod = dispose;
                    _isConnectedProp = isConnected;
                    _stateType = stateType;
                    _axisField = axisField;
                    _resetMethod = resetMethod;
                    _backendAvailable = true;
                    _backendError = string.Empty;
                }
                catch (Exception ex)
                {
                    _backendAvailable = false;
                    _backendError = "Failed to load SimHub virtual controller API: " + ex.Message;
                }
            }
        }

        private bool EnsureStateCreatedNoLock()
        {
            if (_stateObj != null && _stateAxis != null) return true;
            if (!_backendAvailable) return false;

            _stateObj = Activator.CreateInstance(_stateType);
            _stateAxis = _axisField.GetValue(_stateObj) as double[];
            _sendArgs[0] = _stateObj;
            _sendArgs[1] = false;
            return _stateAxis != null;
        }

        public int[] GetAxisMapping()
        {
            lock (_lock)
            {
                return (int[])_pedalAxisMap.Clone();
            }
        }

        public void SetAxisMapping(int[] mapping)
        {
            if (mapping == null || mapping.Length < 3) return;
            lock (_lock)
            {
                for (int i = 0; i < 3; i++)
                {
                    _pedalAxisMap[i] = ClampAxisIndex(mapping[i]);
                }
            }
        }

        public void SetPedalAxisIndex(int pedalIndex, int axisIndex)
        {
            if (pedalIndex < 0 || pedalIndex >= 3) return;
            lock (_lock)
            {
                _pedalAxisMap[pedalIndex] = ClampAxisIndex(axisIndex);
            }
        }

        public void SetRudderAxisIndex(int axisIndex)
        {
            lock (_lock)
            {
                _rudderAxisIndex = ClampAxisIndex(axisIndex);
            }
        }

        public void SetToeBrakeAxisIndex(int axisIndex)
        {
            lock (_lock)
            {
                _toeBrakeAxisIndex = ClampAxisIndex(axisIndex);
            }
        }

        /// <summary>
        /// Enables output and attempts to open the specified 1-based virtual controller slot.
        /// Returns true if the HID device was opened successfully.
        /// </summary>
        public bool EnableAndConnect(int slot)
        {
            lock (_lock)
            {
                EnsureBackendProbed();
                if (!_backendAvailable)
                {
                    _enabled = true;
                    _lastError = _backendError;
                    DisposeDeviceNoLock();
                    return false;
                }

                int clamped = ClampSlot(slot);
                if (IsDeviceConnectedNoLock() && _slot == clamped)
                {
                    _enabled = true;
                    return true;
                }

                DisposeDeviceNoLock();
                _slot = clamped;
                _enabled = true;

                return OpenDeviceNoLock();
            }
        }

        /// <summary>
        /// Changes the target slot (1..MaxSlot). Reconnects immediately if output is currently enabled.
        /// </summary>
        public bool SetSlot(int slot)
        {
            lock (_lock)
            {
                EnsureBackendProbed();
                int clamped = ClampSlot(slot);
                if (_slot == clamped && (!_enabled || IsDeviceConnectedNoLock()))
                {
                    return IsDeviceConnectedNoLock();
                }

                _slot = clamped;
                if (!_enabled)
                {
                    DisposeDeviceNoLock();
                    return false;
                }

                if (!_backendAvailable)
                {
                    _lastError = _backendError;
                    DisposeDeviceNoLock();
                    return false;
                }

                DisposeDeviceNoLock();
                return OpenDeviceNoLock();
            }
        }

        private bool OpenDeviceNoLock()
        {
            try
            {
                _lastError = string.Empty;
                if (!EnsureStateCreatedNoLock())
                {
                    _lastError = "Failed to initialize virtual controller state";
                    return false;
                }

                object dev = _getDeviceMethod.Invoke(null, new object[] { _slot, 0, true });
                if (dev == null)
                {
                    _lastError = $"GetDevice({_slot}) returned null (not installed or unavailable)";
                    return false;
                }

                _device = dev;
                MethodInfo getter = _isConnectedProp.GetGetMethod();
                _deviceIsConnectedGetter = getter != null
                    ? (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), dev, getter)
                    : null;

                _resetMethod.Invoke(_stateObj, null);
                _sendArgs[1] = true;
                _sendDataMethod.Invoke(_device, _sendArgs);

                if (!IsDeviceConnectedNoLock())
                {
                    _lastError = $"SendData failed on slot {_slot}";
                    DisposeDeviceNoLock();
                    return false;
                }

                return true;
            }
            catch (TargetInvocationException tie)
            {
                _lastError = tie.InnerException?.Message ?? tie.Message;
                DisposeDeviceNoLock();
                return false;
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                DisposeDeviceNoLock();
                return false;
            }
        }

        public void Disable()
        {
            lock (_lock)
            {
                _enabled = false;
                _lastError = string.Empty;
                DisposeDeviceNoLock();
            }
        }

        /// <summary>
        /// Updates the axis mapped to the given pedal (0=Clutch, 1=Brake, 2=Throttle)
        /// with a normalized value in [0.0, 1.0].
        /// Safe to call from the HID ReadLoop thread.
        /// </summary>
        public void SetPedalAxis(int pedalIndex, double normalizedValue)
        {
            if (pedalIndex < 0 || pedalIndex >= 3) return;
            if (double.IsNaN(normalizedValue)) normalizedValue = 0.0;
            if (normalizedValue < 0.0) normalizedValue = 0.0;
            if (normalizedValue > 1.0) normalizedValue = 1.0;

            lock (_lock)
            {
                if (!_enabled || _stateAxis == null) return;
                int axisIdx = _pedalAxisMap[pedalIndex];
                if (axisIdx < 0 || axisIdx >= _stateAxis.Length) return;

                _stateAxis[axisIdx] = normalizedValue;
                SendNoLock(force: false);
            }
        }

        /// <summary>
        /// Updates the axis mapped to Rudder yaw with a normalized value in [0.0, 1.0] (0.5 = center).
        /// Safe to call from the HID ReadLoop thread.
        /// </summary>
        public void SetRudderAxis(double normalizedValue)
        {
            if (double.IsNaN(normalizedValue)) normalizedValue = 0.5;
            if (normalizedValue < 0.0) normalizedValue = 0.0;
            if (normalizedValue > 1.0) normalizedValue = 1.0;

            lock (_lock)
            {
                if (!_enabled || _stateAxis == null) return;
                if (_rudderAxisIndex < 0 || _rudderAxisIndex >= _stateAxis.Length) return;

                _stateAxis[_rudderAxisIndex] = normalizedValue;
                SendNoLock(force: false);
            }
        }

        /// <summary>
        /// Updates the axis mapped to Rudder toe brake with a normalized value in [0.0, 1.0].
        /// Safe to call from the HID ReadLoop thread.
        /// </summary>
        public void SetToeBrakeAxis(double normalizedValue)
        {
            if (double.IsNaN(normalizedValue)) normalizedValue = 0.0;
            if (normalizedValue < 0.0) normalizedValue = 0.0;
            if (normalizedValue > 1.0) normalizedValue = 1.0;

            lock (_lock)
            {
                if (!_enabled || _stateAxis == null) return;
                if (_toeBrakeAxisIndex < 0 || _toeBrakeAxisIndex >= _stateAxis.Length) return;

                _stateAxis[_toeBrakeAxisIndex] = normalizedValue;
                SendNoLock(force: false);
            }
        }

        /// <summary>
        /// Directly writes a specific axis index (0..5) with a normalized value in [0.0, 1.0].
        /// </summary>
        public void SetAxis(int axisIndex, double normalizedValue)
        {
            if (double.IsNaN(normalizedValue)) normalizedValue = 0.0;
            if (normalizedValue < 0.0) normalizedValue = 0.0;
            if (normalizedValue > 1.0) normalizedValue = 1.0;

            lock (_lock)
            {
                if (!_enabled || _stateAxis == null) return;
                if (axisIndex < 0 || axisIndex >= _stateAxis.Length) return;

                _stateAxis[axisIndex] = normalizedValue;
                SendNoLock(force: false);
            }
        }

        public void ResetAxes()
        {
            lock (_lock)
            {
                if (_stateObj == null) return;
                try
                {
                    _resetMethod?.Invoke(_stateObj, null);
                    if (IsDeviceConnectedNoLock())
                    {
                        _sendArgs[1] = true;
                        _sendDataMethod?.Invoke(_device, _sendArgs);
                    }
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    DisposeDeviceNoLock();
                }
            }
        }

        private bool IsDeviceConnectedNoLock()
        {
            if (_device == null) return false;
            try
            {
                if (_deviceIsConnectedGetter != null) return _deviceIsConnectedGetter();
                return (bool)_isConnectedProp.GetValue(_device, null);
            }
            catch
            {
                return false;
            }
        }

        private void SendNoLock(bool force)
        {
            if (!IsDeviceConnectedNoLock())
            {
                return;
            }

            try
            {
                // Note: SendData(..., force: false) returns false when the report is unchanged
                // (not an error). On actual write failure, BA63Driver sets IsConnected = false.
                _sendArgs[1] = force;
                _sendDataMethod.Invoke(_device, _sendArgs);
                if (!IsDeviceConnectedNoLock())
                {
                    _lastError = $"Write failed on slot {_slot}";
                    DisposeDeviceNoLock();
                }
            }
            catch (TargetInvocationException tie)
            {
                _lastError = tie.InnerException?.Message ?? tie.Message;
                DisposeDeviceNoLock();
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                DisposeDeviceNoLock();
            }
        }

        private void DisposeDeviceNoLock()
        {
            if (_device != null)
            {
                try { _clearMethod?.Invoke(_device, null); } catch { }
                try { _disposeMethod?.Invoke(_device, null); } catch { }
                _device = null;
                _deviceIsConnectedGetter = null;
            }
        }

        private static int ClampSlot(int slot)
        {
            int max = Math.Max(1, _maxSlot);
            if (slot < 1) return 1;
            if (slot > max) return max;
            return slot;
        }

        private static int ClampAxisIndex(int axisIndex)
        {
            if (axisIndex < 0) return 0;
            if (axisIndex >= AxisCount) return AxisCount - 1;
            return axisIndex;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _enabled = false;
                DisposeDeviceNoLock();
            }
        }
    }
}
