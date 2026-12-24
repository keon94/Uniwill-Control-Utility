using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Runs one background job at a time, and only the newest one asked for. A newer job
    /// cancels the older one and starts when it has ended. The token only asks: a job past the
    /// point where it may be abandoned finishes first.
    /// </summary>
    internal sealed class NewestJob
    {
        private readonly object _lock = new();
        private CancellationTokenSource _cancel = new();
        private Task _last = Task.CompletedTask;

        /// <summary>Starts <paramref name="job"/> in place of whatever is pending.</summary>
        public void Start(Func<CancellationToken, Task> job)
        {
            lock (_lock)
            {
                _cancel.Cancel();
                _cancel = new CancellationTokenSource();
                _last = RunAfterAsync(_last, job, _cancel.Token);
            }
        }

        /// <summary>Drops the pending job; completes once nothing is running.</summary>
        public Task WithdrawAsync()
        {
            lock (_lock)
            {
                _cancel.Cancel();
                return _last;
            }
        }

        // Never faults: the next job and WithdrawAsync await it.
        private static async Task RunAfterAsync(Task previous, Func<CancellationToken, Task> job, CancellationToken ct)
        {
            await previous.ConfigureAwait(false);
            try
            {
                await Task.Run(() => job(ct), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // a newer job, or a withdrawal
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "A background job failed");
            }
        }
    }
}
