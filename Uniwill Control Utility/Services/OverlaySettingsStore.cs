using System;
using System.Text.Json;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    public sealed class OverlaySettingsStore
    {
        private readonly object _sync = new();
        private readonly ConfigDocument _document = ConfigDocument.Named("overlay");
        private OverlayOptions _current;

        public OverlaySettingsStore() => _current = Load();

        public OverlayOptions Current
        {
            get
            {
                lock (_sync)
                    return _current with { };
            }
        }

        public void Save(OverlayOptions options)
        {
            OverlayOptions validated = options with
            {
                RefreshIntervalMs = Math.Clamp(options.RefreshIntervalMs, 100, 5000)
            };

            lock (_sync)
            {
                _document.Write(JsonSerializer.Serialize(validated));
                _current = validated;
            }
        }

        private OverlayOptions Load()
        {
            try
            {
                if (_document.Read() is { } json && JsonSerializer.Deserialize<OverlayOptions>(json) is { } loaded)
                    return loaded;
            }
            catch
            {
                // Unreadable settings: fall back to the defaults.
            }

            return new OverlayOptions();
        }
    }
}
