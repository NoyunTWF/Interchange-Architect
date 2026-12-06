// Interchange Architect. Original work by TevBenji, 2026-12. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace InterchangeArchitect.Core.Design
{
    /// <summary>
    /// The planner's own threads, below normal priority, so the game's threads come first and the planner takes what they leave.
    /// Measured in game on a player's site (06:24:36, 6 December 2026, 8 logical processors): on the thread pool at normal
    /// priority, 25 s of planning had 35 frames over 100 ms (the worst 454 ms) and the room search afterwards 142 (the worst
    /// 1.4 s); on threads below normal none passed 100 ms, for 77 designs laid out a second against 78. Which thread runs which
    /// design never changes a plan: each design's result has its own slot.
    /// </summary>
    public static class PlannerThreads
    {
        private static readonly Lazy<LowPriorityScheduler> Shared = new Lazy<LowPriorityScheduler>(() => new LowPriorityScheduler(Environment.ProcessorCount));

        /// <summary>The candidate search's threads (Site.ForCandidates): one per logical processor, below normal priority.</summary>
        internal static TaskScheduler Scheduler => Shared.Value;

        /// <summary>
        /// Runs <paramref name="work"/> on a thread of its own below normal priority, as Task.Run would on the pool: cancelled
        /// when it stops for <paramref name="cancel"/>, faulted when it throws.
        /// </summary>
        public static Task<T> Run<T>(Func<T> work, CancellationToken cancel)
        {
            var done = new TaskCompletionSource<T>();
            if (cancel.IsCancellationRequested) { done.SetCanceled(); return done.Task; }
            var thread = new Thread(() =>
            {
                try { done.SetResult(work()); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { done.SetCanceled(); }
                catch (Exception exception) { done.SetException(exception); }
            })
            { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Interchange Architect planner" };
            thread.Start();
            return done.Task;
        }

        /// <summary>A fixed set of threads below normal priority taking queued work in turn.</summary>
        private sealed class LowPriorityScheduler : TaskScheduler
        {
            [ThreadStatic] private static bool ownThread;
            private readonly LinkedList<Task> queue = new LinkedList<Task>();
            private readonly int count;

            public LowPriorityScheduler(int count)
            {
                this.count = Math.Max(1, count);
                for (int i = 0; i < this.count; i++)
                    new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Interchange Architect planner " + i }.Start();
            }

            public override int MaximumConcurrencyLevel => count;

            private void Work()
            {
                ownThread = true;
                while (true)
                {
                    Task task;
                    lock (queue)
                    {
                        while (queue.Count == 0) Monitor.Wait(queue);
                        task = queue.First.Value;
                        queue.RemoveFirst();
                    }
                    TryExecuteTask(task);
                }
            }

            protected override void QueueTask(Task task)
            {
                lock (queue)
                {
                    queue.AddLast(task);
                    Monitor.Pulse(queue);
                }
            }

            protected override bool TryDequeue(Task task)
            {
                lock (queue) return queue.Remove(task);
            }

            // One of these threads waiting on queued work runs it itself, taken out of the queue first, so work started from
            // within the work never waits on a thread that is itself waiting; queued work it can't take out is left to the queue.
            protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) =>
                ownThread && (!taskWasPreviouslyQueued || TryDequeue(task)) && TryExecuteTask(task);

            protected override IEnumerable<Task> GetScheduledTasks()
            {
                bool taken = false;
                try
                {
                    Monitor.TryEnter(queue, ref taken);
                    if (taken) return new List<Task>(queue);
                    throw new NotSupportedException();
                }
                finally
                {
                    if (taken) Monitor.Exit(queue);
                }
            }
        }
    }
}
