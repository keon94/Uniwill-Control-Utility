namespace OpenChassis.Platform.Devices
{
    /// <summary>
    /// The external liquid cooler made for the laptop: its pump, fan and light, and the link to
    /// it, which the driver re-establishes on its own. Commands throw while it is not connected.
    /// Events come from any thread.
    /// </summary>
    public interface ILaptopCooler : IDisposable
    {
        bool IsConnected { get; }

        /// <summary>What to call the connected cooler; empty without one.</summary>
        string DeviceName { get; }

        string? FirmwareVersion { get; }

        FlowStatus Flow { get; }

        /// <summary>True when it connected, false when the link is gone.</summary>
        event EventHandler<bool>? ConnectionChanged;

        event EventHandler<FlowStatus>? FlowChanged;

        event EventHandler<string>? FirmwareVersionReceived;

        /// <summary>Coolers in reach: until <paramref name="address"/> is among them, or any when it is null, or the time is up.</summary>
        Task<List<WaterCoolerDeviceInfo>> FindAsync(int timeoutMs, string? address = null);

        Task<bool> ConnectAsync(string address);

        /// <summary>
        /// Connects the owner's last cooler when it wants that. One that is not there yet is
        /// waited for, and connected when it shows up.
        /// </summary>
        Task<bool> ReconnectAsync();

        /// <summary>Connects the owner's last cooler, or else any in reach, whether or not it wants that automatically.</summary>
        Task<bool> ConnectAnyAsync();

        Task DisconnectAsync();

        /// <summary>Connects nothing on its own any more, until the next connect.</summary>
        void StopReconnecting();

        Task<bool> SetPumpAsync(PumpVoltage voltage);

        /// <summary>Starts the pump in two steps, so that it does not jump to full speed. Does nothing while not connected.</summary>
        Task RampPumpAsync(PumpVoltage voltage);

        Task<bool> SetFanAsync(FanSpeed speed);

        Task<bool> SetLightAsync(RgbState mode, RgbColor color);

        /// <summary>Stops pump, fan and light and keeps the link; the next command wakes it.</summary>
        Task SleepAsync();

        /// <summary>Runs the filling sequence of 8 cycles and reports the number of each one as it starts.</summary>
        Task FillAsync(CancellationToken cancellationToken, Action<int>? onCycle);
    }

    /// <summary>Whoever runs the cooler: it keeps what the driver needs to connect it on its own.</summary>
    public interface ILaptopCoolerOwner
    {
        /// <summary>Whether the last cooler is connected without being asked.</summary>
        bool AutoConnect { get; }

        /// <summary>The cooler connected last; null or empty when there was none.</summary>
        string? LastAddress { get; }

        /// <summary>Keeps <paramref name="address"/> as the last one.</summary>
        void Remember(string address);

        /// <summary>Puts the user's settings on a cooler that the driver just connected on its own.</summary>
        Task RestoreAsync();
    }
}