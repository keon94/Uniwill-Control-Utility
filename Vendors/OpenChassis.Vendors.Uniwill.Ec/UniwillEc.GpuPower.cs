using OpenChassis.Core.Ec;
using OpenChassis.Hardware.Ec;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    // The GPU's power: cTGP, Dynamic Boost, and the board's own power table.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Activates the EC GPU power control feature set (cTGP + Dynamic Boost).
        /// Must be called BEFORE setting GPU power limits via NVML to raise the
        /// ceiling above NVIDIA's default 150W laptop GPU limit.
        ///
        /// From tuxedo-drivers: tuxedo_nb02_nvidia_power_ctrl.c :: init_db_and_ctgp()
        ///
        /// WARNING: Registers 0x0743-0x0746 overlap with "manual-mode fan-curve" block.
        /// Call this AFTER fan initialization to avoid clobbering fan curve data.
        /// </summary>
        /// <param name="ctgpOffset">cTGP offset written to EC register 0x0744. Computed as (targetWatts - DefaultTGP) per UCC/tuxedo-drivers; use <see cref="CtgpOffsetForTgpWatts"/> so the board's own base is used.</param>
        /// <param name="dbOffset">Dynamic Boost range in watts (0-25). Default 25 gives +25W GPU borrow from CPU.</param>
        public void ActivateGpuPowerControl(int ctgpOffset, int dbOffset)
        {
            EnsureInitialized();

            // Report, don't clamp: cTGP is the register byte (0-255) and Dynamic
            // Boost is the documented 0-25 W borrow; out-of-range offsets are
            // refused before the custom-profile enable / enable-bits sequence.
            if (ctgpOffset < 0 || ctgpOffset > 255)
                throw new ArgumentOutOfRangeException(nameof(ctgpOffset),
                    $"cTGP offset must be 0-255, got {ctgpOffset}.");
            if (dbOffset < 0 || dbOffset > 25)
                throw new ArgumentOutOfRangeException(nameof(dbOffset),
                    $"Dynamic Boost offset must be 0-25, got {dbOffset}.");

            lock (_lock)
            {
                byte dbClamped = (byte)dbOffset;
                DebugLog($"ActivateGpuPowerControl(ctgpOffset={ctgpOffset}, dbOffset={dbOffset}, dbClamped={dbClamped})");

                // Prerequisite: enable CUSTOM_PROFILE mode so the EC accepts GPU power writes.
                byte beforeCp = ReadECInternal(REG_CUSTOM_PROFILE);
                byte customProfile = (byte)(beforeCp | CUSTOM_PROFILE_ENABLE);
                WriteECInternal(REG_CUSTOM_PROFILE, customProfile);
                Thread.Sleep(EcDelayMs);

                // Step 0: the cTGP/DB offsets below are only honored while 0x741 bit0
                // is set (measured 2026-10-11: with bit0 clear the EC echoes the offsets
                // but the NVIDIA driver keeps its previous limit).
                UnlockManualMode();

                // Step 0.5: Enable CTGP/DB feature in EC (0x0743).
                // tuxedo-drivers writes this register to enable GPU power control.
                // Bits: GENERAL(0x01), DB(0x02), CTGP(0x04)
                // Only set the DB bit when dbClamped > 0; otherwise the NVIDIA driver
                // sees DB enabled and applies its own internal boost on top of the TGP.
                byte ctgpDbEnable = (byte)(CTGP_DB_ENABLE_GENERAL | CTGP_DB_ENABLE_CTGP);
                if (dbClamped > 0)
                    ctgpDbEnable |= CTGP_DB_ENABLE_DB;
                WriteECInternal(REG_CTGP_DB_ENABLE, ctgpDbEnable);
                Thread.Sleep(EcDelayMs);

                // Step 1: cTGP offset (targetWatts - defaultWatts, per UCC/tuxedo-drivers).
                // Capture the board's own byte once, before our first write: it is the only
                // honest stock witness (0x0744 holds TGP - DefaultTGP, so no constant is
                // right on every board).
                _ctgpOffsetBeforeActivation ??= ReadECInternal(REG_CTGP_DB_CTGP_OFFSET);
                WriteECInternal(REG_CTGP_DB_CTGP_OFFSET, (byte)ctgpOffset);
                Thread.Sleep(EcDelayMs);

                // Step 2: total power pool (0x745). MechControl writes 255 only on the
                // Dynamic-Boost-enabled path and 0 otherwise; leaving the pool wide open
                // on a DB-disabled preset lets the GPU draw past its base TGP.
                byte tppOffset = (byte)(dbClamped > 0 ? 255 : 0);
                WriteECInternal(REG_CTGP_DB_TPP_OFFSET, tppOffset);
                Thread.Sleep(EcDelayMs);

                // Step 3: Dynamic Boost offset (watts the GPU can borrow from CPU)
                WriteECInternal(REG_CTGP_DB_DB_OFFSET, dbClamped);
                Thread.Sleep(EcDelayMs);

                // Verify writes by reading back all registers
                byte r0 = ReadECInternal(REG_CUSTOM_PROFILE);
                byte r1 = ReadECInternal(REG_CTGP_DB_ENABLE);
                byte r2 = ReadECInternal(REG_CTGP_DB_CTGP_OFFSET);
                byte r3 = ReadECInternal(REG_CTGP_DB_TPP_OFFSET);
                byte r4 = ReadECInternal(REG_CTGP_DB_DB_OFFSET);
                DebugLog($"ActivateGpuPowerControl readback: 0x0727=0x{r0:X2} 0x0743=0x{r1:X2} 0x0744=0x{r2:X2} (wanted 0x{ctgpOffset:X2}) 0x0745=0x{r3:X2} (wanted tpp=0x{tppOffset:X2}) 0x0746=0x{r4:X2} (wanted db=0x{dbClamped:X2})");
            }
        }

        /// <summary>
        /// Disables the EC GPU power control feature set: clears the 0x0743 enable bits and
        /// the neutral pool/DB bytes, then puts 0x0744 back to the byte found before our
        /// first activation. 0x0744 holds (TGP - DefaultTGP), so no constant restores stock:
        /// 55 wrote 150 W and 0 writes only the board's base (95 W here) on a 175 W board.
        /// With nothing captured this process the register is left alone - the EC's own
        /// value already stands and the feature is off.
        /// </summary>
        public void DeactivateGpuPowerControl()
        {
            EnsureInitialized();
            lock (_lock)
            {
                // Disable CTGP/DB feature in EC (0x0743 = 0x00)
                WriteECInternal(REG_CTGP_DB_ENABLE, 0x00);
                Thread.Sleep(EcDelayMs);

                if (_ctgpOffsetBeforeActivation is int beforeCtgp)
                {
                    WriteECInternal(REG_CTGP_DB_CTGP_OFFSET, (byte)beforeCtgp);
                    Thread.Sleep(EcDelayMs);
                }
                WriteECInternal(REG_CTGP_DB_TPP_OFFSET, 0);
                Thread.Sleep(EcDelayMs);
                WriteECInternal(REG_CTGP_DB_DB_OFFSET, 0);
            }
        }

        /// True when the EC's custom-profile enable bit (0x0727 bit6) is set, i.e. a
        /// Custom preset owns the fan tables and power values. Stock presets clear it
        /// and let the firmware's per-mode factory table apply — this is the
        /// discriminator OpenRevo uses, since 0x0741 bit0 is set in both states.
        public bool IsCustomProfileActive()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return (ReadECInternal(REG_CUSTOM_PROFILE) & CUSTOM_PROFILE_ENABLE) != 0;
            }
        }

        /// <summary>
        /// The raw EC truth of the GPU power-control contract (U-107): the
        /// cTGP/DB enable byte (0x0743), the cTGP offset (0x0744), the total
        /// power pool (0x0745), the Dynamic Boost offset (0x0746), and whether
        /// a custom profile owns them (0x0727 bit6). Laptop NVML answers
        /// NOT_SUPPORTED for power limits, so these registers are the only
        /// truth about the power ceiling the firmware enforces — the drift
        /// oracle for the app's tuning guardian. Raw bytes out, no decoding:
        /// the expected-value rules are the app's Core policy's, mirroring
        /// ActivateGpuPowerControl's writes.
        /// </summary>
        public GpuPowerControlStateBytes GetGpuPowerControlState()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return new GpuPowerControlStateBytes(
                    ReadECInternal(REG_CTGP_DB_ENABLE),
                    ReadECInternal(REG_CTGP_DB_CTGP_OFFSET),
                    ReadECInternal(REG_CTGP_DB_TPP_OFFSET),
                    ReadECInternal(REG_CTGP_DB_DB_OFFSET),
                    (ReadECInternal(REG_CUSTOM_PROFILE) & CUSTOM_PROFILE_ENABLE) != 0);
            }
        }

        // ECSpec: the EC's own per-model power table. This is where the board's base TGP
        // comes from - the number 0x0744's offset is measured against - so the GPU power
        // path never has to assume one. Firmware data for the whole boot, so the read
        // happens once (the activation handshake warms it) and the answer, including "this
        // EC publishes no table", is kept: only a transport failure is retried.
        private EcSpec? _ecSpec;
        private bool _ecSpecAnswered;

        /// <summary>
        /// The EC's per-model power table (the driver's SMAPCTABLE buffer), or null when the
        /// EC refuses the read or answers garbage. Bounded by design: a transport failure is
        /// logged and answered as "unavailable", never thrown at a verb.
        ///
        /// Reference: MechControl <c>EcTransport::spec</c> (IOCTL 0x9C40A500, request
        /// <c>0xBB | index &lt;&lt; 8</c>, no reconnect on this path) and re/notes/ECSpec.md.
        /// Twelve dwords are read: the nine table entries plus the three past-the-end echoes
        /// that prove the table exists (<see cref="EcSpecCodec.IsValid"/>).
        /// </summary>
        public EcSpec? GetEcSpec()
        {
            if (!_initialized)
                return null;

            if (_ecSpecAnswered)
                return _ecSpec;

            // Read outside the engine lock: the table is not part of the register state
            // machine that lock protects. No per-dword delay either: this is the one EC path
            // the reference issues back-to-back (MechControl EcTransport::spec calls the
            // IOCTL with no wait), and the 6 ms discipline is for register sequences the
            // firmware processes in order. Each read is index-addressed and the transport
            // keeps no per-call state, so interleaving with a register sequence is safe.
            var dwords = new uint[EcSpecCodec.DwordCount];
            try
            {
                for (int i = 0; i < dwords.Length; i++)
                    dwords[i] = _transport.ReadEcSpec(i);
            }
            catch (Exception ex)
            {
                // Not cached: the driver may be mid-reset, and the next caller retries.
                DebugLog($"[DIAG] UniwillEc: ECSpec unavailable - the EC read failed: {ex.Message}");
                return null;
            }

            EcSpec? spec = EcSpecCodec.Decode(dwords);
            if (spec is null)
            {
                DebugLog($"[DIAG] UniwillEc: ECSpec unavailable - index {EcSpecCodec.EchoIndex} answered " +
                         $"0x{dwords[EcSpecCodec.EchoIndex] & 0xFF:X2}, not the 0x{EcSpecCodec.OutOfRangeEcho:X2} echo, " +
                         "so this EC publishes no power table");
            }
            else
            {
                DebugLog($"[DIAG] UniwillEc: ECSpec - PL1 max {spec.Pl1MaxWatts} W, PL2 max {spec.Pl2MaxWatts} W, " +
                         $"PL4 max {spec.Pl4MaxWatts} W, TCC raw {spec.TccOffsetMax}, " +
                         $"TGP offset max {spec.TgpOffsetMaxWatts} W, " +
                         $"DB max {spec.DynamicBoostMaxWatts} W, GPU target {spec.GpuTargetTemperatureC} C, " +
                         $"DefaultTGP {spec.DefaultTgpWatts} W, DB CPU TDP " +
                         $"{(spec.DynamicBoostCpuTdpWatts is int tdp ? tdp + " W" : "n/a")}");
            }

            lock (_lock)
            {
                _ecSpec = spec;
                _ecSpecAnswered = true;
                return _ecSpec;
            }
        }

        /// <summary>
        /// Whether this machine can take a GPU power-control write, and the base TGP the
        /// cTGP offset is measured against. Supported = the EC published a readable table AND
        /// its DefaultTGP is a plausible board base; otherwise <c>Reason</c> says why and
        /// <c>DefaultTgpWatts</c> is the 55 W fallback, which callers must log as a guess.
        /// </summary>
        public OpenChassis.Contracts.GpuPowerInfoDto GetGpuPowerInfo()
        {
            EcSpec? spec = GetEcSpec();

            if (spec is null)
            {
                return new OpenChassis.Contracts.GpuPowerInfoDto
                {
                    Supported = false,
                    DefaultTgpWatts = EcSpecCodec.FallbackDefaultTgpWatts,
                    Reason = "ECSpec unavailable: the EC published no power table (IOCTL 0x9C40A500)",
                };
            }

            if (!EcSpecCodec.IsPlausibleDefaultTgp(spec.DefaultTgpWatts))
            {
                return new OpenChassis.Contracts.GpuPowerInfoDto
                {
                    Supported = false,
                    DefaultTgpWatts = EcSpecCodec.FallbackDefaultTgpWatts,
                    Reason = $"ECSpec DefaultTGP {spec.DefaultTgpWatts} W is outside the plausible " +
                             $"{EcSpecCodec.MinDefaultTgpWatts}-{EcSpecCodec.MaxDefaultTgpWatts} W board range",
                };
            }

            return new OpenChassis.Contracts.GpuPowerInfoDto
            {
                Supported = true,
                DefaultTgpWatts = spec.DefaultTgpWatts,
            };
        }

        /// <summary>
        /// The cTGP offset (register 0x0744) that produces a requested total TGP: the request
        /// minus this board's DefaultTGP. The EC stores an offset from its own base, so the
        /// same 175 W request is offset 80 on a 95 W-base board and 95 on an 80 W-base one.
        ///
        /// When the EC publishes no usable DefaultTGP the offset is computed against
        /// <see cref="EcSpecCodec.FallbackDefaultTgpWatts"/> and the fallback is logged: on
        /// such a machine the request cannot be made exact, and pretending it was is how the
        /// request and the reported TGP drifted apart before ECSpec was read.
        /// </summary>
        public int CtgpOffsetForTgpWatts(int targetWatts)
        {
            OpenChassis.Contracts.GpuPowerInfoDto info = GetGpuPowerInfo();
            if (!info.Supported)
            {
                DebugLog($"[DIAG] UniwillEc: cTGP offset for {targetWatts} W uses the " +
                         $"{EcSpecCodec.FallbackDefaultTgpWatts} W fallback base (a guess, not this board's base) - {info.Reason}");
            }

            return EcSpecCodec.CtgpOffsetForTgp(targetWatts, info.DefaultTgpWatts);
        }
    }
}
