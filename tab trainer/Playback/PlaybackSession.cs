using System.Diagnostics;

namespace tab_trainer.Playback
{
    public sealed class PlaybackSession
    {
        private readonly Stopwatch _playbackClock = new();

        public PlaybackSession()
        {
            Timeline = new PlaybackTimeline();
        }

        public PlaybackTimeline Timeline { get; }

        public PlaybackState State { get; private set; } =
            PlaybackState.Idle;

        public bool IsRunning =>
            State == PlaybackState.Playing ||
            State == PlaybackState.Paused;

        public double CurrentTimeSeconds =>
            _playbackClock.Elapsed.TotalSeconds;

        public void Start()
        {
            State = PlaybackState.Playing;
            _playbackClock.Restart();
        }

        public void Stop()
        {
            State = PlaybackState.Idle;
            _playbackClock.Stop();
        }

        public void Pause()
        {
            if (State != PlaybackState.Playing)
            {
                return;
            }

            _playbackClock.Stop();
            State = PlaybackState.Paused;
        }

        public void Resume()
        {
            if (State != PlaybackState.Paused)
            {
                return;
            }

            _playbackClock.Start();
            State = PlaybackState.Playing;
        }

        public void Complete()
        {
            State = PlaybackState.Finished;
            _playbackClock.Stop();
        }

        public void Reset()
        {
            State = PlaybackState.Idle;
            _playbackClock.Reset();
            Timeline.Reset();
        }
    }
}
