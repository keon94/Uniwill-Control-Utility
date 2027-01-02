using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using OpenChassis.Hardware.Ec;
using OpenChassis.Platform;

namespace OpenChassis.Engine
{
    /// <summary>
    /// Host composition, kept out of <c>Program</c> so the in-process tests build the
    /// same service graph the installed service runs: the pipe server, the dispatcher,
    /// the domain queues and the gate are wired identically, and the test passes a
    /// fake transport, a private pipe name and <c>RestrictPipeAccess=false</c>.
    /// </summary>
    public static class EngineHostFactory
    {
        public const string ServiceName = "OpenChassisEngine";

        public static IHost CreateHost(string[] args, bool isService, EngineRuntimeOptions? overrides = null)
        {
            EngineRuntimeOptions options = overrides ?? ParseOverrides(args);

            var builder = new HostBuilder()
                .UseSerilog((_, config) => config
                    .MinimumLevel.Debug()
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                    .WriteTo.File(
                        Path.Combine(EnginePaths.ResolveLogDirectory(options, isService), "engine.log"),
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: 14,
                        shared: true,
                        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}"));

            if (isService)
                builder.UseWindowsService(o => { o.ServiceName = ServiceName; });

            builder.ConfigureServices(services =>
            {
                services.AddSingleton(options);

                Laptop laptop = Laptop.Identify(MachineReader.Read());
                services.AddSingleton(laptop);
                services.AddSingleton(_ => new EcEngineGate(options.EcOverride ?? laptop.CreateEc));
                services.AddSingleton<NvramWriteGuard>();
            services.AddSingleton<AppExitSignal>();
                services.AddSingleton<EngineDomainQueues>();
                services.AddSingleton<EngineDispatcher>();

                // The cached kernel-side sensor readings (see MetricsProbeService):
                // LocalSystem opens the sensor drivers the asInvoker app cannot, the
                // verb serves the cache. Console mode gets it too, so the dev F5
                // engine answers the same verb as the service. Tests run a scripted
                // probe through the override, as with the EC transport: the real
                // probe opens sensor drivers, which has no place in a test process.
                services.AddSingleton<EngineMetricsSnapshotSource>();
                services.AddSingleton<OpenChassis.Hardware.Metrics.ISensorProbe>(
                    options.SensorProbeOverride ?? new OpenChassis.Hardware.Metrics.LhmSensorProbe());
                services.AddHostedService<MetricsProbeService>();

                // The PnP device rows (webcam/dGPU): LocalSystem performs the CM API
                // mutation with no consent prompt; tests script the device tree.
                services.AddSingleton<OpenChassis.Hardware.Devices.IPnpDeviceService>(
                    options.PnpDeviceOverride ?? new OpenChassis.Hardware.Devices.PnpDeviceService());

                // The NVRAM rows (AP-menu, mux mirror): LocalSystem enables
                // SeSystemEnvironmentPrivilege, which an unelevated app never can;
                // tests script a variable store.
                services.AddSingleton<OpenChassis.Hardware.Firmware.IFwNvramService>(
                    options.FwNvramOverride ?? new OpenChassis.Hardware.Firmware.FwNvramService());

                // The SMU rows (Curve Optimizer, preset power commands): PawnIO's
                // device ACL admits System/Administrators, so the mailbox protocol
                // runs on LocalSystem's token; tests script a command table.
                services.AddSingleton<OpenChassis.Hardware.Cpu.IAmdSmuService>(
                    options.AmdSmuOverride ?? new OpenChassis.Hardware.Cpu.AmdSmuService());

                // The Intel MSR rows (TDP, voltage offset, ratio, power balance):
                // same PawnIO ACL as the SMU; tests script a register file.
                services.AddSingleton<OpenChassis.Hardware.Cpu.Intel.IIntelMsrService>(
                    options.IntelMsrOverride ?? new OpenChassis.Hardware.Cpu.Intel.IntelMsrService());

                // The MiniLED local-dimming row: executing the OEM root\WMI
                // method is a privileged act the unelevated app cannot do;
                // tests script the handshake.
                services.AddSingleton<OpenChassis.Hardware.Devices.IMiniLedService>(
                    options.MiniLedOverride ?? new OpenChassis.Hardware.Devices.MiniLedWmiService());

                // The OEM takeover row (U-203): pausing the OEM stack is a
                // LocalSystem act (service start types, machine tasks, HKLM
                // run keys, cross-session kills) the unelevated app cannot
                // do; every mutation passes the Core publisher gate. The
                // journal rides the engine's data directory (ProgramData for
                // the service), where the app's merged journal view reads it
                // back. Tests script the whole machine.
                services.AddSingleton<OpenChassis.Hardware.Takeover.IOemTakeoverService>(
                    options.OemTakeoverOverride ?? new OpenChassis.Hardware.Takeover.OemTakeoverService(
                        Path.Combine(EnginePaths.ResolveLogDirectory(options, isService), "oem-takeover-journal.json")));

                // The GPU tuning writes (V-F curve, DRS preference): NVAPI answers
                // NVAPI_INVALID_USER_PRIVILEGE (0xFFFFFF77) to the asInvoker app's
                // token, so the write is LocalSystem's; tests script the answer.
                services.AddSingleton<OpenChassis.Hardware.Gpu.IGpuTuningService>(
                    options.GpuTuningOverride ?? new OpenChassis.Hardware.Gpu.NvApiGpuTuning());

                // The laptop's GPU power budget (the driver's F7 value), and when it has
                // settled after a power-mode change: an external tuner's profile waits for it.
                services.AddSingleton<OpenChassis.Hardware.Gpu.INvApiPowerBudget>(
                    options.PowerBudgetOverride ?? new OpenChassis.Hardware.Gpu.NvApiPowerBudget());
                services.AddSingleton<GpuPowerSettle>();

                // The GPU power-ceiling override: HKLM records on the display
                // driver's key plus a display-adapter restart, then the runtime rail
                // currents (a separate NVAPI call the records do not move), the laptop's
                // own power budget (the driver's F7 value — the cap the request is
                // answered with) and the driver's power request. It resolves the
                // adapter through the same PnP service the device rows use, so a
                // stale duplicate driver key on the machine is never written.
                services.AddSingleton<OpenChassis.Hardware.Gpu.IGpuRomOverrideService>(sp =>
                    options.GpuRomOverrideOverride ?? new OpenChassis.Hardware.Gpu.GpuRomOverrideStore(
                        new OpenChassis.Hardware.Gpu.DisplayDriverRomRegistry(
                            sp.GetRequiredService<OpenChassis.Hardware.Devices.IPnpDeviceService>()),
                        new OpenChassis.Hardware.Gpu.PnputilGpuRestarter(),
                        new OpenChassis.Hardware.Gpu.NvmlPowerCeilingProbe(),
                        new GatedEcGpuPower(sp.GetRequiredService<EcEngineGate>()),
                        new OpenChassis.Hardware.Gpu.NvApiPowerRequest(),
                        sp.GetRequiredService<OpenChassis.Hardware.Gpu.INvApiPowerBudget>(),
                        new OpenChassis.Hardware.Gpu.NvApiRailControl(),
                        vbios: new OpenChassis.Hardware.Gpu.NvApiVbiosPolicyProbe()));

                // The reboot clears the driver-resident half of a completed unlock (the
                // records survive); this re-applies it once, before the pipe server can
                // answer its first gpu.get_rom_override_state.
                services.AddHostedService<GpuRomOverrideStartup>();

                services.AddHostedService<EnginePipeServer>();
                services.AddHostedService<EngineWatchdog>();
        // Keeps the EC activated (0x0741 bit 0) and re-initialises it after a resume.
        services.AddHostedService<EcSupervisionService>();
                services.AddHostedService<AppSupervision>();

                // Service mode only: the app-contract DACL asserted from inside the
                // service (a security product that guards service descriptors can
                // revert the installer's sdset; the service is the writer that
                // always has rights). See ServiceSelfSecurityService.
                if (isService)
                    services.AddHostedService<ServiceSelfSecurityService>();
            });

            return builder.Build();
        }

        /// <summary>
        /// Command-line overrides. Deliberately a hand-rolled flag list, not
        /// <c>UseCommandLineArguments</c> binding: these flags appear in the service's
        /// binPath (quoted) and in a developer's console line, and a binder that
        /// accepts unknown keys hides typos in the installed path.
        /// </summary>
        public static EngineRuntimeOptions ParseOverrides(string[] args)
        {
            var options = new EngineRuntimeOptions();

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--console":
                        break; // lifetime selection, not an option field
                    case "--pipe-name" when i + 1 < args.Length:
                        options = options with { PipeName = args[++i] };
                        break;
                    case "--log-dir" when i + 1 < args.Length:
                        options = options with { LogDirectory = args[++i] };
                        break;
                    case "--no-pipe-security":
                        // Test hook only; the installer never sets it.
                        options = options with { RestrictPipeAccess = false };
                        break;
                    case "--no-supervision":
                        // Dev/test hook: the console host must not spawn UI processes.
                        options = options with { SupervisionEnabled = false };
                        break;
                    case "--gate=report-only":
                        // Field-debug hook for the firmware-variable gate: log allowlist
                        // refusals, do not enforce them. Never set by the installer.
                        options = options with { NvramWriteGate = NvramWriteGateMode.ReportOnly };
                        break;
                }
            }

            return options;
        }

        /// <summary>
        /// The EC side of the GPU ROM override, resolved through the gate at call time: the
        /// gate is what opens the EC driver lazily and runs the activation handshake, so the
        /// store must not hold an engine instance of its own.
        /// </summary>
        private sealed class GatedEcGpuPower : IEcGpuPowerControl
        {
            private readonly EcEngineGate _gate;

            public GatedEcGpuPower(EcEngineGate gate) => _gate = gate;

            public OpenChassis.Contracts.GpuPowerInfoDto GetGpuPowerInfo() => _gate.Acquire(ec => ec.GpuPower).GetGpuPowerInfo();

            public void ActivateGpuPowerControl(int ctgpOffset, int dbOffset) =>
                _gate.Acquire(ec => ec.GpuPower).ActivateGpuPowerControl(ctgpOffset, dbOffset);

            public void DeactivateGpuPowerControl() => _gate.Acquire(ec => ec.GpuPower).DeactivateGpuPowerControl();
        }
    }
}
