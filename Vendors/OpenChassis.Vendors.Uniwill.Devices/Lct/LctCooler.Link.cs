using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices.WindowsRuntime;
using Serilog;
using OpenChassis.Platform.Devices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace OpenChassis.Vendors.Uniwill.Devices.Lct
{
    /// <summary>Opening, closing and losing the link.</summary>
    internal sealed partial class LctCooler
    {
        private BluetoothLEDevice? _device;
        private GattSession? _gattSession;
        private GattCharacteristic? _txCharacteristic;
        private GattCharacteristic? _rxCharacteristic;

        // Track when the OS-level GATT session actually closes.
        // Windows BLE is reference-counted — disposing our GattSession doesn't guarantee
        // immediate teardown if other processes hold references. We need to wait for
        // SessionStatus == Closed before reconnecting, otherwise we get a zombie link.
        private TaskCompletionSource<bool>? _sessionClosedTcs;

        /// <summary>Deadline for one GATT step (open device, open session, read characteristics, write CCCD).</summary>
        private static readonly TimeSpan BleStepTimeout = TimeSpan.FromSeconds(10);

        /// <summary>Deadline for service discovery, which may go to the device when the cache is cold.</summary>
        private static readonly TimeSpan DiscoveryTimeout = TimeSpan.FromSeconds(20);

        /// <summary>Deadline for each teardown write; the link may already be dead.</summary>
        private static readonly TimeSpan TeardownStepTimeout = TimeSpan.FromSeconds(3);

        /// <summary>
        /// GATT services this connection opened. Windows keeps the radio link up while any
        /// service handle is open, so a failed connect must close exactly these.
        /// </summary>
        private readonly List<GattDeviceService> _openServices = new();

        private bool _userDisconnected;
        private int _isDisconnectingInt; // 0 = not disconnecting, 1 = in progress (for Interlocked.Exchange)
        private volatile bool _isConnecting; // True while a connect holds _connectGate — prevents GATT callback from triggering cleanup

        /// <summary>
        /// One connect at a time. The reconnect loop, the advertisement watcher, the link
        /// watch and the page can all ask at once; two interleaved connects would each
        /// open a GattSession and leave one holding the link with no owner.
        /// </summary>
        private readonly SemaphoreSlim _connectGate = new(1, 1);
        private static readonly TimeSpan ConnectGateTimeout = TimeSpan.FromSeconds(90);

        public event EventHandler<bool>? ConnectionChanged;

        public bool IsConnected => _device != null && _txCharacteristic != null;

        public string DeviceName { get; private set; } = string.Empty;
        public async Task<List<WaterCoolerDeviceInfo>> FindAsync(int timeoutMs, string? targetAddress = null)
        {
            var devices = new List<WaterCoolerDeviceInfo>();
            var foundAddresses = new HashSet<string>();
            var completed = new TaskCompletionSource<bool>();
            var target = NormalizeAddress(targetAddress);

            var watcher = new BluetoothLEAdvertisementWatcher();
            watcher.Received += (s, e) =>
            {
                var name = e.Advertisement.LocalName;
                if (string.IsNullOrEmpty(name)) return;

                // Match known LCT watercooler device names
                if (name.Contains("lct", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("be quiet!", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("oasis", StringComparison.OrdinalIgnoreCase))
                {
                    var address = e.BluetoothAddress.ToString();
                    lock (devices)
                    {
                        if (foundAddresses.Add(address))
                        {
                            devices.Add(new WaterCoolerDeviceInfo
                            {
                                Address = address,
                                Name = name,
                                Rssi = e.RawSignalStrengthInDBm
                            });
                        }

                        // Without a target, stop on the first LCT device (the
                        // caller can re-scan for more results). With a target,
                        // only that device ends the scan early — a different
                        // cooler advertising first must not mask the target.
                        bool isTarget = target != null &&
                            string.Equals(NormalizeAddress(address), target, StringComparison.OrdinalIgnoreCase);
                        if (target == null || isTarget)
                        {
                            watcher.Stop();
                            completed.TrySetResult(true);
                        }
                    }
                }
            };

            watcher.Start();

            // Wait for either a device to be found (watcher.Stop above) or the timeout.
            await Task.WhenAny(
                completed.Task,
                Task.Delay(timeoutMs));

            watcher.Stop();

            // Deduplicate by address
            return devices.DistinctBy(d => d.Address).ToList();
        }

        /// <summary>
        /// Normalizes a BLE address for comparison (strips colons; the Windows
        /// BLE stack reports "aabbccddeeff" while saved addresses may use "AA:BB:..").
        /// </summary>
        private static string? NormalizeAddress(string? address) =>
            string.IsNullOrEmpty(address) ? null : address.Replace(":", "");

        /// <summary>
        /// Detects the LCT hardware model from a BLE advertising name.
        /// Returns "LCT22002", "LCT21001", or null if unknown.
        /// </summary>
        private static string? DetectModelFromBleName(string bleName)
        {
            if (string.IsNullOrEmpty(bleName))
                return null;

            string upper = bleName.ToUpperInvariant();

            if (upper.Contains("22002"))
                return "LCT22002";

            if (upper.Contains("21001"))
                return "LCT21001";

            return null;
        }

        /// <summary>
        /// Resolves a human-readable cooler brand name from the laptop chassis WMI data.
        /// Returns "XMG Oasis", "TUXEDO Aquaris", "PC Specialist", "Eluktronics", or "LCT HydroUI".
        /// </summary>
        private static string DetectChassisBrand()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("root\\CIMV2", "SELECT * FROM Win32_ComputerSystem");

                foreach (ManagementBaseObject obj in searcher.Get())
                {
                    var manufacturer = obj["Manufacturer"]?.ToString() ?? "";
                    var model = obj["Model"]?.ToString() ?? "";
                    var productName = obj["Name"]?.ToString() ?? "";

                    var combined = (manufacturer + " " + model + " " + productName).ToLowerInvariant();

                    if (combined.Contains("xmg") || combined.Contains("schenker"))
                        return "XMG Oasis";

                    if (combined.Contains("tuxedo") || combined.Contains("aquaris"))
                        return "TUXEDO Aquaris";

                    if (combined.Contains("specialist"))
                        return "PC Specialist";

                    if (combined.Contains("eluktronics"))
                        return "Eluktronics";
                }
            }
            catch
            {
                // WMI not available
            }

            return "LCT HydroUI";
        }

        /// <summary>
        /// Builds a human-readable device name from the BLE name and chassis brand.
        /// Examples: "XMG Oasis Mk2", "TUXEDO Aquaris Mk1", "LCT HydroUI"
        /// </summary>
        private static string ResolveDeviceName(string bleName)
        {
            string? model = DetectModelFromBleName(bleName);
            string brand = DetectChassisBrand();

            if (model == "LCT22002")
                return $"{brand} Mk2";

            if (model == "LCT21001")
                return $"{brand} Mk1";

            // Unknown model — show brand with raw BLE name
            if (!string.IsNullOrEmpty(bleName) && bleName != brand)
                return $"{brand} ({bleName})";

            return brand;
        }

        /// <summary>
        /// Connects to a BLE device and prepares the TX characteristic.
        /// On reconnect, verifies the previous connection is truly dead before creating a new one —
        /// Windows BLE keeps zombie connections alive if we don't wait for full teardown.
        /// </summary>
        public async Task<bool> ConnectAsync(string deviceAddress)
        {
            bool connected = false;
            if (!await _connectGate.WaitAsync(ConnectGateTimeout))
            {
                Log.Warning("[WaterCooler] Connect skipped: another connect has held the gate for {Seconds} s",
                    ConnectGateTimeout.TotalSeconds);
                return false;
            }

            _isConnecting = true;
            try
            {
                // A connect that waited may find the same cooler already connected by the
                // one before it (reconnect loop and watcher firing together).
                if (IsConnected && SameAddress(deviceAddress, _owner.LastAddress))
                    return connected = true;

                connected = await ConnectAsyncCore(deviceAddress);
                return connected;
            }
            finally
            {
                _isConnecting = false;
                _connectGate.Release();

                if (connected)
                    Interlocked.Exchange(ref _heldLinkAttempts, 0);
                else
                    ScheduleHeldLinkRecheck();
            }
        }

        private static bool SameAddress(string? a, string? b) =>
            string.Equals(NormalizeAddress(a), NormalizeAddress(b), StringComparison.OrdinalIgnoreCase);

        private async Task<bool> ConnectAsyncCore(string deviceAddress)
        {
            ClearUserDisconnected();
            // Limited attempts for pre-loading auto-connect. Background reconnect
            // loops handle retries later if the device appears after startup.
            const int maxRetries = 2;

            // If somehow still connected, disconnect first to avoid stacking connections.
            // Windows BLE creates a NEW connection handle per FromBluetoothAddressAsync call —
            // if the old one is still alive (zombie), we end up with TWO active links and can't
            /// cleanly disconnect either because disposing only releases OUR reference.
            if (_device != null)
            {
                Debug.WriteLine("[WaterCooler] Device handle exists before connect — forcing cleanup first");
                await DisconnectAsync();
                await Task.Delay(500);
            }

            ulong bluetoothAddress = ulong.Parse(deviceAddress.Replace(":", ""));

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    // Every GATT step has a deadline (BleStep): a step that never returns
                    // would keep this session, and with it the cooler's link, open with
                    // no owner, and the cooler stops advertising while it is connected.
                    var device = await BleStep.RunAsync(
                        ct => BluetoothLEDevice.FromBluetoothAddressAsync(bluetoothAddress).AsTask(ct),
                        BleStepTimeout, "Opening the cooler");
                    _device = device;
                    if (device == null)
                    {
                        Log.Warning("[WaterCooler] Connect attempt {Attempt}: FromBluetoothAddressAsync returned null for {Address}",
                            attempt, deviceAddress);
                        return false;
                    }

                    Log.Information("[WaterCooler] Connect attempt {Attempt}: device acquired, Windows reports the link {Status}",
                        attempt, device.ConnectionStatus);

                    // Create a GattSession for explicit connection lifecycle control.
                    _gattSession = await BleStep.RunAsync(
                        ct => GattSession.FromDeviceIdAsync(BluetoothDeviceId.FromId(device.DeviceId)).AsTask(ct),
                        BleStepTimeout, "Opening the GATT session");

                    // MaintainConnection=true is what asks Windows to hold — and INITIATE —
                    // the BLE link. After hibernation resume the cooler advertises but is NOT
                    // OS-connected (wake does not always re-establish the link), so without
                    // this the GATT discovery below throws and reconnect fails forever until
                    // the user power-cycles the cooler. DisconnectAsync flips it back to false
                    // to tear the link down.
                    try
                    {
                        if (_gattSession.CanMaintainConnection)
                            _gattSession.MaintainConnection = true;
                    }
                    catch
                    {
                        // Some stacks report CanMaintainConnection=false; discovery proceeds.
                    }

                    // Track when the OS-level session actually closes (not just our reference).
                    _sessionClosedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _gattSession.SessionStatusChanged += OnGattSessionStatusChanged;

                    // Discover the UART service. Each service handle opened here is kept in
                    // _openServices so a failed connect can close it (an open handle keeps the link up).
                    var services = await BleStep.RunAsync(
                        ct => device.GetGattServicesForUuidAsync(LctProtocol.UartService).AsTask(ct),
                        DiscoveryTimeout, "Finding the UART service");
                    if (services.Status != GattCommunicationStatus.Success)
                        Log.Warning("[WaterCooler] Connect attempt {Attempt}: UART service discovery returned {Status}",
                            attempt, services.Status);
                    _openServices.AddRange(services.Services);

                    foreach (var deviceService in services.Services)
                    {
                        // Find TX characteristic (write commands to device)
                        var txResults = await BleStep.RunAsync(
                            ct => deviceService.GetCharacteristicsForUuidAsync(LctProtocol.UartWrite).AsTask(ct),
                            BleStepTimeout, "Finding the TX characteristic");

                        foreach (var characteristic in txResults.Characteristics)
                        {
                            if ((characteristic.CharacteristicProperties & GattCharacteristicProperties.Write) != 0)
                            {
                                _txCharacteristic = characteristic;
                                break;
                            }
                        }

                        // Find RX characteristic (read notifications from device)
                        var rxResults = await BleStep.RunAsync(
                            ct => deviceService.GetCharacteristicsForUuidAsync(LctProtocol.UartNotify).AsTask(ct),
                            BleStepTimeout, "Finding the RX characteristic");

                        foreach (var characteristic in rxResults.Characteristics)
                        {
                            if ((characteristic.CharacteristicProperties & GattCharacteristicProperties.Notify) != 0)
                            {
                                _rxCharacteristic = characteristic;
                                var status = await BleStep.RunAsync(
                                    ct => characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                                        GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(ct),
                                    BleStepTimeout, "Subscribing to cooler notifications");
                                if (status == GattCommunicationStatus.Success)
                                    _rxCharacteristic.ValueChanged += OnRxValueChanged;
                                break;
                            }
                        }
                    }

                    if (_txCharacteristic != null)
                    {
                        // Resolve and store the human-readable device name
                        DeviceName = ResolveDeviceName(device.Name ?? string.Empty);

                        // Store last connected device for auto-connect
                        _owner.Remember(deviceAddress);

                        // Stop any background reconnection mechanisms — we're connected now.
                        StopReconnectLoop();
                        StopPendingDeviceWatcher();
                        _linkWatch.Stop();

                        StartListening();

                        ConnectionChanged?.Invoke(this, true);
                        return true;
                    }

                    // Clean up if we got here (device opened but no TX characteristic)
                    Log.Warning("[WaterCooler] Connect attempt {Attempt}: device opened (ConnectionStatus={Status}) but no TX characteristic found",
                        attempt, device.ConnectionStatus);
                    await CleanupAfterFailedConnectAsync();
                    return false;
                }
                catch (Exception ex)
                {
                    Log.Warning("[WaterCooler] Connect attempt {Attempt}/{MaxRetries} failed: {Message}",
                        attempt, maxRetries, ex.Message);

                    // Always release what this attempt opened, the last attempt too: a
                    // half-open session left behind keeps the link up with no owner.
                    await CleanupAfterFailedConnectAsync();

                    if (attempt == maxRetries)
                    {
                        Debug.WriteLine($"[WaterCooler] Connection failed ({ex.Message})");
                        return false;
                    }

                    Debug.WriteLine($"[WaterCooler] Connection attempt {attempt} failed ({ex.Message}), retrying...");
                    await Task.Delay(1000);
                }
            }

            return false;
        }

        /// <summary>
        /// Closes the GATT service handles this connection opened. Windows keeps the
        /// radio link up while any of them is open.
        /// </summary>
        private void ReleaseOpenServices()
        {
            foreach (var service in _openServices)
            {
                try { service.Dispose(); }
                catch
                {
                    // Already closed with the link
                }
            }
            _openServices.Clear();
        }

        /// <summary>
        /// Cleans up all BLE resources after a failed connect attempt.
        /// Centralized to avoid code duplication and ensure consistent cleanup order.
        /// </summary>
        private async Task CleanupAfterFailedConnectAsync()
        {
            // Unsubscribe RX if it was set up
            if (_rxCharacteristic != null)
            {
                var rx = _rxCharacteristic;
                rx.ValueChanged -= OnRxValueChanged;
                try
                {
                    await BleStep.RunAsync(
                        ct => rx.WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.None).AsTask(ct),
                        TeardownStepTimeout, "Unsubscribing from cooler notifications");
                }
                catch
                {
                    // Unsubscribe failed during cleanup; continue disposing remaining resources
                }
                _rxCharacteristic = null;
            }

            // Close the service handles: any one left open keeps the radio link up.
            ReleaseOpenServices();

            // Dispose GattSession and wait for radio link to close
            if (_gattSession != null)
            {
                _gattSession.SessionStatusChanged -= OnGattSessionStatusChanged;
                var staleSession = _gattSession;
                _gattSession = null;
                try
                {
                    // MaintainConnection=true asks Windows to hold the link; drop that
                    // request before disposing, the same way DisconnectAsync does.
                    if (staleSession.CanMaintainConnection)
                        staleSession.MaintainConnection = false;
                }
                catch
                {
                    // Session already closed; dispose below still releases it
                }
                try { staleSession.Dispose(); }
                catch
                {
                    // Stale session dispose failed; harmless during cleanup
                }
                await WaitForSessionClosedAsync(2000);
            }
            _sessionClosedTcs = null;

            // Dispose device
            if (_device != null)
            {
                var staleDevice = _device;
                _device = null;
                staleDevice.Dispose();
            }

            _txCharacteristic = null;
        }

        /// <summary>
        /// Disconnects from the current device cleanly.
        /// Strategy: close ALL GATT services, dispose session + device, then force Windows to release
        /// the radio link by closing the device at every level — matching what happens on app shutdown.
        /// </summary>
        public async Task DisconnectAsync()
        {
            // Prevent concurrent disconnect calls (e.g., user click + GATT session callback).
            if (Interlocked.Exchange(ref _isDisconnectingInt, 1) == 1)
            {
                Debug.WriteLine("[WaterCooler] DisconnectAsync already in progress — skipping");
                return;
            }

            try
            {
                await DisconnectCoreAsync();
            }
            finally
            {
                // Allow future disconnect calls even when teardown threw: a flag stuck at 1
                // would skip every later disconnect, and with it the reconnect start.
                _isDisconnectingInt = 0;
            }
        }

        private async Task DisconnectCoreAsync()
        {
            Debug.WriteLine("[WaterCooler] DisconnectAsync called");

            // Each teardown write has a deadline: after a radio or driver reset the link
            // can be dead, and an unanswered write would stall the reconnect behind it.

            // --- Step 1: Stop the outputs. Without a response: the cooler may already be going down. ---
            if (_txCharacteristic != null)
            {
                try
                {
                    await BleStep.RunAsync(
                        _ => WriteAsync(LctProtocol.Sleep(), GattWriteOption.WriteWithoutResponse),
                        TeardownStepTimeout, "Sending the cooler reset");
                    await Task.Delay(500);
                }
                catch (Exception ex) { Debug.WriteLine($"[WaterCooler] Reset command failed: {ex.Message}"); }
            }

            // --- Step 2: Unsubscribe from RX notifications ---
            if (_rxCharacteristic != null)
            {
                var rx = _rxCharacteristic;
                rx.ValueChanged -= OnRxValueChanged;
                try
                {
                    await BleStep.RunAsync(
                        ct => rx.WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.None).AsTask(ct),
                        TeardownStepTimeout, "Unsubscribing from cooler notifications");
                }
                catch (Exception ex) { Debug.WriteLine($"[WaterCooler] CCCD disable failed: {ex.Message}"); }
            }

            // --- Step 3: Close ALL discovered GATT services to force radio teardown ---
            // This is the critical step that DisconnectAsync was missing.
            // Disposing BluetoothLEDevice only releases OUR reference — Windows keeps the
            // underlying connection alive if any GattDeviceService handles are still open.
            // Closing them explicitly forces the OS to tear down the BLE link NOW, not on process exit.
            // The handles this connection opened are closed first; the full list then
            // catches any other service object that was handed out.
            ReleaseOpenServices();
            var deviceForServices = _device;
            if (deviceForServices != null)
            {
                try
                {
                    var services = await BleStep.RunAsync(
                        ct => deviceForServices.GetGattServicesAsync(BluetoothCacheMode.Cached).AsTask(ct),
                        TeardownStepTimeout, "Listing GATT services to close");
                    foreach (var service in services.Services)
                    {
                        Debug.WriteLine($"[WaterCooler] Closing GATT service {service.Uuid}");
                        service.Dispose(); // Explicitly close each service handle
                    }
                }
                catch (Exception ex) { Debug.WriteLine($"[WaterCooler] Service cleanup error: {ex.Message}"); }
            }

            await Task.Delay(300); // Let the OS process service closures

            // --- Step 4: Dispose GattSession and wait for radio link to close ---
            if (_gattSession != null)
            {
                _gattSession.SessionStatusChanged -= OnGattSessionStatusChanged;
                var sessionToDispose = _gattSession;
                _gattSession = null;
                try
                {
                    if (sessionToDispose.CanMaintainConnection)
                        sessionToDispose.MaintainConnection = false;
                }
                catch
                {
                    // Failed to disable MaintainConnection flag; dispose proceeds anyway
                }
                sessionToDispose.Dispose();

                // Wait for the OS-level radio link to actually close.
                bool closed = await WaitForSessionClosedAsync(timeoutMs: 3000);
                if (!closed)
                    Debug.WriteLine("[WaterCooler] WARNING: Session did not close within timeout");
            }
            _sessionClosedTcs = null;

            // --- Step 5: Dispose the device handle ---
            if (_device != null)
            {
                var deviceToDispose = _device;
                _device = null;
                deviceToDispose.Dispose();
            }

            // Clear all characteristic references
            _rxCharacteristic = null;
            _txCharacteristic = null;
            DeviceName = string.Empty;
            FirmwareVersion = null;
            Flow = FlowStatus.Off;
            StopMeter();

            try
            {
                ConnectionChanged?.Invoke(this, false);
            }
            catch (Exception ex)
            {
                // A failing subscriber must not cost the reconnect below.
                Log.Warning("[WaterCooler] A disconnect subscriber failed: {Error}", ex.Message);
            }

            // Start background reconnection loop if this wasn't a user-initiated disconnect.
            // This handles cases where the BLE link drops unexpectedly (e.g., Bluetooth
            // off→on, device goes out of range then returns). The pending-device
            // watcher complements the bounded reconnect loop: it keeps listening
            // indefinitely, so a cooler that is powered on much later still
            // auto-connects.
            if (!_userDisconnected && _owner.AutoConnect)
            {
                _connectGeneration++; // Invalidate any in-flight connection attempt
                StartReconnectLoop();
                StartPendingDeviceWatcher();
            }
        }

        /// <summary>
        /// Fires when the OS-level GATT session status changes.
        /// We use this to know when the radio link truly closes before reconnecting.
        /// When the session closes unexpectedly (BLE drops while the user is on another
        /// page), this triggers cleanup and starts the background reconnect loop so the
        /// user sees the correct state on next navigation to the Hydro UI page.
        /// </summary>
        private void OnGattSessionStatusChanged(GattSession sender, GattSessionStatusChangedEventArgs args)
        {
            Debug.WriteLine($"[WaterCooler] GattSession status: {args.Status}");

            if (args.Status == GattSessionStatus.Closed && _sessionClosedTcs != null)
            {
                // Signal that the OS-level session has truly closed.
                _sessionClosedTcs.TrySetResult(true);
            }

            if (args.Status == GattSessionStatus.Closed)
            {
                // If we still hold a device AND tx characteristic reference, and we're NOT
                // in the middle of ConnectAsync or DisconnectAsync, this is an unexpected
                // disconnect (e.g., BLE radio dropped the link while user was on another page).
                // A Closed event during ConnectAsync is part of normal session lifecycle.
                // A Closed event during DisconnectAsync is expected (we're disposing the session).
                bool isConnected = _device != null && _txCharacteristic != null;
                bool isConnecting = _isConnecting;
                bool isDisconnecting = _isDisconnectingInt == 1;
                if (isConnected && !isConnecting && !isDisconnecting)
                {
                    Debug.WriteLine("[WaterCooler] Unexpected GATT session close — cleaning up and reconnecting");
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await DisconnectAsync();
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[WaterCooler] Unexpected disconnect cleanup failed: {ex.Message}");
                        }
                    });
                }
            }
        }

        /// <summary>
        /// Waits for the current GATT session to actually close at the OS level, with a timeout.
        /// Returns true if it closed within the timeout; false otherwise (zombie link likely).
        /// </summary>
        private async Task<bool> WaitForSessionClosedAsync(int timeoutMs = 3000)
        {
            if (_sessionClosedTcs == null || _sessionClosedTcs.Task.IsCompleted)
                return true; // No active session to wait for

            try
            {
                using var cts = new CancellationTokenSource(timeoutMs);
                cts.Token.Register(() => _sessionClosedTcs?.TrySetResult(false));
                return await _sessionClosedTcs.Task.WaitAsync(cts.Token);
            }
            catch (TaskCanceledException)
            {
                Debug.WriteLine("[WaterCooler] Session close timed out — zombie link likely");
                return false;
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine("[WaterCooler] Session close timed out — zombie link likely");
                return false;
            }
        }

        public void Dispose()
        {
            StopReconnectLoop();
            StopPendingDeviceWatcher();
            _linkWatch.LinkChanged -= OnOsLinkChanged;
            _linkWatch.Dispose();

            // Fire-and-forget disconnect to avoid deadlock on UI thread
            _ = DisconnectAsync().ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    try { t.Exception?.Flatten().GetBaseException(); }
                    catch
                    {
                        // Non-critical: failed to inspect exception during fire-and-forget disconnect
                    }
                }
            }, TaskContinuationOptions.OnlyOnFaulted);

            // Synchronous fallback cleanup in case async disconnect doesn't complete
            try { _gattSession?.Dispose(); }
            catch
            {
                // GATT session dispose failed; harmless during Dispose
            }
            try { _device?.Dispose(); }
            catch
            {
                // Device dispose failed; harmless during Dispose
            }

            GC.SuppressFinalize(this);
        }

        private void OnRxValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args) =>
            OnReceived(args.CharacteristicValue.ToArray());

        /// <summary>False without a link, and when the cooler did not take it.</summary>
        private async Task<bool> WriteAsync(byte[] data, GattWriteOption option)
        {
            if (_txCharacteristic is not { } tx)
                return false;
            return await tx.WriteValueAsync(data.AsBuffer(), option) == GattCommunicationStatus.Success;
        }
    }
}
