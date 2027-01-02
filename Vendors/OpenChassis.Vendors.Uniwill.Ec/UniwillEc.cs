using System.ComponentModel;
using System.Diagnostics;
using Serilog;
using OpenChassis.Core.Ec;
using OpenChassis.Hardware.Ec;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    /// <summary>
    /// The embedded controller of Uniwill's laptops, through the UWACPIDriver.sys kernel driver
    /// (ACPI device INOU0000, installed with the maker's control center). Loaded only by the
    /// engine service.
    ///
    /// Register addresses and values come from the generated map (EcVault), encodings from the
    /// codecs in OpenChassis.Core, and bytes move through <see cref="IEcTransport"/>. What is left here
    /// is the order of things: the activation handshake, tables before enables, the delays the
    /// firmware needs, and one lock around it all. The other parts of this class hold one topic each.
    /// </summary>
    public sealed partial class UniwillEc : ILaptopEc
    {
        private readonly IEcTransport _transport;
        private readonly EcPlatform _platform;
        private bool _initialized;
        private bool _disposed;
        private bool _turboActive;
        private bool _ecHandshakeDone;

        // Puts back what ran the fans (a curve, or the firmware) after a repeated handshake, which
        // leaves its own default tables on them. Null while something else drives them.
        private Action? _restoreFans;
        private readonly object _lock = new();

        // Saved state for turbo toggle restore
        private byte[] _savedCpuDuty = Array.Empty<byte>();
        private byte[] _savedGpuDuty = Array.Empty<byte>();
        private byte _savedManualFanCtrl;
        private byte _savedApOem6;
        private byte _savedUfCtrl;

        // 0x0744 as found before our first cTGP write, so Deactivate can undo rather
        // than write a guessed wattage base.
        private int? _ctgpOffsetBeforeActivation;

        // 6ms delay between EC operations (from uniwill-laptop-driver UNIWILL_EC_DELAY_US)
        private const int EcDelayMs = 6;

        /// <summary>
        /// Creates an EC engine over a transport, for one CPU family.
        /// </summary>
        /// <param name="transport">Byte-level register transport (the driver, or a fake in tests).</param>
        /// <param name="platform">
        /// CPU family, resolved from hardware by the host. It selects the register
        /// encodings that differ by platform (the GPU MUX bytes), so the codecs stay
        /// pure functions of their arguments instead of reading global CPU detection.
        /// </param>
        public UniwillEc(IEcTransport transport, EcPlatform platform)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _platform = platform;
        }

        /// <summary>The CPU family this engine encodes writes for.</summary>
        public EcPlatform Platform => _platform;

        /// <summary>
        /// Opens a handle to \\.\ACPIDriver.
        /// Returns true if the driver is accessible and the EC responds.
        /// </summary>
        public bool Open()
        {
            if (_initialized)
                return true;

            lock (_lock)
            {
                if (_initialized)
                    return true;

                try
                {
                    _transport.Open();

                    // Test EC access by reading the PROJECT_ID register
                    byte projectId = ReadECInternal(REG_PROJECT_ID);
                    DebugLog($"UniwillEc: Initialized successfully. PROJECT_ID = 0x{projectId:X2}");
                    _initialized = true;
                    return true;
                }
                catch (Win32Exception ex)
                {
                    DebugLog($"[ERROR] UniwillEc: Cannot open the EC device (error {ex.NativeErrorCode}). " +
                        "Is UWACPIDriver.sys installed and running?");
                    return false;
                }
                catch (Exception ex)
                {
                    DebugLog($"[ERROR] UniwillEc: Failed to initialize EC access: {ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>Reopens the transport handle after a failed transfer.</summary>
        private void TryReconnect()
        {
            _transport.Reconnect();
        }

        /// <summary>
        /// Default OEM fan curves (captured from MechControl Frida trace of GCUService startup).
        /// The EC expects these during the init handshake (step 5) before it will accept
        /// custom tables. Without writing these first, the EC may reject subsequent table writes.
        /// </summary>
        private static readonly byte[] DefaultCpuTempUp =
            { 48, 52, 56, 60, 64, 68, 72, 76, 80, 85, 255, 255, 255, 255, 255, 255 };
        private static readonly byte[] DefaultCpuTempDown =
            { 0, 46, 50, 54, 58, 62, 66, 70, 74, 78, 82, 255, 255, 255, 255, 255 };
        private static readonly byte[] DefaultCpuDuty =
            { 0, 64, 70, 80, 100, 110, 120, 140, 160, 180, 180, 180, 180, 180, 180, 180 };
        private static readonly byte[] DefaultGpuTempUp =
            { 46, 50, 54, 58, 62, 66, 70, 74, 78, 81, 255, 255, 255, 255, 255, 255 };
        private static readonly byte[] DefaultGpuTempDown =
            { 0, 44, 48, 52, 56, 60, 64, 68, 72, 76, 80, 255, 255, 255, 255, 255 };
        private static readonly byte[] DefaultGpuDuty =
            { 0, 60, 70, 80, 102, 110, 120, 140, 160, 180, 180, 180, 180, 180, 180, 180 };

        /// <summary>
        /// Performs the full EC activation handshake required before fan curve changes
        /// will be accepted by the EC. This matches the MechControl initialization sequence.
        ///
        /// The EC has a state machine that requires this handshake before it will apply
        /// custom fan curves. Without it, writes to the fan table registers are accepted
        /// but ignored by the fan control engine.
        ///
        /// This method is idempotent — it only runs once per service lifetime. Subsequent
        /// calls are no-ops to avoid confusing the EC state machine with repeated handshakes.
        /// </summary>
        public void Activate()
        {
            EnsureInitialized();

            lock (_lock)
            {
                if (_ecHandshakeDone)
                {
                    DebugLog("[DIAG] UniwillEc: EC handshake already done — skipping");
                    return;
                }

                DebugLog("[DIAG] UniwillEc: Starting EC activation handshake...");

                // Step 1: Handshake — write to 0x709 then 0x708
                WriteECRaw(REG_HANDSHAKE_709, HANDSHAKE_709_VALUE);
                Thread.Sleep(50);
                WriteECRaw(REG_HANDSHAKE_708, HANDSHAKE_708_VALUE);
                Thread.Sleep(50);
                DebugLog("[DIAG] UniwillEc: Step 1 — Handshake complete");

                // Step 2: 0x0741 is not written here. bit0 (manual control) is ORed in
                // on demand by UnlockManualMode / ApplyOemStockMode, which keeps the
                // firmware's bit2 (boot value 0x04). What froze the Performance button
                // in the 2026-10-11 bisect was a LITERAL write that cleared bit2, not
                // bit0 itself — OpenRevo keeps bit0 set in every mode and the button
                // still cycles.
                byte reg741 = ReadECRaw(REG_AP_OEM);
                DebugLog($"[DIAG] UniwillEc: Step 2 — 0x741 left at firmware value (0x{reg741:X2}); bit0 is ORed in only where manual control is needed");

                // Step 3: Feature enable — write 0x81 to 0x748
                WriteECRaw(REG_FEATURE_ENABLE_748, FEATURE_ENABLE_748_VALUE);
                Thread.Sleep(50);
                DebugLog("[DIAG] UniwillEc: Step 3 — Feature enable complete");

                // Step 3b: Power management activation — set bit 7 of 0x726 and bit 6 of 0x727.
                // MechControl performs this step between feature enable and fan curve enable.
                // Without it, the EC may accept power limit writes but not apply them to hardware.
                byte reg726 = (byte)(ReadECRaw(REG_POWER_MGMT_726) | POWER_MGMT_726_ENABLE);
                WriteECRaw(REG_POWER_MGMT_726, reg726);
                Thread.Sleep(50);
                byte reg727 = (byte)(ReadECRaw(REG_CUSTOM_PROFILE) | CUSTOM_PROFILE_ENABLE);
                WriteECRaw(REG_CUSTOM_PROFILE, reg727);
                Thread.Sleep(50);
                DebugLog($"[DIAG] UniwillEc: Step 3b — Power management activation (0x726=0x{reg726:X2}, 0x727=0x{reg727:X2})");

                // Step 4: 0x7C5 — per-fan tables on (bit 7), NVIDIA Whisper Mode off.
                // Bits 6:5 are the Whisper Mode request and switch, not fan-curve enables:
                // setting both is the OEM service's "on", which tells the EC to hand the
                // driver its quiet-profile cap (a GM7ZG sat at ~800 MHz / 30 fps until the
                // off sequence was written). "Off" is bit 6 set with bit 5 clear, and a
                // whisper level the driver left behind is cleared too (MechControl-RE 21ffc69).
                byte ufCtrl = (byte)(((ReadECRaw(REG_UNIVERSAL_FAN_CTRL) | SPLIT_TABLES) & ~WHISPER_MODE_SWITCH) | WHISPER_MODE_REQUEST);
                WriteECRaw(REG_UNIVERSAL_FAN_CTRL, ufCtrl);
                byte whisperLevel = ReadECRaw(REG_AP_OEM_6);
                if ((whisperLevel & WHISPER_LEVEL_MASK) != 0)
                    WriteECRaw(REG_AP_OEM_6, (byte)(whisperLevel & ~WHISPER_LEVEL_MASK));
                Thread.Sleep(50);
                DebugLog($"[DIAG] UniwillEc: Step 4 — 0x7C5=0x{ufCtrl:X2} (per-fan tables on, Whisper Mode off: bit 6 request set, bit 5 switch cleared), 0x7C6 read 0x{whisperLevel:X2}, whisper level 0x{whisperLevel & WHISPER_LEVEL_MASK:X2} cleared when non-zero");

                // Step 5: Write default OEM fan tables.
                // The EC expects this as part of the init sequence. Skipping it causes
                // the EC to reject subsequent custom table writes.
                DebugLog("[DIAG] UniwillEc: Step 5 — Writing default OEM fan tables...");
                WriteECRegistersRaw(REG_CPU_TEMP_END_TABLE, DefaultCpuTempUp);
                WriteECRegistersRaw(REG_CPU_TEMP_START_TABLE, DefaultCpuTempDown);
                WriteECRegistersRaw(REG_CPU_FAN_SPEED_TABLE, DefaultCpuDuty);
                Thread.Sleep(150); // EC needs time to process CPU tables before GPU
                WriteECRegistersRaw(REG_GPU_TEMP_END_TABLE, DefaultGpuTempUp);
                WriteECRegistersRaw(REG_GPU_TEMP_START_TABLE, DefaultGpuTempDown);
                WriteECRegistersRaw(REG_GPU_FAN_SPEED_TABLE, DefaultGpuDuty);
                DebugLog("[DIAG] UniwillEc: Step 5 — Default fan tables written");

                // Step 6: Fan curve parameter — write 0x0C to 0x7C7
                WriteECRaw(REG_FAN_CURVE_PARAM_7C7, FAN_CURVE_PARAM_7C7_VALUE);
                Thread.Sleep(50);
                DebugLog("[DIAG] UniwillEc: Step 6 — Fan curve parameter set");

                // Step 7: Fan curve mode — write 0x04 to 0x7C6
                WriteECRaw(REG_AP_OEM_6, AP_OEM_6_FAN_CURVE_MODE);
                Thread.Sleep(50);
                DebugLog("[DIAG] UniwillEc: Step 7 — Fan curve mode enabled");

                // Step 8: BIOS_CTRL — write 0x41 to 0x706
                WriteECRaw(REG_BIOS_CTRL_706, BIOS_CTRL_706_VALUE);
                Thread.Sleep(50);
                DebugLog("[DIAG] UniwillEc: Step 8 — BIOS_CTRL set");

                _ecHandshakeDone = true;
                DebugLog("[DIAG] UniwillEc: EC activation handshake complete — fan curves should now apply");

                // Warm the per-model power table here, once: it is firmware data for the
                // boot, and reading it now keeps the diagnostics dump and the GPU power path
                // cache hits instead of paying twelve paced reads on a user-visible verb.
                GetEcSpec();

                if (!_turboActive)
                    _restoreFans?.Invoke();
            }
        }

        /// <summary>
        /// Forgets that the activation handshake ran, so the next Activate() writes it
        /// again. Called when the EC reports 0x0741 bit 0 cleared (an EC reset) or after a
        /// resume; the handshake is write-only and idempotent.
        /// </summary>
        public void ResetActivation()
        {
            lock (_lock)
                _ecHandshakeDone = false;
        }

        /// Sets 0x0741 bit0 (manual mode): the gate the EC requires before it honors
        /// custom fan tables and cTGP/DB power offsets. Must stay read-modify-write:
        /// a literal write clears the firmware's bit2 (boot value 0x04), which also
        /// freezes the Performance button. OpenChassis keeps bit0 armed permanently — the EC
        /// raises its AcpiTest_EventULong press echo only while bit0 is set, so the
        /// Performance-button intercept depends on the gate instead of fighting it.
        public void UnlockManualMode()
        {
            EnsureInitialized();
            lock (_lock)
            {
                byte before = ReadECInternal(REG_AP_OEM);
                if ((before & MANUAL_MODE_ENABLE) != 0)
                    return;
                byte after = (byte)(before | MANUAL_MODE_ENABLE);
                WriteECInternal(REG_AP_OEM, after);
                if ((after & AP_OEM_FIRMWARE_BOOT_BIT) == 0)
                    DebugLog($"[WARN] UniwillEc: 0x741 bit2 clear after unlocking manual mode (0x{after:X2}) — the EC dropped the firmware boot bit");
                DebugLog($"[DIAG] UniwillEc: Manual mode UNLOCKED (0x741: 0x{before:X2} -> 0x{after:X2}) — EC honors custom fan tables and cTGP/DB offsets");
            }
        }

        /// <summary>
        /// Whether 0x0741 bit 0 is set. The handshake leaves it alone, so it reads false until
        /// something first needs manual control; the EC clears it on its own reset paths, after
        /// which it accepts power and fan writes and ignores them.
        /// </summary>
        public bool IsManualControlOn() =>
            !EcSupervisionPolicy.NeedsReinitialization(ReadECRegister(REG_AP_OEM));

        private void EnsureInitialized()
        {
            if (!_initialized)
                throw new InvalidOperationException("UniwillEc is not open. Call Open() first.");
            if (_disposed)
                throw new ObjectDisposedException(nameof(UniwillEc));
        }

        /// <summary>
        /// Logs to Debug, Trace, and Serilog so output appears in VS Debug Output
        /// and in the OpenChassis log file for runtime diagnosis.
        /// </summary>
        private static void DebugLog(string message)
        {
            Debug.WriteLine(message);
            Trace.WriteLine(message);
            try { Log.Information("[EC] {Message}", message); } catch { /* Serilog may not be ready */ }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _transport.Dispose();
        }
    }
}
