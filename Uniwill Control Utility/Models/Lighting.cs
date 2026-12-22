using System;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// The keyboard backlight as a preset or a game sets it: a firmware effect, per-key colours
    /// (<see cref="PerKeyMode"/>), or the BetterRGB streamer (<see cref="BetterRgb"/> enabled).
    /// </summary>
    public sealed class KeyboardLighting
    {
        public bool PerKeyMode { get; set; }
        public int Brightness { get; set; } = 5;              // firmware 1-7
        public string EffectMode { get; set; } = "Static";
        public byte EffectSpeed { get; set; } = 5;            // 1-10, faster to the right
        public string Direction { get; set; } = "LeftRight";
        public byte ColorR { get; set; }
        public byte ColorG { get; set; } = 255;
        public byte ColorB { get; set; } = 255;
        public string MultiColors { get; set; } = "";
        public string? PerKeyColors { get; set; }
        public AdaptiveBetterRgbSettings BetterRgb { get; set; } = new();

        /// <summary>The Keyboard page's settings in this shape; a preset's speed runs the other way.</summary>
        public static KeyboardLighting From(KeyboardSettings page) => new()
        {
            PerKeyMode = page.PerKeyMode,
            Brightness = page.Brightness,
            EffectMode = page.EffectMode.ToString(),
            EffectSpeed = (byte)Math.Clamp(10 - page.Speed, 1, 10),
            Direction = page.Direction.ToString(),
            ColorR = page.ColorR,
            ColorG = page.ColorG,
            ColorB = page.ColorB,
            MultiColors = page.MultiColors,
            PerKeyColors = page.PerKeyColors,
            BetterRgb = new AdaptiveBetterRgbSettings
            {
                Enabled = page.Engine == KeyboardEngine.BetterRGB,
                Mode = page.BetterRgbMode.ToString(),
                Fps = page.BetterRgbFps,
                BrightnessPercent = page.BrightnessPercent,
                LightBarSync = page.BetterRgbLightBarSync,
                BreathSpeed = page.BetterRgbBreathSpeed,
                BreathSmooth = page.BetterRgbBreathSmooth,
                BreathRandom = page.BetterRgbBreathRandom,
                BreathColor = page.BetterRgbBreathColor,
                WaveAngle = page.BetterRgbWaveAngle,
                WaveSpeed = page.BetterRgbWaveSpeed,
                SparkleSpeed = page.BetterRgbSparkleSpeed,
                SparkleDensity = page.BetterRgbSparkleDensity,
                ReactiveRandom = page.BetterRgbReactiveRandom,
                ReactiveDuration = page.BetterRgbReactiveDuration,
                ReactiveColor = page.BetterRgbReactiveColor,
                WheelReverse = page.BetterRgbWheelReverse,
                WheelSpeed = page.BetterRgbWheelSpeed,
                LightningSpeed = page.BetterRgbLightningSpeed,
                LightningSmooth = page.BetterRgbLightningSmooth,
                LightningWidth = page.BetterRgbLightningWidth,
                LightningConcurrent = page.BetterRgbLightningConcurrent,
                FlameSpeed = page.BetterRgbFlameSpeed,
                FlameSmooth = page.BetterRgbFlameSmooth,
                RainSpeed = page.BetterRgbRainSpeed,
                RainDensity = page.BetterRgbRainDensity,
                RainColors = page.BetterRgbRainColors,
                MatrixStyle = page.BetterRgbMatrixStyle,
                MatrixSpeed = page.BetterRgbMatrixSpeed,
                MatrixDensity = page.BetterRgbMatrixDensity,
                MatrixColors = page.BetterRgbMatrixColors,
                StaticLayout = page.BetterRgbStaticLayout,
                StaticZones = page.BetterRgbStaticZones,
                StaticZoneColors = page.BetterRgbStaticZoneColors,
                RippleRandom = page.BetterRgbRippleRandom,
                RippleSpeed = page.BetterRgbRippleSpeed,
                RippleWidth = page.BetterRgbRippleWidth,
                RippleColor = page.BetterRgbRippleColor,
                RainbowSpeed = page.BetterRgbRainbowSpeed,
                QuicksandSpeed = page.BetterRgbQuicksandSpeed,
                QuicksandScale = page.BetterRgbQuicksandScale,
                QuicksandColors = page.BetterRgbQuicksandColors,
                CurrentSpeed = page.BetterRgbCurrentSpeed,
                CurrentWidth = page.BetterRgbCurrentWidth,
                CurrentColors = page.BetterRgbCurrentColors,
            },
        };

        /// <summary>The streamer draws the light bar too: nothing else should write it.</summary>
        public bool DrivesLightBar => BetterRgb.Enabled && BetterRgb.LightBarSync;
    }

    /// <summary>The front light bar as a preset or a game sets it.</summary>
    public sealed class LightBarLighting
    {
        public bool Power { get; set; } = true;
        public byte ColorR { get; set; }
        public byte ColorG { get; set; } = 255;
        public byte ColorB { get; set; } = 255;
        public int Brightness { get; set; } = 100;  // 10-100
        public int Effect { get; set; }             // 0 Static, 1 Breathing, 2 Wave, 3 Loading, 4 Marquee, 5 Meteor
        public int Speed { get; set; } = 5;         // 0-11, faster to the right
    }
}
