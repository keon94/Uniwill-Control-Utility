using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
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
            try
            {
                using var hid = new KeyboardHidService();
                return hid.Open() && hid.IsLightBarAvailable;
            }
            catch (Exception)
            {
                return false; // no ITE HID device
            }
        }));

        /// <summary>The machine has a front light bar: probed once.</summary>
        public static Task<bool> HasLightBarAsync() => s_hasLightBar.Value;

        /// <summary>
        /// Runs the Keyboard page's settings over whatever ran. They are read once it is this
        /// call's turn, so the last of several calls always leaves the newest settings running.
        /// </summary>
        public static void RunKeyboard()
        {
            lock (KeyboardWrites)
            {
                KeyboardSettings settings = KeyboardSettingsService.Load();
                bool on = settings.PowerOn && !(settings.AutoPowerOffOnBattery && OnBattery);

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
                    using var hid = new KeyboardHidService();
                    if (!hid.Open())
                        return;

                    if (on)
                        WriteKeyboard(hid, settings);
                    else
                        hid.TurnOff();
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogError(ex, "[Lighting] could not write the keyboard backlight");
                }
            }
        }

        private static void WriteKeyboard(KeyboardHidService hid, KeyboardSettings settings)
        {
            int brightness = settings.Brightness * 100 / 7;
            if (settings.PerKeyMode && !string.IsNullOrEmpty(settings.PerKeyColors))
            {
                hid.SetPerKeyBrightness(brightness);
                hid.SendAllPerKeyColorsFromDict(settings.GetPerKeyColors());
                return;
            }

            // The firmware's own Rainbow leaves the leftmost columns dark.
            if (settings.EffectMode == KeyboardEffect.Rainbow)
            {
                hid.SendRainbowEffect(brightness);
                return;
            }

            // The firmware takes a direction only once it has settled after power-on.
            if (settings.Direction != KeyboardDirection.LeftRight)
                Thread.Sleep(500);
            hid.TurnOnWithEffect(settings.ColorR, settings.ColorG, settings.ColorB, brightness,
                settings.EffectMode, settings.Speed, settings.Direction, settings.TouchReactive);

            int palette = Views.Pages.Keyboard.IsMultiColor7Effect(settings.EffectMode) ? 7
                : Views.Pages.Keyboard.IsMultiColor4Effect(settings.EffectMode) ? 4 : 0;
            if (palette == 0)
                return;

            List<Color> colors = Palette(settings.MultiColors, palette);
            if (settings.EffectMode == KeyboardEffect.Marquee)
                colors.Reverse();
            hid.SetMultiColor(colors);
        }

        private static readonly Color[] DefaultPalette =
        {
            Color.FromRgb(255, 0, 0),
            Color.FromRgb(255, 123, 0),
            Color.FromRgb(255, 183, 0),
            Color.FromRgb(0, 255, 0),
            Color.FromRgb(0, 255, 255),
            Color.FromRgb(0, 0, 255),
            Color.FromRgb(139, 0, 255),
        };

        /// <summary>
        /// <paramref name="count"/> colours of "#RRGGBB,#RRGGBB,...". One that does not read is
        /// skipped, and the default palette fills in for those missing, as on the Keyboard page.
        /// </summary>
        public static List<Color> Palette(string list, int count)
        {
            var colors = new List<Color>();
            foreach (string entry in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(entry.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                    colors.Add(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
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
        public static void RunLightBar()
        {
            lock (LightBarWrites)
            {
                if (App.GetService<BetterRgbStreamService>()?.IsLightBarSyncActive == true)
                    return;

                LightBarLighting lightBar = PageLightBar().Look;
                if (Settings.Default.LightBarAutoPowerOffOnBattery && OnBattery)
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
            try
            {
                using var hid = new KeyboardHidService();
                if (hid.Open() && hid.IsLightBarAvailable)
                    WriteLightBar(hid, lightBar);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "[Lighting] could not write the light bar");
            }
        }

        public static void WriteLightBar(KeyboardHidService hid, LightBarLighting lightBar)
        {
            try
            {
                if (!lightBar.Power)
                {
                    hid.LightBarTurnOff();
                    return;
                }

                // Effects 1-6 in list order; the speed byte runs fast to slow.
                byte effect = (byte)(Math.Clamp(lightBar.Effect, 0, 5) + 1);
                byte speed = (byte)(11 - Math.Clamp(lightBar.Speed, 0, 11));
                int brightness = Math.Clamp(lightBar.Brightness, 10, 100);
                hid.LightBarTurnOn(lightBar.ColorR, lightBar.ColorG, lightBar.ColorB, brightness);
                hid.LightBarSetEffect(effect, speed, brightness);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to write the light bar");
            }
        }

        /// <summary>The pages can keep their lights off on battery, whatever profile runs.</summary>
        private static bool OnBattery =>
            System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
    }
}