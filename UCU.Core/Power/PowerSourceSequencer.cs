using System.Threading;

namespace UCU.Core.Power
{
    /// <summary>
    /// Orders the app's reactions to the charger being plugged in or pulled out.
    ///
    /// Each handler that reacts to a power-source change takes a ticket for the line state
    /// it saw. A change to the other state supersedes every older ticket: its
    /// <see cref="PowerSourceTicket.IsCurrent"/> turns false and its token is cancelled, so
    /// a late step of the old handler can tell it is stale and stand down. Without this, a
    /// quick replug let the battery handler's dGPU disable land seconds after the AC preset
    /// (2026-12-10 22:57), and the reverse could happen as well.
    ///
    /// A repeated report of the same state returns the current ticket again. Windows raises
    /// StatusChange for battery percentage changes too, and two listeners of one change
    /// (the AC/DC automation and the watcher hub) must share it rather than cancel each other.
    /// </summary>
    public sealed class PowerSourceSequencer
    {
        private readonly object _lock = new();
        private PowerSourceTicket? _current;
        private CancellationTokenSource? _currentCancellation;
        private long _generation;

        /// <summary>The ticket of the newest change; null before the first one.</summary>
        public PowerSourceTicket? Current
        {
            get { lock (_lock) return _current; }
        }

        /// <summary>
        /// Records the line state a handler observed and returns the ticket it acts under:
        /// the current one for the same state, a new one (superseding the old) for the other.
        /// </summary>
        public PowerSourceTicket Observe(bool onAc)
        {
            CancellationTokenSource? superseded;
            PowerSourceTicket ticket;

            lock (_lock)
            {
                if (_current is { } current && current.OnAc == onAc)
                    return current;

                superseded = _currentCancellation;
                _currentCancellation = new CancellationTokenSource();
                long generation = Interlocked.Increment(ref _generation);
                ticket = new PowerSourceTicket(this, generation, onAc, _currentCancellation.Token);
                _current = ticket;
            }

            // Outside the lock: Cancel runs the registered callbacks inline. The source is
            // not disposed, so a late reader of the old token still sees it cancelled.
            superseded?.Cancel();
            return ticket;
        }

        internal bool IsCurrent(long generation) => Interlocked.Read(ref _generation) == generation;
    }

    /// <summary>
    /// One power-source change as a handler saw it. Handlers check <see cref="Holds"/>
    /// before each step with a lasting effect (a preset, the dGPU toggle), and hand
    /// <see cref="Token"/> to work that queues (the preset arbiter).
    /// </summary>
    public sealed class PowerSourceTicket
    {
        private readonly PowerSourceSequencer _owner;

        internal PowerSourceTicket(PowerSourceSequencer owner, long generation, bool onAc, CancellationToken token)
        {
            _owner = owner;
            Generation = generation;
            OnAc = onAc;
            Token = token;
        }

        /// <summary>Increases by one with every change of state.</summary>
        public long Generation { get; }

        /// <summary>The state this change moved to: true for AC, false for battery.</summary>
        public bool OnAc { get; }

        /// <summary>Cancelled once a newer change of state supersedes this one.</summary>
        public CancellationToken Token { get; }

        /// <summary>False once a newer change of state superseded this one.</summary>
        public bool IsCurrent => _owner.IsCurrent(Generation);

        /// <summary>
        /// True while this is still the newest change and the line, read again just now,
        /// still reports its state. A line that disagrees means a newer change is on its
        /// way, and the step belongs to that one. <paramref name="liveOnAc"/> null (the line
        /// could not be read) trusts the ticket.
        /// </summary>
        public bool Holds(bool? liveOnAc) => IsCurrent && (liveOnAc is null || liveOnAc == OnAc);
    }
}
