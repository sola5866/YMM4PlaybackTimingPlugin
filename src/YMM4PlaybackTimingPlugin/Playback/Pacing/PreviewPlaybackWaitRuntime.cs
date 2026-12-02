using System.Diagnostics;

namespace YMM4PlaybackTimingPlugin.Playback.Pacing
{
    // 待機ランタイムは一つの再生セッションが所有する。
    // 呼び出し側はクロックを停止し、実行中のコールバックが抜けてからタイマーを解放する。
    internal sealed class PreviewPlaybackWaitRuntime : IPreviewFrameDeadlineRuntime, IDisposable
    {
        private readonly PreviewHighResolutionWaitableTimer timer = new();

        internal PreviewPlaybackWaitRuntime() => timer.Initialize();

        public long Frequency => Stopwatch.Frequency;

        public long GetTimestamp() => Stopwatch.GetTimestamp();

        public void Sleep(TimeSpan duration) => Thread.Sleep(duration);

        public bool TryPreciseWait(TimeSpan duration) => timer.TryWait(duration);

        public void Yield() => Thread.Yield();

        public void SpinOnce() => Thread.SpinWait(16);

        public void Dispose() => timer.Dispose();
    }
}
