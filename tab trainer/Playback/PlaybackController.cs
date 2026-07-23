using System;
using System.Diagnostics;

namespace tab_trainer.Playback
{
    public sealed class PlaybackController
    {
        private const double NotePixelsPerSecond = 187.5;

        private readonly Stopwatch _travelClock = new();

        private double _startX;
        private double _playLineX;

        public bool IsRunning { get; private set; }

        public double CurrentPosition { get; private set; }

        public void Start(
            double startX,
            double playLineX)
        {
            _startX = startX;
            _playLineX = playLineX;
            CurrentPosition = startX;

            _travelClock.Restart();
            IsRunning = true;
        }

        public void RestartNote(double startX)
        {
            _startX = startX;
            CurrentPosition = startX;

            _travelClock.Restart();
        }

        public double Update()
        {
            if (!IsRunning)
            {
                return CurrentPosition;
            }

            double distance =
                Math.Max(_startX - _playLineX, 0);

            double durationSeconds =
                Math.Max(
                    distance / NotePixelsPerSecond,
                    0.1);

            double progress =
                Math.Clamp(
                    _travelClock.Elapsed.TotalSeconds /
                    durationSeconds,
                    0,
                    1);

            CurrentPosition =
                _startX -
                (distance * progress);

            return CurrentPosition;
        }

        public bool HasReachedPlayLine()
        {
            return IsRunning &&
                   CurrentPosition <= _playLineX;
        }

        public void Stop()
        {
            IsRunning = false;
            _travelClock.Stop();
        }
    }
}