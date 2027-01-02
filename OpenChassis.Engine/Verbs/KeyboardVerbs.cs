using OpenChassis.Contracts;

namespace OpenChassis.Engine
{
    /// <summary>The Windows-key and Fn-key locks. The app drives the keyboard's light over HID.</summary>
    internal static class KeyboardVerbs
    {
        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate)
        {
            // The EC keeps the locks while the app restarts, so the app reads them and never
            // re-applies them (U-108).
            add(EngineVerbs.Keyboard.GetWinLock, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire(ec => ec.KeyboardLocks).GetWinLockLocked()));

            add(EngineVerbs.Keyboard.SetWinLock, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(gate.Acquire(ec => ec.KeyboardLocks).SetWinLockLocked(dto.Enabled));
            });

            add(EngineVerbs.Keyboard.GetFnLock, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire(ec => ec.KeyboardLocks).GetFnLockLocked()));

            add(EngineVerbs.Keyboard.SetFnLock, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(gate.Acquire(ec => ec.KeyboardLocks).SetFnLockLocked(dto.Enabled));
            });
        }
    }
}
