using System;
using System.Linq;
using System.Windows.Controls;
using UCU.GpuTuners;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// Fills a ComboBox with an external GPU tuner's profiles, for the Presets page and
    /// Adaptive Mode alike. Each item's Tag is the profile id; the first item's is null.
    /// </summary>
    public static class GpuTunerProfilePicker
    {
        /// <summary>
        /// Lists <paramref name="emptyLabel"/> first, then the tool's profiles, and selects
        /// <paramref name="profileId"/>. An id the tool no longer has stays listed by its id,
        /// so a save does not quietly drop it. A tool without profiles shows one disabled
        /// "Default": it has a single setup to apply.
        /// </summary>
        public static void Fill(ComboBox picker, IExternalGpuTuner tuner, string? profileId, string emptyLabel)
        {
            picker.Items.Clear();
            picker.IsEnabled = tuner.SupportsProfiles;
            if (!tuner.SupportsProfiles)
            {
                picker.Items.Add(new ComboBoxItem { Content = LocalizationService.Get("Default"), Tag = null });
                picker.SelectedIndex = 0;
                return;
            }

            picker.Items.Add(new ComboBoxItem { Content = emptyLabel, Tag = null });
            foreach (GpuTunerProfile profile in tuner.Profiles())
                picker.Items.Add(new ComboBoxItem { Content = profile.Name, Tag = profile.Id });

            var match = picker.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Tag as string, profileId, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                match = new ComboBoxItem { Content = profileId, Tag = profileId };
                picker.Items.Add(match);
            }

            picker.SelectedItem = match;
        }

        /// <summary>What "no profile" means for a preset: the system's profile, by name, or none.</summary>
        public static string SystemLabel(IExternalGpuTuner tuner) =>
            GpuTuner.SystemProfileId is not { } id ? LocalizationService.Get("None")
            : LocalizationService.Format("System ({0})", tuner.Profiles().FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id);

        /// <summary>The selected profile's id; null for the first item.</summary>
        public static string? SelectedId(ComboBox picker) => (picker.SelectedItem as ComboBoxItem)?.Tag as string;
    }
}
