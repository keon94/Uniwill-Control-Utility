using System.Diagnostics;
using Serilog;
using OpenChassis.Platform.Devices;
using Windows.Devices.Bluetooth.Advertisement;

namespace OpenChassis.Vendors.Uniwill.Devices.Lct
{
    /// <summary>
    /// Bringing the link back: a few tries after it drops, then waiting for the cooler to
    /// advertise, and attaching to a link that Windows holds without OpenChassis.
    /// </summary>
    internal sealed partial class LctCooler
    {
        /// <summary>
        /// Exponential backoff delays for reconnect attempts.
        /// 2s, 5s, 10s, 15s, 20s, 30s, 30s, 60s, 60s, 60s.
        /// After exhausting all delays, the loop exits and restarts on next disconnect.
        /// </summary>
        private static readonly int[] ReconnectDelaysMs =
        {
            2000, 5000, 10000, 15000, 20000,
            30000, 30000, 60000, 60000, 60000
        };

        private CancellationTokenSource? _reconnectCts;
        private Thread? _reconnectThread;
        private readonly object _reconnectLock = new();
        private ManualResetEvent? _reconnectWakeEvent;
        private int _connectGeneration; // Incremented on user disconnect to invalidate stale attempts

        private readonly CoolerLinkWatch _linkWatch = new();
        private int _heldLinkAttempts; // per link-up episode; reset when the link drops or a connect succeeds

        /// <summary>Attach tries per link-up episode before OpenChassis waits for the link to drop.</summary>
        private const int MaxHeldLinkAttempts = 3;

        /// <summary>
        /// Pause after a failed connect before checking the link again: if this process was
        /// the one holding it, the cleanup lets it drop within this time and the cooler
        /// starts advertising, which the advertisement watcher handles instead.
        /// </summary>
        private static readonly TimeSpan HeldLinkRecheckDelay = TimeSpan.FromSeconds(5);

        private BluetoothLEAdvertisementWatcher? _pendingWatcher;
        private CancellationTokenSource? _pendingWatcherCts;
        private readonly object _pendingWatcherLock = new();
        private long _lastPendingWatcherAttemptTick; // Environment.TickCount64 of the last watcher-triggered connect
        private int _pendingWatcherConnectInProgress; // 0/1 — de-duplicates rapid advertisement events

        private static readonly long PendingWatcherAttemptCooldownMs = 30_000;
        private static readonly int PendingWatcherRearmDelayMs = 10_000;

        /// <summary>
        /// User-initiated disconnect. This prevents all auto-reconnect logic
        /// from firing until the user explicitly connects again.
        /// </summary>
        public void StopReconnecting()
        {
            _connectGeneration++; // Invalidate any in-flight reconnect
            _userDisconnected = true;
            StopReconnectLoop();
            StopPendingDeviceWatcher();
            _linkWatch.Stop();
        }

        /// <summary>
        /// Clears the user-disconnected flag. Called when the user initiates a new connect.
        /// </summary>
        private void ClearUserDisconnected()
        {
            _userDisconnected = false;
        }

