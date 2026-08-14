using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Playback
{
    public sealed class PlaybackTimeline
    {
        private readonly List<SongNote> _notes = new();

        private int _currentIndex;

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

            Reset();
        }

        public void Reset()
        {
            _currentIndex = 0;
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
