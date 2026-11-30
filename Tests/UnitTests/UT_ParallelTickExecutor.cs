using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_ParallelTickExecutor
    {
        [Test]
        public void Watchdog_ShouldReplaceInterruptedWorker_AndKeepProcessingWork()
        {
            List<Exception> fatalErrors = [];
            ParallelTickExecutor executor = new(2, "TestGameLoop", new TickExecutorInitParams(fatalErrors.Add, static () => 0));
            bool started = false;

            try
            {
                Assert.That(executor.Start(), Is.True);
                started = true;

                FieldInfo workersField = typeof(ParallelTickExecutor).GetField("_workers", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(workersField, Is.Not.Null);

                Thread[] workers = (Thread[]) workersField.GetValue(executor);
                Assert.That(workers.Length, Is.EqualTo(1)); // Degree of parallelism includes the caller.

                Thread originalWorker = workers[0];
                Assert.That(originalWorker, Is.Not.Null);
                Assert.That(originalWorker.IsAlive, Is.True);

                Thread.Sleep(50); // Let the worker settle into its work semaphore wait.
                originalWorker.Interrupt(); // Simulate a worker dying while on the job.

                Thread replacementWorker = WaitForReplacementWorker(workers, originalWorker, TimeSpan.FromSeconds(5));
                Assert.That(replacementWorker, Is.Not.Null, "Watchdog didn't restart the interrupted worker.");
                Assert.That(originalWorker.IsAlive, Is.False, "Original worker is still running.");

                List<int> items = Enumerable.Range(0, 100).ToList();
                int processed = 0;
                executor.ExecuteForEach(items, items.Count, _ => Interlocked.Increment(ref processed));
                Assert.That(processed, Is.EqualTo(items.Count));
                Assert.That(fatalErrors, Is.Empty);
            }
            finally
            {
                if (started)
                    executor.Dispose();
            }
        }

        private static Thread WaitForReplacementWorker(Thread[] workers, Thread originalWorker, TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                Thread current = Volatile.Read(ref workers[0]);

                if (current != null && current != originalWorker && current.IsAlive)
                    return current;

                Thread.Sleep(10);
            }

            return null;
        }

        [Test]
        public void DeadlockedWorkers_WithWatchdogRestart_ShouldNotHangGameLoopThread()
        {
            const string threadNamePrefix = "ReproGameLoop";
            const int watchdogGracePeriodMs = 12000; // Watchdog's hard-coded worker timeout is 7500 ms.

            List<Exception> fatalErrors = [];
            List<Exception> interrupts = [];
            ParallelTickExecutor executor = new(3, threadNamePrefix, new TickExecutorInitParams(fatalErrors.Add, static () => 0));

            Lock lockA = new();
            Lock lockB = new();
            using ManualResetEventSlim holderReady = new(false);
            using CountdownEvent bothWorkersBlocked = new(2);
            using ManualResetEventSlim gameLoopStarted = new(false);
            using ManualResetEventSlim gameLoopFinished = new(false);
            using ManualResetEventSlim workerInterrupted = new(false);

            int waiterBlockedOnce = 0;
            int holderBlockedOnce = 0;
            int escapeDeadlock = 0;
            Thread gameLoopThread = null;

            void Action(int item)
            {
                Thread current = Thread.CurrentThread;

                if (current == gameLoopThread)
                {
                    // Wait until both workers are deadlocked, then finish our own chunk and enter the completion spin.
                    bothWorkersBlocked.Wait(TimeSpan.FromSeconds(10));
                    return;
                }

                if (current.Name == $"{threadNamePrefix}_Worker_0" && Interlocked.CompareExchange(ref waiterBlockedOnce, 1, 0) == 0)
                {
                    // This is the worker the watchdog will interrupt after 7.5 s.
                    lock (lockA)
                    {
                        holderReady.Wait(TimeSpan.FromSeconds(10));
                        bothWorkersBlocked.Signal();

                        try
                        {
                            lock (lockB) { } // Worker 1 holds this lock.
                        }
                        catch (ThreadInterruptedException e)
                        {
                            lock (interrupts)
                                interrupts.Add(e);

                            workerInterrupted.Set();

                            // Swallow the interrupt and block again: the pending interrupt is consumed,
                            // so the watchdog's worker.Join() after interrupt() never returns.
                            lock (lockB) { }
                            throw; // Once the deadlock is broken, let the worker exit and be restarted.
                        }
                    }
                }
                else if (current.Name == $"{threadNamePrefix}_Worker_1" && Interlocked.CompareExchange(ref holderBlockedOnce, 1, 0) == 0)
                {
                    // Hold lockB while waiting for lockA, which worker 0 holds: a real two-worker deadlock.
                    lock (lockB)
                    {
                        holderReady.Set();
                        bothWorkersBlocked.Signal();

                        while (Volatile.Read(ref escapeDeadlock) == 0)
                        {
                            if (lockA.TryEnter())
                            {
                                try { }
                                finally { lockA.Exit(); }

                                break;
                            }

                            Thread.Yield();
                        }
                    }
                }
            }

            bool completedAfterWatchdog = false;
            string stateDuringHang = null;
            Thread[] workersAtDeadlock = null;

            try
            {
                gameLoopThread = new Thread(() =>
                {
                    executor.Start();
                    gameLoopStarted.Set();

                    List<int> items = new(1000);

                    for (int i = 0; i < items.Capacity; i++)
                        items.Add(i);

                    executor.ExecuteForEach(items, items.Count, Action);

                    gameLoopFinished.Set();
                })
                {
                    Name = $"{threadNamePrefix}_Main",
                    IsBackground = true,
                };

                gameLoopThread.Start();

                Assert.That(gameLoopStarted.Wait(TimeSpan.FromSeconds(5)), Is.True, "Executor didn't start.");
                Assert.That(bothWorkersBlocked.Wait(TimeSpan.FromSeconds(10)), Is.True, "Workers didn't deadlock.");

                FieldInfo workersField = typeof(ParallelTickExecutor).GetField("_workers", BindingFlags.Instance | BindingFlags.NonPublic);
                workersAtDeadlock = (Thread[]) ((Thread[]) workersField.GetValue(executor)).Clone();

                Assert.That(workerInterrupted.Wait(watchdogGracePeriodMs), Is.True, "Watchdog never interrupted the stuck worker.");

                lock (interrupts)
                {
                    Assert.That(interrupts, Has.Some.InstanceOf<ThreadInterruptedException>());
                    TestContext.Progress.WriteLine($"Interrupt stack:\n{interrupts[0].StackTrace}");
                }

                // Observe the game loop thread: it should still be spinning in ExecuteForEachInternal.
                completedAfterWatchdog = gameLoopFinished.Wait(TimeSpan.FromSeconds(3));
                stateDuringHang = BuildStateSnapshot(executor, workersAtDeadlock, gameLoopThread, completedAfterWatchdog, interrupts, fatalErrors);
                TestContext.Progress.WriteLine(stateDuringHang);
            }
            finally
            {
                Volatile.Write(ref escapeDeadlock, 1); // Break the deadlock so the test can tear down.

                if (gameLoopThread != null)
                    gameLoopThread.Join(TimeSpan.FromSeconds(10));

                // Dispose stops the watchdog before cancelling the workers. Cancelling first would let the
                // watchdog restart already-exited workers while disposal is in progress.
                executor.Dispose();
            }

            Assert.That(completedAfterWatchdog, Is.True,
                $"Game loop thread was still hung after the watchdog interrupted a deadlocked worker.\n{stateDuringHang}");
        }

        private static string BuildStateSnapshot(
            ParallelTickExecutor executor,
            Thread[] workersAtDeadlock,
            Thread gameLoopThread,
            bool finished,
            List<Exception> interrupts,
            List<Exception> fatalErrors)
        {
            FieldInfo workersField = typeof(ParallelTickExecutor).GetField("_workers", BindingFlags.Instance | BindingFlags.NonPublic);
            Thread[] workers = (Thread[]) workersField.GetValue(executor);

            int replacedWorkers = 0;

            for (int i = 0; i < workers.Length; i++)
            {
                if (!ReferenceEquals(workers[i], workersAtDeadlock[i]))
                    replacedWorkers++;
            }

            FieldInfo workStateField = typeof(ParallelTickExecutor).GetField("_workState", BindingFlags.Instance | BindingFlags.NonPublic);
            object workState = workStateField.GetValue(executor);
            int completedWorkers = (int) workState.GetType().GetField("CompletedWorkerCount").GetValue(workState);

            return $"GameLoopFinished={finished}; GameLoopThreadState={gameLoopThread.ThreadState}; " +
                   $"CompletedWorkerCount={completedWorkers}; ReplacedWorkers={replacedWorkers}; " +
                   $"Workers=[{string.Join(", ", Array.ConvertAll(workers, w => w?.Name ?? "<null>"))}]; " +
                   $"Interrupts={interrupts.Count}; FatalErrors={fatalErrors.Count}";
        }
    }
}
