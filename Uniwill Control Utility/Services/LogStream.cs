using System;
using System.Collections.Generic;
using System.IO;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>One app log entry as the Logs page shows it.</summary>
    internal sealed record LogLine(LogEventLevel Level, string Text);

    /// <summary>
    /// The app log as a live stream for the Logs page. It is a Serilog sink beside the file
    /// sink, so it sees exactly what the file gets (the same level switch). It keeps this
    /// session's last <see cref="Capacity"/> entries and pushes each new one to the attached
    /// listeners; nothing reads the file.
    /// </summary>
    internal sealed class LogStream : ILogEventSink
    {
        public const int Capacity = 5000;

        public static LogStream Instance { get; } = new();

        // The file's layout, minus the date and zone: the page is about this session.
        private readonly MessageTemplateTextFormatter _format =
            new("{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}");

        private readonly Queue<LogLine> _lines = new();
        private readonly List<Action<LogLine>> _listeners = new();
        private readonly object _gate = new();

        public void Emit(LogEvent logEvent)
        {
            using var text = new StringWriter();
            _format.Format(logEvent, text);
            var line = new LogLine(logEvent.Level, text.ToString().TrimEnd());

            // Listeners run under the lock, so Attach's snapshot and the stream never miss or
            // repeat a line. They must only hand the line off (the page posts to its dispatcher).
            lock (_gate)
            {
                _lines.Enqueue(line);
                if (_lines.Count > Capacity)
                    _lines.Dequeue();

                foreach (Action<LogLine> listener in _listeners)
                    listener(line);
            }
        }

        /// <summary>Starts pushing new entries to <paramref name="listener"/>; returns the ones so far.</summary>
        public IReadOnlyList<LogLine> Attach(Action<LogLine> listener)
        {
            lock (_gate)
            {
                _listeners.Add(listener);
                return _lines.ToArray();
            }
        }

        public void Detach(Action<LogLine> listener)
        {
            lock (_gate)
                _listeners.Remove(listener);
        }
    }
}
