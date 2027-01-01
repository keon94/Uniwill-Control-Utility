using UCU.Core.Ec;
using static UCU.Core.Ec.Generated.EcVault;

namespace UCU.Vendors.Uniwill.Ec
{
    // Which GPU drives the screen.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Semantic mode to the raw EC/NVRAM byte for this engine's platform. The mapping
        /// (AMD 0/1/2; Intel encodes MS Hybrid as 4 and swaps the direct-connect pair)
        /// lives in <see cref="EcMuxCodec"/>; these two wrappers only bind the platform,
        /// so a MUX write cannot be issued with the platform left unresolved.
        /// </summary>
        public byte ModeToRaw(GpuMuxMode mode) => EcMuxCodec.ModeToRaw(mode, _platform);

        /// <summary>Raw EC/NVRAM byte to the semantic mode for this engine's platform.</summary>
        public GpuMuxMode RawToMode(byte raw) => EcMuxCodec.RawToMode(raw, _platform);

        /// <summary>
        /// Reads the current GPU MUX mode from the EC.
        /// </summary>
        public GpuMuxMode GetCurrentGpuMuxMode()
        {
            EnsureInitialized();
            lock (_lock)
            {
                byte status = ReadECInternal(REG_GPU_STATUS);
                return RawToMode(status);
            }
        }

        /// <summary>
        /// Sets the GPU MUX mode on the EC.
        /// WARNING: This write persists in EC but the physical MUX switch
        /// only takes effect after a system restart (BIOS configures hardware during POST).
        /// 
        /// To apply the change fully:
        /// 1. Call SetGpuMuxMode() to write the EC register
        /// 2. Optionally perform GPU hotswap (Enable-PnpDevice/Disable-PnpDevice) for runtime effect
        /// 3. Restart the system for the physical MUX to switch
        /// </summary>
        /// <param name="mode">Target MUX mode</param>
        public void SetGpuMuxMode(GpuMuxMode mode)
        {
            EnsureInitialized();

            // The enum arrives from a pipe verb, and System.Text.Json accepts an
            // undefined numeric value: mode 7 would write raw 7 into the mux register,
            // which persists across a reboot and can leave the panel with no GPU. The
            // raw-write gate refuses this register precisely because "the semantic
            // verb validates the value first" - this is that validation.
            if (!EcMuxCodec.IsKnownRaw(ModeToRaw(mode), Platform))
            {
                throw new ArgumentOutOfRangeException(nameof(mode), mode,
                    $"'{mode}' is not a MUX mode this platform's firmware models");
            }

            lock (_lock)
            {
                byte target = ModeToRaw(mode);
                byte current = ReadECInternal(REG_GPU_STATUS);
                DebugLog($"SetGpuMuxMode: current=0x{current:X2} ({RawToMode(current)}), target=0x{target:X2} ({mode})");

                if (current == target)
                {
                    DebugLog("SetGpuMuxMode: already at target mode, skipping write");
                    return;
                }

                WriteECInternal(REG_GPU_STATUS, target);
                Thread.Sleep(EcDelayMs);

                // Verify write
                byte verify = ReadECInternal(REG_GPU_STATUS);
                DebugLog($"SetGpuMuxMode: wrote 0x{target:X2}, verified 0x{verify:X2}");

                if (verify != target)
                {
                    DebugLog($"[WARN] SetGpuMuxMode: write verification failed. Expected 0x{target:X2}, got 0x{verify:X2}");
                }
            }
        }

        /// <summary>
        /// Reads the GPU module ID from the EC (read-only hardware identifier).
        /// Returns 0x1B (27) for RTX 5090 Laptop GPU on NB02 platform.
        /// </summary>
        public byte GetGpuModuleId()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return ReadECInternal(REG_MODULE_ID_GPU);
            }
        }

        /// <summary>
        /// Reads the MUX hardware state from the EC (read-only, reflects physical MUX position).
        /// Returns a 16-bit value where byte1 is at 0x0402 and byte2 is at 0x0403.
        /// Typically 0x1900 on NB02 platform regardless of MUX mode.
        /// </summary>
        public ushort GetMuxHardwareState()
        {
            EnsureInitialized();
            lock (_lock)
            {
                byte lo = ReadECInternal(REG_MUX_STATE_LO);
                byte hi = ReadECInternal(REG_MUX_STATE_HI);
                return (ushort)((hi << 8) | lo);
            }
        }
    }
}
