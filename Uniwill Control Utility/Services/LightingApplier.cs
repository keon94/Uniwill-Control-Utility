using System;
using System.Threading.Tasks;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Writes the keyboard backlight and the light bar as a preset or a game sets them. The
    /// keyboard goes through <see cref="DeviceApplier"/>, which also stores it as the Keyboard
    /// page's settings; the light bar is written on the handle given.
    /// </summary>
    public static class LightingApplier
    {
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

        public static void ApplyKeyboard(DeviceApplier devices, KeyboardLighting keyboard)
        {
            if (keyboard.BetterRgb.Enabled)
            {
                devices.ApplyBetterRgbFromPreset(keyboard.BetterRgb);
                return;
            }

            // The slider runs slow to fast; the firmware's byte runs fast to slow.
            byte speed = (byte)(10 - Math.Clamp((int)keyboard.EffectSpeed, 1, 10));
            devices.ApplyKeyboardFromPreset(
                keyboard.PerKeyMode, keyboard.Brightness, false, 0,
                keyboard.EffectMode, speed, keyboard.Direction,
                keyboard.ColorR, keyboard.ColorG, keyboard.ColorB,
                keyboard.MultiColors, keyboard.PerKeyMode ? keyboard.PerKeyColors : null);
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

        /// <summary>The Light Bar page's own settings.</summary>
        public static LightBarLighting PageLightBar() => new()
        {
            Power = Settings.Default.LightBarEnabled,
            ColorR = Settings.Default.LightBarR,
            ColorG = Settings.Default.LightBarG,
            ColorB = Settings.Default.LightBarB,
            Brightness = Settings.Default.LightBarBrightness,
            Effect = Settings.Default.LightBarEffectIndex,
            Speed = Settings.Default.LightBarSpeed,
        };

        /// <summary>
        /// A preset's light bar: stored as the Light Bar page's settings, so the page shows what
        /// runs, then written on a handle of its own.
        /// </summary>
        public static void ApplyLightBar(LightBarLighting lightBar)
        {
            Settings.Default.LightBarEnabled = lightBar.Power;
            Settings.Default.LightBarR = lightBar.ColorR;
            Settings.Default.LightBarG = lightBar.ColorG;
            Settings.Default.LightBarB = lightBar.ColorB;
            Settings.Default.LightBarBrightness = Math.Clamp(lightBar.Brightness, 10, 100);
            Settings.Default.LightBarEffectIndex = Math.Clamp(lightBar.Effect, 0, 5);
            Settings.Default.LightBarSpeed = Math.Clamp(lightBar.Speed, 0, 11);
            Settings.Default.Save();

            try
            {
                using var hid = new KeyboardHidService();
                if (hid.Open() && hid.IsLightBarAvailable)
                    WriteLightBar(hid, lightBar);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to apply a preset's light bar");
            }
        }
    }
}
