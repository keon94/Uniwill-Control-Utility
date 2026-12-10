using System;
using System.Threading;
using System.Threading.Tasks;

namespace Uniwill_Control_Utility.Services.Hydro
{
    /// <summary>
    /// Runs one Bluetooth LE operation with a deadline.
    ///
    /// WinRT GATT calls can hang for good on a link that came up half-way (field case,
    /// 2026-12-10: right after a UCU relaunch, a connect attempt held the cooler's link
    /// open through its GattSession but never finished, so UCU had no session and the
    /// cooler, being connected, stopped advertising for the watcher to see). Every step
    /// of a connect therefore gets a deadline: the operation is asked to cancel, and the
    /// caller is released even if the operation ignores the request, so the cleanup that
    /// lets go of the link always runs.
    /// </summary>
    internal static class BleStep
    {
        /// <summary>
        /// Awaits <paramref name="operation"/> for at most <paramref name="timeout"/>.
        /// Throws <see cref="TimeoutException"/> naming <paramref name="step"/> when the deadline passes.
        /// </summary>
        public static async Task<T> RunAsync<T>(
            Func<CancellationToken, Task<T>> operation, TimeSpan timeout, string step)
        {
            using var deadline = new CancellationTokenSource(timeout);
            Task<T>? pending = null;
            try
            {
                pending = operation(deadline.Token);
                return await pending.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                // A result that arrives after the caller gave up has no owner: a late
                // GattSession or device handle would hold the link, so release it.
                if (pending != null)
                    DisposeLateResult(pending);
                throw new TimeoutException($"{step} did not finish within {timeout.TotalSeconds:0.#} s");
            }
        }

        private static void DisposeLateResult<T>(Task<T> pending) =>
            _ = pending.ContinueWith(
                t => (t.Result as IDisposable)?.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
    }
}
