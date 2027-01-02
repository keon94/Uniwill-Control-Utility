using System.Diagnostics;
using OpenChassis.Core.Ec;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    // The keyboard's backlight, and the Fn and Win key locks.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Fn-key lock truth (U-108): 0x074E bit 4 (0x11 locked / 0x01
        /// unlocked, the open-revo encoding; field-verified on the lab box).
        /// </summary>
        public bool GetFnLockLocked()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return EcSwitchCodec.IsFnLockLocked(ReadECInternal(REG_FN_LOCK));
            }
        }

        /// <summary>
        /// Commands the Fn-key lock by a bit-scoped RMW (the codec returns
        /// every other bit of 0x074E unchanged). The result is the LOCK STATE
        /// the EC reads back - not whether the request took: the UI reflects
        /// the observed truth, and a success-shaped answer to an unlock
        /// command would render it as locked (the field defect this wording
        /// pins: success==state only when the command is ON).
        /// </summary>
        public bool SetFnLockLocked(bool locked)
        {
            EnsureInitialized();

            byte before, after;
            lock (_lock)
            {
                before = ReadECInternal(REG_FN_LOCK);
                byte want = EcSwitchCodec.FnLockByte(before, locked);
                if (before == want)
                {
                    after = before;
                }
                else
                {
                    WriteECInternal(REG_FN_LOCK, want);
                    after = ReadECInternal(REG_FN_LOCK);
                }
            }

            bool observed = EcSwitchCodec.IsFnLockLocked(after);
            DebugLog($"[KBD] UniwillEc: Fn lock -> {locked}: 0x{before:X2} -> 0x{after:X2}, observed={observed}");
            return observed;
        }

        /// <summary>
        /// Win-key lock truth (U-108): the EC status byte 0x0768 bit 0. The
        /// state lives in the EC, so it survives app restarts (acceptance a)
        /// — the app never re-applies it, it re-reads it.
        /// </summary>
        public bool GetWinLockLocked()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return EcSwitchCodec.IsWinLockLocked(ReadECInternal(REG_WINLOCK_STATUS));
            }
        }

        /// <summary>
        /// Commands the Win-key lock. The EC register is a STATUS byte —
        /// there is no "write the state" primitive: the act FIRES the
        /// trigger byte (0x0767 bit 0, self-consuming) which TOGGLES the
        /// lock. The lab-box probe fixed the honest shape: a fire flips the
        /// status within ~0.1 s, and a fire inside the firmware's debounce
        /// window is swallowed. So: fire ONLY on truth mismatch, exactly
        /// once per command, and verify by re-read. The result is the lock
        /// state the EC reports after the act.
        /// </summary>
        public bool SetWinLockLocked(bool locked)
        {
            EnsureInitialized();

            bool before;
            lock (_lock)
            {
                before = EcSwitchCodec.IsWinLockLocked(ReadECInternal(REG_WINLOCK_STATUS));
            }

            if (before == locked)
            {
                // Truth already agrees: no fire. Re-firing would toggle away
                // from the desired state - the trigger is a TOGGLE. The
                // answer is the OBSERVED state (which equals the request).
                return before;
            }

            lock (_lock)
            {
                byte trigger = ReadECInternal(REG_TRIGGER);
                WriteECInternal(REG_TRIGGER, EcSwitchCodec.WinLockTriggerByte(trigger));
            }

            // Verify by re-read: the queue is serial and the fire is once
            // per command, so no self-debounce; the poll only waits for the
            // firmware's own reaction (~0.1 s observed). The 2 s budget is
            // WALL-CLOCK, not an iteration count: a loaded machine stretches
            // each sleep, and a verb that overshot its budget would push the
            // caller's RPC timeout — the watchdog clock, not the scheduler,
            // bounds the wait.
            var budget = Stopwatch.StartNew();
            while (budget.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(200);

                bool now;
                lock (_lock)
                {
                    now = EcSwitchCodec.IsWinLockLocked(ReadECInternal(REG_WINLOCK_STATUS));
                }

                if (now == locked)
                {
                    DebugLog($"[KBD] UniwillEc: Win lock -> {locked}: fired trigger 0x{REG_TRIGGER:X4}, status verified");
                    return now;   // the OBSERVED state (equals the request here)
                }
            }

            DebugLog($"[KBD] UniwillEc: Win lock -> {locked}: fired trigger 0x{REG_TRIGGER:X4}, status 0x{REG_WINLOCK_STATUS:X4} NOT verified");
            return GetWinLockLocked();   // the answer is the state, not success
        }
    }
}
