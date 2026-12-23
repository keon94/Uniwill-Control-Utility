using Serilog;
using UCU.Contracts;
using UCU.Hardware.Devices;
using UCU.Hardware.Gpu;

namespace UCU.Engine
{
    /// <summary>
    /// The GPU tuning writes (V-F curve apply, DRS GPU preference). NVAPI refuses
    /// these to the asInvoker app's token (NVAPI_INVALID_USER_PRIVILEGE,
    /// 0xFFFFFF77), so the engine performs the interop as LocalSystem. A refusal
    /// is the answer, not a fault: the handler returns the result DTO with the
    /// raw status and the app logs it, which is what made the field failure
    /// visible in the first place.
    ///
    /// The power-ceiling pair rides the same domain for the same reason: the
    /// display-driver key is HKLM, and restarting the adapter is a LocalSystem
    /// act. Both answer the state DTO — a refusal (unpinned VBIOS, another
    /// tool's override) is data the user must see, never an error envelope.
    /// </summary>
    internal static class GpuVerbs
    {
        private static readonly PnpDeviceFilter EveryDisplayAdapter = new()
        {
            DeviceClass = "Display",
            FriendlyNamePatterns = new[] { "*" },
        };

        public static void Register(
            Action<string, VerbHandler> add, IGpuTuningService tuning, IGpuRomOverrideService romOverrides,
            IPnpDeviceService devices, IGpuRestarter restarter)
        {
            add(EngineVerbs.Gpu.RestartAdapters, async (p, ct) => await RestartAdaptersAsync(devices, restarter, ct).ConfigureAwait(false));

            add(EngineVerbs.Gpu.ApplyVfCurve, (p, ct) =>
            {
                VfCurveOffsetsDto dto = EngineSerializer.BindParams<VfCurveOffsetsDto>(p);
                return Task.FromResult<object?>(tuning.ApplyVfCurveOffsets(dto.OffsetsMhz, dto.MemoryOffsetMhz));
            });

            add(EngineVerbs.Gpu.SetDrsPreference, (p, ct) =>
            {
                DrsPreferenceDto dto = EngineSerializer.BindParams<DrsPreferenceDto>(p);
                return Task.FromResult<object?>(tuning.SetDrsPreference(dto.Preference));
            });

            add(EngineVerbs.Gpu.SetClocks, (p, ct) =>
            {
                SetClocksDto dto = EngineSerializer.BindParams<SetClocksDto>(p);
                return Task.FromResult<object?>(tuning.SetClocks(dto.CoreOffsetMhz, dto.MemoryOffsetMhz));
            });

            add(EngineVerbs.Gpu.GetRomOverrideState, (p, ct) =>
                Task.FromResult<object?>(romOverrides.GetState()));

            add(EngineVerbs.Gpu.SetRomOverride, (p, ct) =>
            {
                GpuRomOverrideCommandDto dto = EngineSerializer.BindParams<GpuRomOverrideCommandDto>(p);
                return Task.FromResult<object?>(romOverrides.SetEnabled(dto.Value, dto.TargetTgpMilliwatts));
            });

            add(EngineVerbs.Gpu.GetRailLimits, (p, ct) =>
                Task.FromResult<object?>(romOverrides.GetRailLimits()));

            add(EngineVerbs.Gpu.SetRailLimits, (p, ct) =>
            {
                GpuRailLimitsDto dto = EngineSerializer.BindParams<GpuRailLimitsDto>(p);
                return Task.FromResult<object?>(romOverrides.SetRailLimits(
                    dto.NvvddMilliamps, dto.MsvddMilliamps, dto.BoardInputMilliamps));
            });
        }

        private static async Task<bool> RestartAdaptersAsync(IPnpDeviceService devices, IGpuRestarter restarter, CancellationToken ct)
        {
            IReadOnlyList<string> adapters = await devices.GetRunningAsync(EveryDisplayAdapter, ct).ConfigureAwait(false);
            if (adapters.Count == 0)
                throw new InvalidOperationException("no running display adapter to restart");

            var failures = new List<string>();
            foreach (string adapter in adapters)
            {
                try
                {
                    restarter.Restart(adapter);
                    Log.Information("[GpuRestart] {Adapter} restarted", adapter);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "[GpuRestart] {Adapter} did not restart", adapter);
                    failures.Add(ex.Message);
                }
            }

            return failures.Count == 0 ? true : throw new InvalidOperationException(string.Join("; ", failures));
        }
    }
}
