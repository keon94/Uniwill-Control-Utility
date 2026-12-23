using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Runs one background job at a time. A running job always finishes; of those asked for
    /// meanwhile, only the newest runs.
    /// </summary>
    internal sealed class NewestJob
    {
        private readonly object _lock = new();
        private CancellationTokenSource _cancel = new();
        private Task _last = Task.CompletedTask;

        /// <summary>Runs <paramref name="job"/> next, in place of one that has not started.</summary>
        public void Start(Func<Task> job)
        {
            lock (_lock)
            {
                _cancel.Cancel();
                _cancel = new CancellationTokenSource();
                _last = RunAfterAsync(_last, job, _cancel.Token);
            }
        }

        /// <summary>Drops a job that has not started; completes once nothing is running.</summary>
        public Task WithdrawAsync()
        {
            lock (_lock)
            {
                _cancel.Cancel();
                return _last;
            }
        }

        // Never faults: the next job and WithdrawAsync await it.
        private static async Task RunAfterAsync(Task previous, Func<Task> job, CancellationToken ct)
        {
            await previous.ConfigureAwait(false);
            try
            {
                await Task.Run(job, ct).ConfigureAwait(false);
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
