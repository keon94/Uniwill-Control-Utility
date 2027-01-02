using OpenChassis.Contracts;
using OpenChassis.Hardware.Devices;

namespace OpenChassis.Engine
{
    /// <summary>
    /// Device rows: the webcam and dGPU PnP enable/disable. The engine answers
    /// these as LocalSystem with no consent prompt - which is the point: the GPU
    /// power-saving apply reaches this mutation from automatic paths (startup,
    /// charger transitions, tray, Automations), and an automatic apply that needs
    /// UAC is a prompt the user cannot anticipate. The filters carry the device
    /// identity (Camera class / NVIDIA display): identity resolves engine-side
    /// through WMI Win32_PnPEntity (the Get-PnpDevice source; the CM enumerator
    /// is dead on the field's boxes, see PnpDeviceService), and the CM API
    /// mutation runs engine-side on the located devnode.
    /// </summary>
    internal static class DeviceVerbs
    {
        private static readonly PnpDeviceFilter Webcam = new()
        {
            DeviceClass = "Camera",
            FriendlyNamePatterns = new[] { "*Webcam*", "*Camera*" },
        };

        private static readonly PnpDeviceFilter Dgpu = new()
        {
            DeviceClass = "Display",
            FriendlyNamePatterns = new[] { "*NVIDIA*" },
        };

        // The processor's own. These laptops' dGPU is NVIDIA's, so no other Radeon or Intel GPU is expected.
        private static readonly PnpDeviceFilter Igpu = new()
        {
            DeviceClass = "Display",
            FriendlyNamePatterns = new[] { "*Radeon*", "*Intel*" },
        };

        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate, IPnpDeviceService devices, IMiniLedService miniLed)
        {
            add(EngineVerbs.Device.GetWebcamStatus, (p, ct) =>
                Task.FromResult<object?>(ToResult(devices.GetStateAsync(Webcam, ct))));

            add(EngineVerbs.Device.SetWebcamEnabled, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(devices.SetEnabledAsync(Webcam, dto.Enabled, ct).GetAwaiter().GetResult());
            });

            add(EngineVerbs.Device.GetDgpuStatus, (p, ct) =>
                Task.FromResult<object?>(ToResult(devices.GetStateAsync(Dgpu, ct))));

            add(EngineVerbs.Device.SetDgpuEnabled, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(devices.SetEnabledAsync(Dgpu, dto.Enabled, ct).GetAwaiter().GetResult());
            });

            add(EngineVerbs.Device.RestartDgpu, async (p, ct) =>
            {
                await devices.RestartAsync(Dgpu, ct).ConfigureAwait(false);
                return true;
            });

            add(EngineVerbs.Device.GetIgpuStatus, (p, ct) =>
                Task.FromResult<object?>(ToResult(devices.GetStateAsync(Igpu, ct))));

            add(EngineVerbs.Device.RestartIgpu, async (p, ct) =>
            {
                await devices.RestartAsync(Igpu, ct).ConfigureAwait(false);
                return true;
            });

            add(EngineVerbs.Device.SetMiniLedDimming, (p, ct) =>
            {
                BoolValueDto dto = EngineSerializer.BindParams<BoolValueDto>(p);
                _ = gate.Acquire(ec => ec.LocalDimming); // another maker's WMI method may mean something else
                return Task.FromResult<object?>(miniLed.SetLocalDimming(dto.Value));
            });

            add(EngineVerbs.Device.GetMiniLedDimming, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire(ec => ec.LocalDimming).IsLocalDimmingOn()));
        }

        /// <summary>The dispatcher runs handlers synchronously on the domain queue;
        /// the awaited value is the verb's answer (a null state means the engine
        /// found no matching device node, which the client renders as null). The
        /// hardware record maps to the contract DTO here: the contract assembly
        /// references no hardware, so the mapping lives on the engine side.</summary>
        private static PnpDeviceStateDto? ToResult(Task<PnpDeviceState?> task)
        {
            PnpDeviceState? state = task.GetAwaiter().GetResult();
            if (state == null)
                return null;

            return new PnpDeviceStateDto
            {
                InstanceId = state.InstanceId,
                Status = state.Status,
                Present = state.Present,
            };
        }
    }
}
