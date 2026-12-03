namespace YMM4PlaybackTimingPlugin.Playback.Pacing
{
    internal interface IPreviewFrameDeadlineRuntime
    {
        long Frequency
        {
            get;
        }

        long GetTimestamp();
        void Sleep(TimeSpan duration);
        bool TryPreciseWait(TimeSpan duration);
        void Yield();
        void SpinOnce();
    }

    internal readonly record struct PreviewFrameDeadlineWaitResult(
        bool Completed,
        string Reason,
        double ActualMilliseconds,
        int CoarseWaitCount,
        int PreciseWaitCount,
        int YieldCount,
        int SpinCount);

    internal static class PreviewFrameDeadlineWait
    {
        private const double CoarseBoundaryMilliseconds = 2.0;
        private const double SpinBoundaryMilliseconds = 0.25;
        private const double MinimumCoarseSleepMilliseconds = 1.0;
        internal const double MaximumWaitSliceMilliseconds = 50.0;
        private const double MaximumAcceptedDeadlineMilliseconds = 500.0;

        internal static PreviewFrameDeadlineWaitResult WaitUntil(
            PreviewPlaybackClockState clock,
            TimeSpan candidateTime,
            IPreviewFrameDeadlineRuntime runtime,
            object? timelineSource = null,
            long expectedSequence = 0)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(runtime);

            var start = runtime.GetTimestamp();
            var frequency = runtime.Frequency;
            if (frequency <= 0 || frequency != clock.Frequency)
            {
                return new(false, "clock-runtime-frequency-mismatch", 0, 0, 0, 0, 0);
            }

            if (!clock.TryGetDeadline(candidateTime, start, out var generation, out var initialDeadline))
            {
                return new(false, "clock-inactive", 0, 0, 0, 0, 0);
            }

            bool IsCurrentCandidate() => timelineSource is null
                || PreviewFrameDeadlineRegistry.IsCurrentPlaying(timelineSource, expectedSequence);

            if (!IsCurrentCandidate())
            {
                return new(false, "deadline-candidate-changed", 0, 0, 0, 0, 0);
            }

            if (initialDeadline <= start)
            {
                var committed = clock.ValidateWaitCompletion(generation);
                return new(
                    committed,
                    committed ? "completed-late-bypass" : "commit-rejected",
                    ElapsedMilliseconds(runtime.GetTimestamp()),
                    0, 0, 0, 0);
            }

            if (ElapsedMilliseconds(initialDeadline) > MaximumAcceptedDeadlineMilliseconds)
            {
                return new(false, "deadline-exceeded-500ms-frame-bypass", 0, 0, 0, 0, 0);
            }

            var coarseBoundary = MillisecondsToTimestampTicks(CoarseBoundaryMilliseconds, frequency);
            var spinBoundary = MillisecondsToTimestampTicks(SpinBoundaryMilliseconds, frequency);
            var maximumWaitSlice = MillisecondsToTimestampTicks(MaximumWaitSliceMilliseconds, frequency);
            var minimumCoarseSleep = MillisecondsToTimestampTicks(MinimumCoarseSleepMilliseconds, frequency);
            var coarseCount = 0;
            var preciseCount = 0;
            var yieldCount = 0;
            var spinCount = 0;

            while (true)
            {
                var now = runtime.GetTimestamp();
                if (!IsCurrentCandidate())
                {
                    return Finish(false, "deadline-candidate-changed", now);
                }

                if (!clock.TryGetDeadline(candidateTime, now, out var currentGeneration, out var deadline))
                {
                    return Finish(false, "clock-became-inactive", now);
                }

                if (currentGeneration != generation)
                {
                    return Finish(false, "playback-session-changed", now);
                }

                var ticksLeft = deadline - now;
                if (ticksLeft <= 0)
                {
                    var completed = clock.ValidateWaitCompletion(generation);
                    return Finish(completed, completed ? "completed" : "commit-rejected", runtime.GetTimestamp());
                }

                if (ticksLeft > spinBoundary)
                {
                    var preciseTicks = Math.Min(ticksLeft - spinBoundary, maximumWaitSlice);
                    if (runtime.TryPreciseWait(TimestampTicksToTimeSpan(preciseTicks, frequency)))
                    {
                        preciseCount++;
                        continue;
                    }

                    // タイマーが失敗を返した場合も待機時間を使い切っていることがある。
                    // Sleep や Yield に切り替える前に、キャンセルと残り時間を確認し直す。
                    now = runtime.GetTimestamp();
                    if (!IsCurrentCandidate()
                        || !clock.TryGetDeadline(candidateTime, now, out var afterWaitGeneration, out deadline)
                        || afterWaitGeneration != generation)
                    {
                        continue;
                    }

                    ticksLeft = deadline - now;
                    if (ticksLeft <= 0)
                    {
                        continue;
                    }
                }

                var sleepTicks = Math.Min(ticksLeft - coarseBoundary, maximumWaitSlice);
                if (sleepTicks >= minimumCoarseSleep)
                {
                    runtime.Sleep(TimestampTicksToTimeSpan(sleepTicks, frequency));
                    coarseCount++;
                }
                else if (ticksLeft > spinBoundary)
                {
                    runtime.Yield();
                    yieldCount++;
                }
                else
                {
                    runtime.SpinOnce();
                    spinCount++;
                }
            }

            PreviewFrameDeadlineWaitResult Finish(bool completed, string reason, long end) =>
                new(completed, reason, ElapsedMilliseconds(end), coarseCount, preciseCount, yieldCount, spinCount);

            double ElapsedMilliseconds(long end) => Math.Max(0, end - start) * 1000.0 / frequency;
        }

        private static long MillisecondsToTimestampTicks(double milliseconds, long frequency) =>
            Math.Max(1, (long)Math.Ceiling(milliseconds * frequency / 1000.0));

        private static TimeSpan TimestampTicksToTimeSpan(long ticks, long frequency) =>
            TimeSpan.FromSeconds(ticks / (double)frequency);
    }
}
