using System;
using System.Collections.Concurrent;
using System.IO.Ports;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    /// <summary>
    /// Protects SimHub from USB serial ports that disappear mid-operation (USB hub/device drop,
    /// "Unknown USB device (device descriptor request failed)").
    /// On Windows, Write/Discard*/Close on such a port can throw on every call, block for the
    /// full WriteTimeout, or hang in Close(). These calls run on the UI thread (serial timers,
    /// buttons) and in DataUpdate (pedal actions), so one dead pedal port froze SimHub.
    ///
    /// After the first failure the port is marked faulted: further writes are skipped, and the
    /// port is closed on a worker thread. Once that close finished, IsOpen is false and the
    /// existing auto-connect logic reopens the port when the pedal is back.
    /// </summary>
    internal static class SerialPortGuard
    {
        // ports with a failed write whose close is still pending (reference identity)
        private static readonly ConcurrentDictionary<SerialPort, DateTime> _faulted =
            new ConcurrentDictionary<SerialPort, DateTime>();

        /// <summary>True while a failed port is waiting for its background close.</summary>
        public static bool IsFaulted(SerialPort sp)
        {
            return sp != null && _faulted.ContainsKey(sp);
        }

        /// <summary>
        /// Writes the buffer if the port is open and not faulted. Optionally clears the
        /// in/out buffers first. Returns false (and closes the port in the background) if
        /// the port failed; never throws.
        /// </summary>
        public static bool TryWrite(SerialPort sp, byte[] buffer, string context,
                                    bool discardIn = false, bool discardOut = false)
        {
            if (sp == null || buffer == null || IsFaulted(sp)) return false;
            try
            {
                if (!sp.IsOpen) return false;
                if (discardIn) sp.DiscardInBuffer();
                if (discardOut) sp.DiscardOutBuffer();
                sp.Write(buffer, 0, buffer.Length);
                return true;
            }
            catch (Exception ex)
            {
                CloseInBackground(sp, context + ": " + ex.GetType().Name + " " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Marks the port faulted and closes it on a worker thread, so a hanging Close() on a
        /// vanished USB device cannot block the caller (UI thread / DataUpdate).
        /// </summary>
        public static void CloseInBackground(SerialPort sp, string reason)
        {
            if (sp == null) return;
            if (!_faulted.TryAdd(sp, DateTime.UtcNow)) return; // close already pending

            string portName = "?";
            try { portName = sp.PortName; } catch (Exception) { }
            SimHub.Logging.Current.Error("Serial port " + portName + " failed (" + reason +
                                         "), closing it in the background to reconnect");

            Task.Run(() =>
            {
                try { sp.Close(); }
                catch (Exception) { } // expected on a dead port; Close() still releases it
                finally
                {
                    DateTime ignored;
                    _faulted.TryRemove(sp, out ignored);
                }
            });
        }
    }
}
