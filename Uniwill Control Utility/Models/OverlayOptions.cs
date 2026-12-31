namespace Uniwill_Control_Utility.Models
{
    /// <summary>What the overlay shows: each switch is a whole row or value.</summary>
    public record OverlayMetrics
    {
        public bool ShowPreset { get; init; }
        public bool ShowCpuRow { get; init; } = true;
        public bool ShowCpuFanRpm { get; init; }
        public bool ShowRamRow { get; init; } = true;
        public bool ShowGpuRow { get; init; } = true;
        public bool ShowGpuFanRpm { get; init; }
        public bool ShowGpuVoltage { get; init; }
        public bool ShowGpuLimit { get; init; }
        public bool ShowVramRow { get; init; } = true;
        public bool ShowFpsCurrent { get; init; } = true;
        public bool ShowFpsOnePercentLow { get; init; } = true;
        public bool ShowFpsPointOnePercentLow { get; init; } = true;

        // From HWiNFO64, and only while it shares them
        public bool ShowCpuVrm { get; init; }
        public bool ShowCpuVoltage { get; init; }
        public bool ShowCpuCurrent { get; init; }
        public bool ShowGpuHotSpot { get; init; }
        public bool ShowGpuCurrent { get; init; }

        // Peripheral rows
        public bool ShowHydroUi { get; init; } = true;
        public bool ShowFlydigi { get; init; } = true;
    }

    /// <summary>A game's own overlay (Adaptive Mode). The refresh interval and shortcuts stay the user's.</summary>
    public sealed record GameOverlay : OverlayMetrics
    {
        public GameOverlay() { }

        public GameOverlay(OverlayMetrics metrics) : base(metrics) { }

        public bool Show { get; init; } = true;
    }

    /// <summary>The user's overlay: the Overlay page's settings.</summary>
    public sealed record OverlayOptions : OverlayMetrics
    {
        public bool Enabled { get; init; }
        public bool ShowOnStartup { get; init; }
        public string ToggleOverlayHotkey { get; init; } = "Ctrl+Shift+O";
        public string ToggleContentsHotkey { get; init; } = "Ctrl+Shift+I";
        public int RefreshIntervalMs { get; init; } = 250;
    }
}
