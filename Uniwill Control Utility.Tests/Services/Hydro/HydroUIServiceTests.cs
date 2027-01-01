using UCU.Platform.Devices;
using Uniwill_Control_Utility.Services;
using State = Uniwill_Control_Utility.Services.HydroUIService.WatercoolerConnectionState;

namespace Uniwill_Control_Utility.Tests.Services.Hydro;

/// <summary>What the app adds to the cooler's driver: the user's settings, standby and Smart Mode.</summary>
public sealed class HydroUIServiceTests
{
    private readonly ConfigDocument _document = ConfigStoreTests.NewDocument("hydro-ui");
    private readonly FakeCooler _cooler = new();
    private readonly HydroUIService _service;
    private readonly ILaptopCoolerOwner _owner;

    public HydroUIServiceTests()
    {
        _service = new HydroUIService(_document, owner => _cooler);
        _owner = _service;

        var settings = _service.GetSettings();
        settings.PumpVoltage = "V8";
        settings.FanSpeed = "Percent50";
        settings.RgbMode = "Breathe";
        settings.RgbColor = "Blue";
    }

    [Fact]
    public async Task ACoolerThatCameBack_GetsTheSavedSettings()
    {
        _cooler.Connect(true);
        await _owner.RestoreAsync();

        Assert.Equal(["pump V8", "fan Percent50", "light Breathe Blue"], _cooler.Commands);
    }

    [Fact]
    public async Task WithSmartMode_PumpAndFanAreLeftToIt()
    {
        _service.GetSettings().SmartModeEnabled = true;
        _service.GetSettings().RgbEnabled = false;
        _cooler.Connect(true);
        await _owner.RestoreAsync();

        Assert.Equal(["light Off Blue"], _cooler.Commands);
    }

    [Fact]
    public async Task SwitchingTheFeatureOn_ConnectsAndTurnsAutoConnectOn()
    {
        Assert.False(_owner.AutoConnect);
        _cooler.InReach = true;

        Assert.True(await _service.TryReconnectOnFeatureEnableAsync());
        Assert.True(_owner.AutoConnect);
        Assert.Equal(3, _cooler.Commands.Count);
    }

    [Fact]
    public async Task ALostLink_IsReportedOnce_AndEndsStandby()
    {
        var states = new List<State>();
        int attached = 0;
        _service.ConnectionStateChanged += (_, state) => states.Add(state);
        _service.AttachedChanged += (_, _) => attached++;

        _cooler.Connect(true);
        await _service.EnterStandbyAsync();
        Assert.True(_service.IsStandby);
        _cooler.Connect(false);

        Assert.Equal([State.Connected, State.Disconnected], states);
        Assert.Equal(2, attached);
        Assert.False(_service.IsStandby);
        Assert.False(_service.IsConnected);
    }

    [Fact]
    public void TheLastCoolerIsKept()
    {
        _owner.Remember("42");

        Assert.Equal("42", ((ILaptopCoolerOwner)new HydroUIService(_document, _ => null)).LastAddress);
    }

    [Fact]
    public async Task ALaptopWithoutACooler_NeverConnects()
    {
        using var service = new HydroUIService(_document, ((IDeviceVendor)new GenericDeviceVendor()).CreateCooler);

        Assert.False(await service.TryAutoConnectAsync());
        Assert.False(await service.TryReconnectOnFeatureEnableAsync());
        Assert.Empty(await service.DiscoverDevicesAsync(1));
        await service.DisconnectAsync();
        service.SetUserDisconnected();
        Assert.False(service.IsConnected);
        Assert.Equal(FlowStatus.Off, service.FlowStatus);
        Assert.Throws<InvalidOperationException>(() => { _ = service.WriteFanModeAsync(FanSpeed.Percent50); });
    }

    private sealed class FakeCooler : ILaptopCooler
    {
        public List<string> Commands { get; } = [];
        public bool InReach { get; set; }

        public bool IsConnected { get; private set; }
        public string DeviceName => "Fake";
        public string? FirmwareVersion => null;
        public FlowStatus Flow => FlowStatus.Ok;

        public event EventHandler<bool>? ConnectionChanged;
        public event EventHandler<FlowStatus>? FlowChanged { add { } remove { } }
        public event EventHandler<string>? FirmwareVersionReceived { add { } remove { } }

        public void Connect(bool on)
        {
            IsConnected = on;
            ConnectionChanged?.Invoke(this, on);
        }

        public Task<bool> ConnectAnyAsync()
        {
            if (InReach)
                Connect(true);
            return Task.FromResult(InReach);
        }

        public Task<bool> ConnectAsync(string address) => ConnectAnyAsync();
        public Task<bool> ReconnectAsync() => ConnectAnyAsync();
        public Task<List<WaterCoolerDeviceInfo>> FindAsync(int timeoutMs, string? address) => Task.FromResult(new List<WaterCoolerDeviceInfo>());
        public Task DisconnectAsync() => Task.CompletedTask;
        public void StopReconnecting() { }

        public Task<bool> SetPumpAsync(PumpVoltage voltage) => Note($"pump {voltage}");
        public Task RampPumpAsync(PumpVoltage voltage) => Note($"ramp {voltage}");
        public Task<bool> SetFanAsync(FanSpeed speed) => Note($"fan {speed}");
        public Task<bool> SetLightAsync(RgbState mode, RgbColor color) => Note($"light {mode} {color}");
        public Task SleepAsync() => Note("sleep");
        public Task FillAsync(CancellationToken cancellationToken, Action<int>? onCycle) => Note("fill");
        public void Dispose() { }

        private Task<bool> Note(string command)
        {
            Commands.Add(command);
            return Task.FromResult(true);
        }
    }
}