using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Windows.Devices.Bluetooth;

namespace Uniwill_Control_Utility.Services.Hydro
{
    /// <summary>
    /// Watches Windows' own view of the cooler's Bluetooth LE link and says when it is up.
    ///
    /// A connected BLE peripheral stops advertising, so the advertisement watcher that
    /// waits for the cooler cannot see one whose link Windows already holds (left over
    /// from a previous UCU process, or re-established by the OS). This watch covers that
    /// case: it holds a <see cref="BluetoothLEDevice"/> for the saved address and raises
    /// <see cref="LinkChanged"/> on every ConnectionStatus change, and once at the start
    /// when the link is already up. Nothing polls; the OS pushes ConnectionStatusChanged.
    ///
    /// A bare BluetoothLEDevice with no GATT service open does not keep the link alive
    /// (the retired listener held one the same way, and the link still dropped the moment
    /// the process holding the session exited), so watching never pins a link up.
    /// </summary>
    internal sealed class CoolerLinkWatch : IDisposable
    {
        private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(10);

        private readonly object _lock = new();
        private BluetoothLEDevice? _device;
        private ulong _address;
        private int _generation;

        /// <summary>
        /// Raised, from any thread, with true when Windows reports the cooler's link
        /// connected and false when it reports it disconnected.
        /// </summary>
        public event EventHandler<bool>? LinkChanged;

        /// <summary>True when Windows currently reports the watched cooler's link as connected.</summary>
        public bool IsLinkUp
        {
            get
            {
                lock (_lock)
                    return IsConnected(_device);
            }
        }

        /// <summary>
        /// Starts watching <paramref name="address"/>. A no-op when that address is already
        /// watched. Never throws: a device Windows does not know yet is logged and skipped,
        /// the advertisement watcher still covers it.
        /// </summary>
        public async Task StartAsync(ulong address)
        {
            int generation;
            lock (_lock)
            {
                if (_device != null && _address == address)
                    return;
                ReleaseLocked();
                _address = address;
                generation = ++_generation;
            }

            BluetoothLEDevice? device;
            try
            {
                device = await BleStep.RunAsync(
                    ct => BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(ct),
                    OpenTimeout, "Opening the cooler for the link watch").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Information("[WaterCooler] Link watch not started: {Error}", ex.Message);
                return;
            }

            if (device == null)
            {
                Log.Information("[WaterCooler] Link watch not started: Windows does not know the cooler yet");
                return;
            }

            bool upNow;
            lock (_lock)
            {
                if (generation != _generation)
                {
                    // Stopped or re-targeted while the device was opening.
                    device.Dispose();
                    return;
                }

                _device = device;
                device.ConnectionStatusChanged += OnConnectionStatusChanged;
                upNow = IsConnected(device);
            }

            if (upNow)
                LinkChanged?.Invoke(this, true);
        }

        /// <summary>Stops watching and releases the device handle.</summary>
        public void Stop()
        {
            lock (_lock)
            {
                _generation++;
                ReleaseLocked();
            }
        }

        public void Dispose() => Stop();

        private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(sender, _device))
                    return;
            }

            LinkChanged?.Invoke(this, IsConnected(sender));
        }

        private void ReleaseLocked()
        {
            var device = _device;
            _device = null;
            if (device == null)
                return;

            device.ConnectionStatusChanged -= OnConnectionStatusChanged;
            try
            {
                device.Dispose();
            }
            catch
            {
                // Already gone with the radio; nothing left to release.
            }
        }

        private static bool IsConnected(BluetoothLEDevice? device)
        {
            try
            {
                return device?.ConnectionStatus == BluetoothConnectionStatus.Connected;
            }
            catch
            {
                // The handle died with the radio (adapter reset).
                return false;
            }
        }
    }
}
