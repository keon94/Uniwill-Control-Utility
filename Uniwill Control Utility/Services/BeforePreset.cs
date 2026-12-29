using System;
using Newtonsoft.Json;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// What a device page held before a preset put its own values there: the device's system value,
    /// for hardware that can't be read back. It goes back when a preset applies that sets none.
    /// Kept in the config store, so a restart never takes a preset's values for the user's.
    /// </summary>
    internal sealed class BeforePreset<T> where T : class
    {
        private readonly Func<ConfigDocument> _document;

        public BeforePreset(string document) : this(() => ConfigDocument.Named(document)) { }

        internal BeforePreset(Func<ConfigDocument> document) => _document = document;

        /// <summary>Null while no preset's values are on the page.</summary>
        public T? Read()
        {
            try
            {
                return _document().Read() is { } json ? JsonConvert.DeserializeObject<T>(json) : null;
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, $"[Presets] could not read the {typeof(T).Name} from before the preset");
                return null;
            }
        }

        /// <summary>Call before a preset writes its values. A second preset keeps the first note.</summary>
        public void Keep(Func<T> page)
        {
            if (Read() is null)
                Replace(page());
        }

        public void Replace(T value) => Change(document => document.Write(JsonConvert.SerializeObject(value)));

        /// <summary>The value to put back, no longer kept; null when there is nothing to put back.</summary>
        public T? Take()
        {
            T? value = Read();
            if (value is not null)
                Change(document => document.Delete());
            return value;
        }

        /// <summary>A store that fails must not stop a preset.</summary>
        private void Change(Action<ConfigDocument> write)
        {
            try
            {
                write(_document());
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, $"[Presets] could not store the {typeof(T).Name} from before the preset");
            }
        }
    }
}
