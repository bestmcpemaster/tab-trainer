using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Playback
{
    public sealed class PlaybackTimeline
    {
        private const double MinimumNoteDurationSeconds =
            0.25;

        private readonly List<SongNote> _notes = new();

        private int _currentIndex;
        private double _durationSeconds;

        public int NoteCount =>
            _notes.Count;

        public IReadOnlyList<SongNote> Notes =>
            _notes;

        public bool HasFinished =>
            _currentIndex >= _notes.Count;

        public SongNote? CurrentNote =>
            HasFinished
                ? null
                : _notes[_currentIndex];

        public int CurrentIndex =>
            _currentIndex;

        public double DurationSeconds =>
            _durationSeconds;

        public void LoadSong(
            Song song)
        {
            _notes.Clear();

            _notes.AddRange(
                song.Tracks
                    .SelectMany(
                        track => track.Measures)
                    .SelectMany(
                        measure => measure.Beats)
                    .SelectMany(
                        beat => beat.Notes)
                    .Where(
                        note =>
                            note.StringNumber >= 1 &&
                            note.StringNumber <= 6)
                    .OrderBy(
                        note => note.StartTimeSeconds)
                    .ThenBy(
                        note => note.StringNumber));

            _durationSeconds =
                _notes.Count == 0
                    ? 0.0
                    : _notes.Max(
                        note =>
                            note.StartTimeSeconds +
                            Math.Max(
                                note.DurationSeconds,
                                MinimumNoteDurationSeconds));

            Reset();
        }

        public void Reset()
        {
            _currentIndex = 0;
        }

        public void Seek(
            double playbackTimeSeconds)
        {
            int low = 0;
            int high = _notes.Count;

            while (low < high)
            {
                int middle =
                    low +
                    ((high - low) / 2);

                if (_notes[middle].StartTimeSeconds <=
                    playbackTimeSeconds)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            _currentIndex = low;
        }

        public IEnumerable<SongNote> EnumerateVisibleNotes(
            double playbackTimeSeconds,
            double leadInSeconds,
            double feedbackDurationSeconds)
        {
            for (int i = _currentIndex;
                 i < _notes.Count;
                 i++)
            {
                SongNote note = _notes[i];

                double secondsUntilHit =
                    note.StartTimeSeconds -
                    playbackTimeSeconds;

                if (secondsUntilHit <
                    -feedbackDurationSeconds)
                {
                    continue;
                }

                if (secondsUntilHit > leadInSeconds)
                {
                    yield break;
                }
                
                yield return note;
            }
        }

        public void UpdateCurrentNote(
            double playbackTimeSeconds)
        {
            while (!HasFinished)
            {
                SongNote note =
                    _notes[_currentIndex];

                if (note.StartTimeSeconds >
                    playbackTimeSeconds)
                {
                    break;
                }

                _currentIndex++;
            }
        }
    }
}