        /// <summary>
        /// Starts a reconnect thread that runs exponential backoff attempts.
        /// </summary>
        private void StartReconnectLoop()
        {
            lock (_reconnectLock)
            {
                if (_reconnectCts != null)
                    return; // Already running

                _reconnectCts = new CancellationTokenSource();
                _reconnectWakeEvent = new ManualResetEvent(false);
                var token = _reconnectCts.Token;
                int generation = _connectGeneration;

                _reconnectThread = new Thread(() =>
                {
                    try
                    {
                        Debug.WriteLine($"[WaterCooler] Reconnect loop started (generation={generation}, {ReconnectDelaysMs.Length} delays)");

                        for (int i = 0; i < ReconnectDelaysMs.Length; i++)
                        {
                            if (token.IsCancellationRequested)
                            {
                                Debug.WriteLine("[WaterCooler] Reconnect loop cancelled");
                                return;
                            }

                            if (IsConnected || _userDisconnected)
                            {
                                Debug.WriteLine(
                                    "[WaterCooler] Reconnect loop stopping (already connected or user disconnected)");
                                return;
                            }

                            // Check if a newer generation has started a fresh reconnect
                            if (generation != _connectGeneration)
                            {
                                Debug.WriteLine(
                                    $"[WaterCooler] Reconnect loop stale (generation {generation} vs {_connectGeneration}), stopping");
                                return;
                            }

                            int delayMs = ReconnectDelaysMs[i];

                            Debug.WriteLine(
                                $"[WaterCooler] Waiting {delayMs}ms before reconnect attempt {i + 1}/{ReconnectDelaysMs.Length}");

                            var waitResult = WaitHandle.WaitAny(
                                new[] {
                                    _reconnectCts.Token.WaitHandle,
                                    _reconnectWakeEvent
                                },
                                delayMs);

                            if (waitResult == 0) // Cancelled
                            {
                                Debug.WriteLine("[WaterCooler] Reconnect loop cancelled during wait");
                                return;
                            }

                            // Clear wake event if triggered
                            if (waitResult == 1)
                                _reconnectWakeEvent.Reset();

                            // Attempt reconnect
                            try
                            {
                                Task.Run(async () =>
                                {
                                    bool ok = await ReconnectAsync();
                                    if (ok)
                                    {
                                        Debug.WriteLine(
                                            $"[WaterCooler] Reconnected on attempt {i + 1}");
                                    }
                                }).GetAwaiter().GetResult();
                            }
                            catch
                            {
                                // Non-critical: reconnect attempt failed, will retry
                            }
                        }

                        Debug.WriteLine(
                            "[WaterCooler] Reconnect loop exhausted all delays");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[WaterCooler] Reconnect loop error: {ex.Message}");
                    }
                })
                {
                    IsBackground = true,
                    Name = "WaterCoolerReconnectLoop"
                };
                _reconnectThread.Start();
            }
        }

        /// <summary>
        /// Stops the background reconnection loop.
        /// </summary>
        private void StopReconnectLoop()
        {
            lock (_reconnectLock)
            {
                try
                {
                    _reconnectCts?.Cancel();
                }
                catch { /* Non-critical */ }

                _reconnectThread?.Join(2000);

                _reconnectCts?.Dispose();
                _reconnectCts = null;
                _reconnectThread = null;
                _reconnectWakeEvent?.Dispose();
                _reconnectWakeEvent = null;
            }
        }

        /// <summary>
        /// Starts a persistent, passive BLE advertisement watcher that
        /// auto-connects the last known watercooler as soon as it advertises
        /// (e.g. the user powers it on after a failed startup connect). The
        /// watcher receives advertisements pushed by the OS BLE radio — no
        /// polling, no outbound probes. No-op when auto-connect is disabled,
        /// no device is known, or the user disconnected manually.
        /// </summary>
        private void StartPendingDeviceWatcher()
        {
            if (!IsPendingWatcherEligible())
                return;

            // A cooler whose link Windows already holds does not advertise, so the
            // advertisement watcher alone would wait for it forever. The link watch
            // covers that case (idempotent; it keeps running until a connect succeeds).
            if (ulong.TryParse(NormalizeAddress(_owner.LastAddress), out ulong address))
                _ = _linkWatch.StartAsync(address);

            lock (_pendingWatcherLock)
            {
                if (_pendingWatcherCts != null)
                    return; // Supervisor already running

                if (!IsPendingWatcherEligible())
                    return;

                var cts = new CancellationTokenSource();
                _pendingWatcherCts = cts;
                _ = RunPendingWatcherSupervisorAsync(cts);
            }
        }

