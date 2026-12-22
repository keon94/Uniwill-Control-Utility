using System;
using System.Text.Json;
using Serilog;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The persisted record of the power contract the preset pipeline last
    /// APPLIED — what "my tuning is on" means for the guardian (U-107).
    ///
    /// Capture is at the two acts that write the EC power contract:
    /// <see cref="Scripts.GPUs.NVIDIA.NvTuning.SetPowerLimit"/> (the GPU
    /// cTGP/DB activation every preset path funnels through) and the
    /// ApplyCpuPowerLimits call sites (the CPU PL pair, Custom presets on AMD
    /// APUs only). A stock-mode apply CLEARS the whole contract: stock
    /// presets deliberately yield power values to the firmware's per-mode
    /// factory table, and "heal" must never restore custom bytes over a
    /// preset that chose not to own them.
    ///
    /// Stored as the config document "power-contract" so a restart keeps the
    /// intent: the guardian's contract is what the LAST apply established, not
    /// what this process performed. Unreadable = no contract, never a guess.
    /// </summary>
    internal static class PowerContractStore
    {
        private static readonly object _lock = new();
        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        private static PowerContract _current = PowerContract.Empty;
        private static ConfigDocument? _documentOverride;

        private static ConfigDocument Document => _documentOverride ?? ConfigDocument.Named("power-contract");

        public static PowerContract Current
        {
            get { lock (_lock) return _current; }
        }

        /// <summary>Startup load: the stored contract, or empty when absent
        /// or unreadable. Called from App before the guardian starts.</summary>
        public static void Load()
        {
            lock (_lock)
            {
                _current = ReadStored() ?? PowerContract.Empty;
            }

            Log.Information("[PowerGuardian] contract loaded: gpu={Gpu} (ctgp={Ctgp}, db={Db}) cpu={Cpu} (pl1={Pl1}, pl2={Pl2})",
                _current.HasGpu, _current.GpuCtgpOffset, _current.GpuDbOffset, _current.HasCpu, _current.Pl1Watts, _current.Pl2Watts);
        }

        /// <summary>GPU contract note, from the SetPowerLimit chokepoint with
        /// the exact offsets that were written.</summary>
        public static void NoteGpuApplied(int ctgpOffset, int dbOffset)
        {
            Set(c => c with { HasGpu = true, GpuCtgpOffset = ctgpOffset, GpuDbOffset = dbOffset });
            Log.Information("[PowerGuardian] GPU contract noted: cTGP={Ctgp}, DB={Db}", ctgpOffset, dbOffset);
        }

        /// <summary>CPU contract note, from the ApplyCpuPowerLimits call
        /// sites with the exact watts pair.</summary>
        public static void NoteCpuApplied(int pl1Watts, int pl2Watts)
        {
            Set(c => c with { HasCpu = true, Pl1Watts = pl1Watts, Pl2Watts = pl2Watts });
            Log.Information("[PowerGuardian] CPU contract noted: PL1={Pl1}W, PL2={Pl2}W", pl1Watts, pl2Watts);
        }

        /// <summary>Stock apply: the firmware's factory table rules; the
        /// guardian must not heal custom values it no longer owns.</summary>
        public static void ClearAll()
        {
            Set(_ => PowerContract.Empty);
            Log.Information("[PowerGuardian] contract cleared (stock preset applied — power values yield to the firmware)");
        }

        private static void Set(Func<PowerContract, PowerContract> mutate)
        {
            PowerContract next;
            lock (_lock)
            {
                next = mutate(_current);
                _current = next;
            }

            WriteStored(next);
        }

        private static PowerContract? ReadStored()
        {
            try
            {
                return Document.Read() is { } json ? JsonSerializer.Deserialize<PowerContract>(json, Json) : null;
            }
            catch (Exception ex)
            {
                // "No contract" is the safe reading; a half-parsed contract
                // would heal toward bytes that were never applied.
                Log.Information("[PowerGuardian] stored contract unreadable ({Message}) - starting with no contract", ex.Message);
                return null;
            }
        }

        private static void WriteStored(PowerContract contract)
        {
            try
            {
                Document.Write(JsonSerializer.Serialize(contract, Json));
            }
            catch (Exception ex)
            {
                // Persistence is best-effort: the in-memory contract governs
                // this session's healing even when the write fails.
                Log.Information("[PowerGuardian] contract persist failed ({Message})", ex.Message);
            }
        }

        /// <summary>Test seam: point the store at another document (null
        /// restores the app's own).</summary>
        internal static void OverrideDocumentForTests(ConfigDocument? document)
        {
            lock (_lock)
            {
                _documentOverride = document;
                _current = PowerContract.Empty;
            }
        }
    }
}
