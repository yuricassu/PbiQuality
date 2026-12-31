using System.Collections.Concurrent;

namespace PbiQuality.Tests.App;

/// <summary>Runs a test as the window runs: everything after an await comes back to one thread. View models are not safe without it.</summary>
internal static class UiThread
{
    public static Task Run(Func<Task> test)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var context = new OneThread();
            SynchronizationContext.SetSynchronizationContext(context);
            var running = test();
            running.ContinueWith(_ => context.Stop(), TaskScheduler.Default);
            try { context.Pump(); }
            catch (Exception ex) // from an event handler, which nobody awaits: without this it would end the whole test run
            {
                done.SetException(ex);
                return;
            }
            if (running.Exception is { } error) done.SetException(error.InnerExceptions);
            else if (running.IsCanceled) done.SetCanceled();
            else done.SetResult();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); // as the window: a control can be made in a test
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(60)); // an await that never comes back must fail, not hang
    }

    /// <summary>Waits for something another thread does. A test that waits for ever says nothing; this one fails.</summary>
    public static async Task Until(Func<bool> happened)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !happened(); await Task.Delay(1))
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("O que o teste esperava não aconteceu em 30 segundos.");
    }

    private sealed class OneThread : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Call, object? State)> _work = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            try { _work.Add((d, state)); }
            catch (InvalidOperationException) { /* the test is over */ }
        }

        public void Stop() => _work.CompleteAdding();

        public void Pump()
        {
            foreach (var (call, state) in _work.GetConsumingEnumerable()) call(state);
        }
    }
}
