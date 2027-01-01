using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UCU.Contracts;
using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Runs what the Keyboard and Light Bar pages hold on their devices, on handles of its own.
    /// Selecting a profile puts it on its page first (<see cref="LightingProfiles"/>).
    /// </summary>
    public static class LightingApplier
    {
        private static readonly object KeyboardWrites = new();
        private static readonly object LightBarWrites = new();

        private static readonly Lazy<Task<bool>> s_hasLightBar = new(() => Task.Run(() =>
        {
            using ILaptopLighting? lighting = ThisLaptop.Vendor.OpenLighting();
            return lighting?.LightBar is not null;
        }));

        /// <summary>The machine has a front light bar: probed once.</summary>
        public static Task<bool> HasLightBarAsync() => s_hasLightBar.Value;

        /// <summary>Opens the lighting, and waits for it: after a cold boot the controller shows up late.</summary>
        public static async Task<ILaptopLighting?> OpenWhenReadyAsync()
        {
            if (!ThisLaptop.Supports(LaptopFeatures.Lighting))
                return null;

            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(500);
                if (await Task.Run(() => ThisLaptop.Vendor.OpenLighting()) is { } lighting)
                    return lighting;
            }
            return null;
        }

        /// <summary>
        /// Runs the Keyboard page's settings over whatever ran. They are read once it is this
        /// call's turn, so the last of several calls always leaves the newest settings running.
        /// </summary>
        /// <param name="byHand">The user just switched it, which counts for more than the page's "off on battery".</param>
        public static void RunKeyboard(bool byHand = false)
        {
            lock (KeyboardWrites)
            {
                KeyboardSettings settings = KeyboardSettingsService.Load();
                bool on = settings.PowerOn && (byHand || !(settings.AutoPowerOffOnBattery && OnBattery));

                if (App.GetService<BetterRgbStreamService>() is { } streamer)
                {
                    if (on && settings.Engine == KeyboardEngine.BetterRGB)
                    {
                        streamer.SetParams(settings);
                        if (!streamer.IsRunning)
                            streamer.StartEngine("lighting-profile");
                        return;
                    }

                    // It holds the endpoint the firmware's effects are written to. Stopping gives
                    // a synced light bar back to its page, unless a game holds it.
                    bool gameHoldsLightBar = App.GetService<DeviceApplier>()?.IsLightBarOverridden == true;
                    streamer.StopEngine(gameHoldsLightBar ? "adaptive-override" : "lighting-profile");
                }

                try
                {
                    using ILaptopLighting? lighting = ThisLaptop.Vendor.OpenLighting();
                    if (lighting is null)
                        return;

                    if (on)
                        WriteKeyboard(lighting.Keyboard, settings);
                    else
                        lighting.Keyboard.TurnOff();
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogError(ex, "[Lighting] could not write the keyboard backlight");
                    PresetApplyReport.Fail(PresetPart.Lighting, ex.Message);
                }
            }
        }

        /// <summary>Lights the keyboard with its controller's own means, whatever engine the settings name.</summary>
        public static void WriteKeyboard(IKeyboardBacklight keyboard, KeyboardSettings settings)
        {
            int brightness = settings.Brightness * 100 / 7;
            if (settings.PerKeyMode && !string.IsNullOrEmpty(settings.PerKeyColors))
            {
                keyboard.TurnOn(0, 0, 0, brightness); // on, but dark until its keys have their colours
                keyboard.ShowKeys(settings.GetPerKeyColors());
                return;
            }

            // The firmware takes a direction only once it has settled after power-on.
            if (settings.Direction != KeyboardDirection.LeftRight && settings.EffectMode != KeyboardEffect.Rainbow)
                Thread.Sleep(500);
            keyboard.RunEffect(settings.EffectMode, settings.ColorR, settings.ColorG, settings.ColorB, brightness,
                settings.Speed, settings.Direction, settings.TouchReactive);

            int size = settings.EffectMode.PaletteSize();
            if (size == 0)
                return;

            List<(byte, byte, byte)> colors = Palette(settings.MultiColors, size);
            if (settings.EffectMode == KeyboardEffect.Marquee)
                colors.Reverse();
            keyboard.SetPalette(colors);
        }

        private static readonly (byte, byte, byte)[] DefaultPalette =
        {
            (255, 0, 0),
            (255, 123, 0),
            (255, 183, 0),
            (0, 255, 0),
            (0, 255, 255),
            (0, 0, 255),
            (139, 0, 255),
        };

        /// <summary>
        /// <paramref name="count"/> colours of "#RRGGBB,#RRGGBB,...". One that does not read is
        /// skipped, and the default palette fills in for those missing, as on the Keyboard page.
        /// </summary>
        private static List<(byte R, byte G, byte B)> Palette(string list, int count)
        {
            var colors = new List<(byte, byte, byte)>();
            foreach (string entry in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(entry.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                    colors.Add(((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            }

            while (colors.Count < count)
                colors.Add(DefaultPalette[colors.Count % DefaultPalette.Length]);
            return colors.Take(count).ToList();
        }

        /// <summary>The Light Bar page's settings, under its selected profile.</summary>
        public static LightingProfile<LightBarLighting> PageLightBar() => new(Settings.Default.LightBarProfile, new LightBarLighting
        {
            Power = Settings.Default.LightBarEnabled,
            ColorR = Settings.Default.LightBarR,
            ColorG = Settings.Default.LightBarG,
            ColorB = Settings.Default.LightBarB,
            Brightness = Settings.Default.LightBarBrightness,
            Effect = Settings.Default.LightBarEffectIndex,
            Speed = Settings.Default.LightBarSpeed,
        });

        /// <summary>Raised when a profile was put on the Light Bar page, on the thread that did.</summary>
        public static event EventHandler? PageLightBarChanged;

        public static void SavePageLightBar(LightingProfile<LightBarLighting> profile)
        {
            LightBarLighting lightBar = profile.Look;
            Settings.Default.LightBarProfile = profile.Name;
            Settings.Default.LightBarEnabled = lightBar.Power;
            Settings.Default.LightBarR = lightBar.ColorR;
            Settings.Default.LightBarG = lightBar.ColorG;
            Settings.Default.LightBarB = lightBar.ColorB;
            Settings.Default.LightBarBrightness = Math.Clamp(lightBar.Brightness, 10, 100);
            Settings.Default.LightBarEffectIndex = Math.Clamp(lightBar.Effect, 0, 5);
            Settings.Default.LightBarSpeed = Math.Clamp(lightBar.Speed, 0, 11);
            Settings.Default.Save();
            PageLightBarChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>
        /// Runs the Light Bar page's settings, read once it is this call's turn. A keyboard
        /// streaming to the strip keeps it, and gives it back here when it stops.
        /// </summary>
        /// <param name="byHand">The user just switched it, which counts for more than the page's "off on battery".</param>
        public static void RunLightBar(bool byHand = false)
        {
            lock (LightBarWrites)
            {
                if (App.GetService<BetterRgbStreamService>()?.IsLightBarSyncActive == true)
                    return;

                LightBarLighting lightBar = PageLightBar().Look;
                if (!byHand && Settings.Default.LightBarAutoPowerOffOnBattery && OnBattery)
                    lightBar.Power = false;
                WriteLightBar(lightBar);
            }
        }

        public static void TurnLightBarOff()
        {
            lock (LightBarWrites)
                WriteLightBar(new LightBarLighting { Power = false });
        }

        private static void WriteLightBar(LightBarLighting lightBar)
        {
            using ILaptopLighting? lighting = ThisLaptop.Vendor.OpenLighting();
            if (lighting?.LightBar is { } strip)
                WriteLightBar(strip, lightBar);
        }

        /// <param name="alreadyOn">The strip is lit and only changes its look.</param>
        public static void WriteLightBar(ILightBar strip, LightBarLighting lightBar, bool alreadyOn = false)
        {
            try
            {
                if (!lightBar.Power)
                {
                    strip.TurnOff();
                    return;
                }

                var effect = (LightBarEffect)Math.Clamp(lightBar.Effect, 0, 5);
                int brightness = Math.Clamp(lightBar.Brightness, 10, 100);
                if (alreadyOn)
                    strip.Update(lightBar.ColorR, lightBar.ColorG, lightBar.ColorB, brightness, effect, lightBar.Speed);
                else
                    strip.TurnOn(lightBar.ColorR, lightBar.ColorG, lightBar.ColorB, brightness, effect, lightBar.Speed);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "[Lighting] could not write the light bar");
                PresetApplyReport.Fail(PresetPart.Lighting, ex.Message);
            }
        }

        /// <summary>The pages can keep their lights off on battery, whatever profile runs.</summary>
        private static bool OnBattery =>
            System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
    }
}