using System.Diagnostics;
namespace tab_trainer.Playback
{
    public sealed class PlaybackSession
    {
        private readonly Stopwatch _playbackClock = new();
        private double _positionOffsetSeconds;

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
            _positionOffsetSeconds +
            _playbackClock.Elapsed.TotalSeconds;

        public void Start()
        {
            State = PlaybackState.Playing;
            _playbackClock.Restart();
        }

        public void Stop()
        {
            CaptureCurrentPosition();
            State = PlaybackState.Idle;
        }

        public void Pause()
        {
            if (State != PlaybackState.Playing)
            {
                return;
            }

            CaptureCurrentPosition();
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
            CaptureCurrentPosition();
            State = PlaybackState.Finished;
        }

        public void Seek(
            double playbackTimeSeconds)
        {
            _positionOffsetSeconds =
                System.Math.Max(
                    0.0,
                    playbackTimeSeconds);

            if (State == PlaybackState.Finished)
            {
                State = PlaybackState.Idle;
            }

            if (State == PlaybackState.Playing)
            {
                _playbackClock.Restart();
                return;
            }

            _playbackClock.Reset();
        }

        public void Reset()
        {
            State = PlaybackState.Idle;
            _playbackClock.Reset();
            _positionOffsetSeconds = 0.0;
            Timeline.Reset();
        }

        private void CaptureCurrentPosition()
        {
            _positionOffsetSeconds =
                CurrentTimeSeconds;

            _playbackClock.Reset();
        }
    }
}
