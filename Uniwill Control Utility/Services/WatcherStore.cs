using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The watcher hub's rule store (story U-201): the config document
    /// "watchers". The WatcherRule record IS the document shape - no second schema.
    ///
    /// The rules reference profiles and exe names, not Settings-style slot
    /// indices, so they are machine-portable; unreadable content is not
    /// silently rewritten: it is set aside (the user's rules are user data)
    /// and the hub starts with an empty, valid set.
    /// </summary>
    public sealed class WatcherStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly object _gate = new();
        private readonly ConfigDocument _document;
        private List<WatcherRule> _rules = new();

        /// <summary>Raised after Save (the hub reloads its live set and
        /// re-decides the fps lease; the page raises it by saving).</summary>
        public event Action? Changed;

        public WatcherStore()
            : this(ConfigDocument.Named("watchers"))
        {
        }

        public WatcherStore(ConfigDocument document) => _document = document;

        /// <summary>The current rules (snapshot copy; mutate by saving).</summary>
        public IReadOnlyList<WatcherRule> Rules
        {
            get { lock (_gate) return new List<WatcherRule>(_rules); }
        }

        /// <summary>Load the stored rules (called once at hub start).</summary>
        public void Load()
        {
            List<WatcherRule> loaded = new();
            string? text = _document.Read();
            try
            {
                if (text is not null)
                {
                    List<WatcherRule>? parsed =
                        JsonSerializer.Deserialize<List<WatcherRule>>(text, JsonOptions);

                    if (parsed is null)
                        throw new InvalidDataException("the watcher rules deserialized to null");

                    foreach (WatcherRule rule in parsed)
                    {
                        string? why = WatcherPolicy.Validate(rule);
                        if (why is not null)
                        {
                            Log.Warning("[Watcher] dropped rule '{Name}': {Why}", rule.Name, why);
                            continue;
                        }
                        loaded.Add(rule with { CooldownSeconds = Math.Max(1, rule.CooldownSeconds) });
                    }

                    if (loaded.Count > WatcherPolicy.MaxRules)
                        loaded = loaded.GetRange(0, WatcherPolicy.MaxRules);
                }
            }
            catch (Exception ex)
            {
                // User data: keep the broken rules, start clean, say so loudly.
                _document.SetAside(text!);
                Log.Warning(ex, "[Watcher] the watcher rules are unreadable - set aside as {Name}.unreadable, starting empty", _document.Name);
                loaded.Clear();
            }

            lock (_gate) _rules = loaded;
        }

        /// <summary>Persist the full set (the page saves the edited list).
        /// Every rule goes through the policy's validation; a rule that does
        /// not validate throws with the reason (the page surfaces it).</summary>
        public void Save(IReadOnlyList<WatcherRule> rules)
        {
            if (rules.Count > WatcherPolicy.MaxRules)
                throw new InvalidOperationException(
                    LocalizationService.Format("At most {0} watcher rules.", WatcherPolicy.MaxRules));

            List<WatcherRule> sanitized = new(rules.Count);
            foreach (WatcherRule rule in rules)
            {
                string? why = WatcherPolicy.Validate(rule);
                if (why is not null)
                    throw new InvalidOperationException(
                        LocalizationService.Format("Rule '{0}': {1}", rule.Name, LocalizationService.Get(why)));

                sanitized.Add(rule with { CooldownSeconds = Math.Max(1, rule.CooldownSeconds) });
            }

            _document.Write(JsonSerializer.Serialize(sanitized, JsonOptions));

            lock (_gate) _rules = sanitized;

            Log.Information("[Watcher] saved {Count} watcher rule(s)", sanitized.Count);
            Changed?.Invoke();
        }
    }
}
