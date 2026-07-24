using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Playback
{
    public sealed class PlaybackTimeline
    {
        private readonly List<SongNote> _notes = new();

        private int _currentIndex;
        private double _currentNoteStartTimeSeconds;
        private bool _advanceOnNextFrame;

        public int NoteCount =>
            _notes.Count;

        public bool HasFinished =>
            _currentIndex >= _notes.Count;

        public SongNote? CurrentNote =>
            HasFinished
                ? null
                : _notes[_currentIndex];

        public int CurrentIndex =>
            _currentIndex;

        public double CurrentNoteStartTimeSeconds =>
            _currentNoteStartTimeSeconds;

        public bool ShouldAdvance =>
            _advanceOnNextFrame;

        public SongNote? GetNoteAt(
            int index)
        {
            if (index < 0 ||
                index >= _notes.Count)
            {
                return null;
            }

            return _notes[index];
        }

        public IEnumerable<SongNote>
            EnumerateVisibleNotes(
                int maximumVisibleNotes)
        {
            if (maximumVisibleNotes <= 0)
            {
                yield break;
            }

            for (int i = 0;
                 i < maximumVisibleNotes;
                 i++)
            {
                SongNote? note =
                    GetNoteAt(
                        CurrentIndex + i);

                if (note == null)
                {
                    yield break;
                }

                yield return note;
            }
        }

        public void LoadSong(
            Song song)
        {
            _notes.Clear();

            _notes.AddRange(
                song.Tracks
                    .SelectMany(
                        track =>
                            track.Measures)
                    .SelectMany(
                        measure =>
                            measure.Beats)
                    .SelectMany(
                        beat =>
                            beat.Notes)
                    .Where(
                        note =>
                            note.StringNumber >= 1 &&
                            note.StringNumber <= 6)
                    .OrderBy(
                        note =>
                            note.StartTimeSeconds)
                    .ThenBy(
                        note =>
                            note.StringNumber));

            Reset();
        }

        public void Reset()
        {
            _currentIndex = 0;

            _currentNoteStartTimeSeconds =
                double.NaN;

            _advanceOnNextFrame = false;
        }

        public void Advance(
            double currentTimeSeconds)
        {
            if (HasFinished)
            {
                return;
            }

            SongNote currentNote =
                _notes[_currentIndex];

            int nextIndex =
                _currentIndex + 1;

            if (nextIndex >= _notes.Count)
            {
                _currentIndex =
                    nextIndex;

                _advanceOnNextFrame =
                    false;

                return;
            }

            SongNote nextNote =
                _notes[nextIndex];

            double noteTimeDifferenceSeconds =
                nextNote.StartTimeSeconds -
                currentNote.StartTimeSeconds;

            if (double.IsNaN(
                _currentNoteStartTimeSeconds))
            {
                _currentNoteStartTimeSeconds =
                    currentTimeSeconds;
            }

            _currentNoteStartTimeSeconds +=
                noteTimeDifferenceSeconds;

            _currentIndex =
                nextIndex;

            _advanceOnNextFrame =
                false;
        }

        public void BeginCurrentNote(
            double currentTimeSeconds)
        {
            if (double.IsNaN(
                _currentNoteStartTimeSeconds))
            {
                _currentNoteStartTimeSeconds =
                    currentTimeSeconds;
            }
        }

        public void MarkCurrentNoteComplete()
        {
            _advanceOnNextFrame =
                true;
        }
    }
}