        /// <summary>
        /// Stops the pending-device watcher and its supervisor (no re-arm).
        /// </summary>
        private void StopPendingDeviceWatcher()
        {
            CancellationTokenSource? cts;
            lock (_pendingWatcherLock)
            {
                cts = _pendingWatcherCts;
                _pendingWatcherCts = null;

                var watcher = _pendingWatcher;
                _pendingWatcher = null;
                if (watcher != null)
                {
                    try { watcher.Stop(); }
                    catch
                    {
                        // Non-critical: watcher stop failed during teardown
                    }
                }
            }

            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                    cts.Dispose();
                }
                catch
                {
                    // Already disposed by the supervisor's exit path
                }
            }
        }

        private bool IsPendingWatcherEligible() =>
            _owner.AutoConnect &&
            !string.IsNullOrEmpty(_owner.LastAddress) &&
            !_userDisconnected &&
            !IsConnected;

        /// <summary>
        /// Keeps a pending-device watcher alive: starts it, re-arms it when the
        /// OS stops it (e.g. Bluetooth radio off), and exits when the target
        /// handled a connect or conditions are no longer met.
        /// </summary>
        private async Task RunPendingWatcherSupervisorAsync(CancellationTokenSource cts)
        {
            var token = cts.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (!IsPendingWatcherEligible())
                        return;

                    var endedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var targetHandled = new[] { false };

                    var watcher = new BluetoothLEAdvertisementWatcher();
                    watcher.Received += (s, e) =>
                    {
                        if (!TryHandlePendingWatcherReceived(e.BluetoothAddress.ToString()))
                            return;

                        // The target advertised and the connect flow took over —
                        // end this watcher without re-arming.
                        targetHandled[0] = true;
                        try { watcher.Stop(); }
                        catch
                        {
                            // Non-critical: the connect flow also stops the watcher explicitly
                        }
                    };
                    // Radio loss (e.g. Bluetooth off) surfaces as Stopped in
                    // this WinRT projection — the supervisor re-arms on it.
                    watcher.Stopped += (s, e) => endedTcs.TrySetResult(targetHandled[0]);

                    // Cancellation (app exit / feature disable) must unblock the
                    // await on endedTcs even if Stop() was never delivered.
                    using var cancellationStop = token.Register(() =>
                    {
                        try { watcher.Stop(); }
                        catch
                        {
                            // Non-critical: watcher already gone
                        }
                    });

                    try
                    {
                        watcher.Start();
                    }
                    catch (Exception ex)
                    {
                        // Radio off/unavailable — retry after a delay.
                        Log.Information("[WaterCooler] Pending device watcher unavailable ({Error}), retrying", ex.Message);
                        await Task.Delay(PendingWatcherRearmDelayMs, token);
                        continue;
                    }

                    lock (_pendingWatcherLock)
                    {
                        if (token.IsCancellationRequested)
                        {
                            try { watcher.Stop(); }
                            catch
                            {
                                // Non-critical
                            }
                            return;
                        }
                        _pendingWatcher = watcher;
                    }
                    Log.Information("[WaterCooler] Pending device watcher active for {Address}", _owner.LastAddress);

                    await endedTcs.Task;

                    lock (_pendingWatcherLock)
                    {
                        if (ReferenceEquals(_pendingWatcher, watcher))
                            _pendingWatcher = null;
                    }

                    if (targetHandled[0] || token.IsCancellationRequested)
                        return;

                    // The watcher stopped on its own (e.g. radio off) — re-arm.
                    await Task.Delay(PendingWatcherRearmDelayMs, token);
                }
            }
            catch (OperationCanceledException)
            {
                // Shutdown requested — nothing to clean up here
            }
            finally
            {
                lock (_pendingWatcherLock)
                {
                    if (ReferenceEquals(_pendingWatcherCts, cts))
                    {
                        _pendingWatcherCts = null;
                        try { cts.Dispose(); }
                        catch
                        {
                            // Already disposed by StopPendingDeviceWatcher
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Handles an advertisement received by the pending-device watcher.
        /// Returns true when the target matched and the connect flow was
        /// launched (the watcher should then stop without re-arming).
        /// </summary>
        private bool TryHandlePendingWatcherReceived(string address)
        {
            var target = NormalizeAddress(_owner.LastAddress);
            if (target == null ||
                !string.Equals(NormalizeAddress(address), target, StringComparison.OrdinalIgnoreCase))
                return false;

            if (IsConnected || _userDisconnected || _isConnecting)
                return false;

            // Cooldown after a failed attempt — the device keeps advertising,
            // so without this we would hammer ConnectAsync on every
            // advertisement (~1/s) while it stays unreachable.
            if (Environment.TickCount64 - _lastPendingWatcherAttemptTick < PendingWatcherAttemptCooldownMs)
                return false;

            if (Interlocked.Exchange(ref _pendingWatcherConnectInProgress, 1) == 1)
                return false;

            _lastPendingWatcherAttemptTick = Environment.TickCount64;
            Log.Information("[WaterCooler] Watercooler {Address} advertising — connecting", target);
            _ = ConnectPendingDeviceAsync();
            return true;
        }

        /// <summary>
        /// Connects to the last known watercooler after the pending-device
        /// watcher saw it advertise. The scan gate is satisfied by the
        /// advertisement itself, so no discovery scan is needed.
        /// </summary>
        private async Task ConnectPendingDeviceAsync()
        {
            try
            {
                StopPendingDeviceWatcher();

                Debug.WriteLine("[WaterCooler] Watercooler detected — connecting...");
                if (_owner.LastAddress is { } address && await ConnectAsync(address))
                {
                    await _owner.RestoreAsync();
                    Debug.WriteLine("[WaterCooler] Auto-connected successfully");
                }
                else
                {
                    Debug.WriteLine("[WaterCooler] Watercooler detected — connection failed");
                    StartPendingDeviceWatcher();
                }
            }
            catch (Exception ex)
            {
                Log.Information("[WaterCooler] Pending device connect failed: {Error}", ex.Message);
                StartPendingDeviceWatcher();
            }
            finally
            {
                Interlocked.Exchange(ref _pendingWatcherConnectInProgress, 0);
            }
        }

        /// <summary>
        /// Windows' view of the cooler's link changed. Up with no OpenChassis session means the
        /// link is held without an owner here (field case: after an OpenChassis relaunch the
        /// cooler sat connected with OpenChassis never attaching, until Bluetooth was restarted
        /// by hand). Down starts a fresh episode: the cooler advertises again and gets
        /// new attach tries next time the link comes up.
        /// </summary>
        private void OnOsLinkChanged(object? sender, bool up)
        {
            if (!up)
            {
                Interlocked.Exchange(ref _heldLinkAttempts, 0);
                return;
            }

            TryAttachHeldLink();
        }

        /// <summary>
        /// Attaches to a link Windows holds while OpenChassis has no session, a bounded number of
        /// times per link-up episode. Each failed try releases everything it opened, so if
        /// this process was the one holding the link it now drops and the cooler advertises.
        /// </summary>
        private void TryAttachHeldLink()
        {
            if (!_linkWatch.IsLinkUp || !IsPendingWatcherEligible() || _isConnecting)
                return;

            if (Interlocked.Exchange(ref _pendingWatcherConnectInProgress, 1) == 1)
                return;

            int attempt = Interlocked.Increment(ref _heldLinkAttempts);
            if (attempt > MaxHeldLinkAttempts)
            {
                Interlocked.Exchange(ref _pendingWatcherConnectInProgress, 0);
                if (attempt == MaxHeldLinkAttempts + 1)
                {
                    Log.Warning("[WaterCooler] Windows holds the cooler's link but {Tries} attach tries failed; " +
                        "waiting for the link to drop, then the cooler's advertising reconnects it", MaxHeldLinkAttempts);
                }
                return;
            }

            Log.Warning("[WaterCooler] Windows holds the cooler's link but OpenChassis has no session; attaching (try {Attempt}/{Max})",
                attempt, MaxHeldLinkAttempts);
            _ = ConnectPendingDeviceAsync();
        }

        /// <summary>
        /// After a failed connect, looks at the link once more when it has had time to
        /// drop. A link still up then is held elsewhere and gets the next attach try; the
        /// link watch raises no new event for a link that simply stays up.
        /// </summary>
        private void ScheduleHeldLinkRecheck()
        {
            if (!IsPendingWatcherEligible())
                return;

            _ = Task.Delay(HeldLinkRecheckDelay).ContinueWith(
                _ => TryAttachHeldLink(), TaskScheduler.Default);
        }

        /// <summary>
        /// Attempts to auto-connect to the last known device on startup.
        /// The connect is gated on BLE advertising: a powered-off cooler that is
        /// still in the Windows BLE cache would make FromBluetoothAddressAsync
        /// stall for a long time before failing, which used to hang startup.
        /// If the device does not advertise within the scan window (its radio
        /// may still be powering on after cold boot), one more scan is given
        /// before giving up. Background reconnect handles the device turning
        /// on later.
        /// </summary>
        public async Task<bool> ReconnectAsync()
        {
            if (IsConnected)
                return true;

            if (!_owner.AutoConnect || string.IsNullOrEmpty(_owner.LastAddress))
                return false;

            Debug.WriteLine("[WaterCooler] Attempting auto-connect...");

            // LCT coolers advertise on a short interval, so a 5s scan reliably
            // catches a powered-on device.
            bool advertising = await ScanForTargetAsync(5000, _owner.LastAddress);

            if (!advertising)
            {
                // The cooler's BLE radio may still be starting up after cold boot.
                // Give it one more chance before giving up.
                await Task.Delay(3000);
                Debug.WriteLine("[WaterCooler] Auto-connect: cooler not advertising yet, trying again...");
                advertising = await ScanForTargetAsync(5000, _owner.LastAddress);
            }

            bool connected = false;
            if (advertising)
            {
                // The device is actively advertising, so the attempt succeeds or
                // fails quickly — no stall on a stale cache entry. A THROW from the
                // last attempt must not skip the watcher start below, so it is caught
                // here and treated as a failed connect.
                try
                {
                    connected = await ConnectAsync(_owner.LastAddress);
                }
                catch (Exception ex)
                {
                    Log.Warning("[WaterCooler] Auto-connect scan found the device but ConnectAsync threw: {Message}", ex.Message);
                    connected = false;
                }
            }

            if (connected)
            {
                await _owner.RestoreAsync();
                Debug.WriteLine("[WaterCooler] Auto-connected successfully");
            }
            else
            {
                Debug.WriteLine("[WaterCooler] Auto-connect failed: " + (advertising ? "connection error" : "not found"));

                // Nothing connected — keep a passive advertisement watcher
                // running so the cooler connects automatically when it is
                // powered on later.
                StartPendingDeviceWatcher();
            }

            return connected;
        }

        /// <summary>
        /// Scans for a specific device's advertisement. Returns false when the
        /// scan times out or fails — a blind FromBluetoothAddressAsync to a
        /// stale cache entry would stall startup, so callers must gate any
        /// connect on this result.
        /// </summary>
        private async Task<bool> ScanForTargetAsync(int timeoutMs, string targetAddress)
        {
            try
            {
                var target = NormalizeAddress(targetAddress);
                var devices = await FindAsync(timeoutMs, targetAddress);
                return devices.Any(d =>
                    string.Equals(NormalizeAddress(d.Address), target, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                // Non-critical: scan failed (e.g. Bluetooth radio off).
                // Treat as not advertising rather than attempting a blind connect.
                return false;
            }
        }

        /// <summary>
        /// The scan gates the connect here too: opening a cooler that is off but still in the
        /// Windows cache can stall for a long time.
        /// </summary>
        public async Task<bool> ConnectAnyAsync()
        {
            if (IsConnected)
                return true;

            ClearUserDisconnected(); // asking for a connection ends an earlier disconnect by hand
            Debug.WriteLine("[WaterCooler] Scanning for LCT coolers...");

            WaterCoolerDeviceInfo? cooler = null;
            try
            {
                List<WaterCoolerDeviceInfo> found = await FindAsync(10000, _owner.LastAddress);
                cooler = found.Find(d => SameAddress(d.Address, _owner.LastAddress)) ?? found.FirstOrDefault();
            }
            catch
            {
                // Bluetooth is off: nothing to connect to
            }

            if (cooler is not null)
            {
                Debug.WriteLine($"[WaterCooler] Found {cooler.Name} — connecting...");
                if (await ConnectAsync(cooler.Address))
                    return true;
            }

            StartPendingDeviceWatcher();
            return false;
        }
    }
}
