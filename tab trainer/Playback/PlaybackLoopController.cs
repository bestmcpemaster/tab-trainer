using System;

namespace tab_trainer.Playback
{
    /// <summary>
    /// Owns the selected song-time loop range and determines when playback
    /// should wrap back to its start.
    /// </summary>
    public sealed class PlaybackLoopController
    {
        private const double MinimumLoopDurationSeconds =
            0.10;

        private double _songDurationSeconds;

        public bool IsEnabled { get; private set; }

        public double StartTimeSeconds { get; private set; }

        public double EndTimeSeconds { get; private set; }

        public void LoadSong(
            double songDurationSeconds)
        {
            _songDurationSeconds =
                Math.Max(
                    0.0,
                    songDurationSeconds);

            StartTimeSeconds = 0.0;
            EndTimeSeconds =
                _songDurationSeconds;
            IsEnabled = false;
        }

        public void SetEnabled(
            bool isEnabled)
        {
            IsEnabled =
                isEnabled &&
                HasValidRange;
        }

        public void SetStart(
            double songTimeSeconds)
        {
            double latestStart =
                Math.Max(
                    0.0,
                    EndTimeSeconds -
                    MinimumLoopDurationSeconds);

            StartTimeSeconds =
                Math.Clamp(
                    songTimeSeconds,
                    0.0,
                    latestStart);
        }

        public void SetEnd(
            double songTimeSeconds)
        {
            double earliestEnd =
                Math.Min(
                    _songDurationSeconds,
                    StartTimeSeconds +
                    MinimumLoopDurationSeconds);

            EndTimeSeconds =
                Math.Clamp(
                    songTimeSeconds,
                    earliestEnd,
                    _songDurationSeconds);
        }

        public bool TryGetLoopDestination(
            double songTimeSeconds,
            out double destinationSongTimeSeconds)
        {
            destinationSongTimeSeconds =
                StartTimeSeconds;

            return IsEnabled &&
                   HasValidRange &&
                   songTimeSeconds >=
                   EndTimeSeconds;
        }

        private bool HasValidRange =>
            _songDurationSeconds > 0.0 &&
            EndTimeSeconds -
            StartTimeSeconds >=
            MinimumLoopDurationSeconds;
    }
}
