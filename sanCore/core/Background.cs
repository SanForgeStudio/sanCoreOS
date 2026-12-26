/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace sanCore.core
{
    /// <summary>
    /// Keeps slow work from freezing the desktop. Whatever a job reports always
    /// arrives on the main thread, through <see cref="Poll"/>, so apps and the
    /// file system are only ever touched from there.
    /// </summary>
    public static class Background
    {
        private const int StepBudgetMs = 8;

        private static readonly object gate = new object();
        private static readonly Queue<Action> finished = new Queue<Action>();
        private static readonly List<StepJob> steps = new List<StepJob>();
        private static int running;

        private sealed class StepJob
        {
            public IEnumerator<bool> Work;
            public Action<Exception> Done;
        }

        public static bool IsBusy
        {
            get
            {
                lock (gate)
                {
                    return running > 0 || finished.Count > 0 || steps.Count > 0;
                }
            }
        }

        /// <summary>Runs <paramref name="work"/> on its own thread. Use for the network, never for files.</summary>
        public static void Run<T>(Func<T> work, Action<T, Exception> done)
        {
            lock (gate)
            {
                running++;
            }

            new Thread(() =>
            {
                T result = default;
                Exception error = null;
                try
                {
                    result = work();
                }
                catch (Exception e)
                {
                    error = e;
                }

                lock (gate)
                {
                    running--;
                    finished.Enqueue(() => done(result, error));
                }
            }).Start();
        }

        /// <summary>Runs work that pauses at every yield, a few milliseconds per frame, on the main thread.</summary>
        public static void RunSteps(IEnumerator<bool> work, Action<Exception> done)
            => steps.Add(new StepJob { Work = work, Done = done });

        public static void Poll()
        {
            while (true)
            {
                Action action;
                lock (gate)
                {
                    if (finished.Count == 0)
                    {
                        break;
                    }

                    action = finished.Dequeue();
                }

                action();
            }

            if (steps.Count > 0)
            {
                Step(steps[0]);
            }
        }

        /// <summary>Waits for all work to finish. For text mode, which has no frames to poll from.</summary>
        public static void Wait()
        {
            while (IsBusy)
            {
                Poll();
                Thread.Sleep(5);
            }
        }

        private static void Step(StepJob job)
        {
            Exception error = null;
            try
            {
                long start = Stopwatch.GetTimestamp();
                while (job.Work.MoveNext())
                {
                    if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= StepBudgetMs)
                    {
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                error = e;
            }

            steps.Remove(job);
            job.Work.Dispose();
            job.Done(error);
        }
    }
}
