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

        public int NoteCount => _notes.Count;

        public bool HasFinished =>
            _currentIndex >= _notes.Count;

        public SongNote? CurrentNote =>
            HasFinished
                ? null
                : _notes[_currentIndex];

        public int CurrentIndex => _currentIndex;

        public double CurrentNoteStartTimeSeconds =>
            _currentNoteStartTimeSeconds;

        public bool ShouldAdvance =>
    _advanceOnNextFrame;

        public void LoadSong(Song song)
        {
            _notes.Clear();

            _notes.AddRange(
                song.Tracks
                    .SelectMany(track => track.Measures)
                    .SelectMany(measure => measure.Beats)
                    .SelectMany(beat => beat.Notes)
                    .Where(note =>
                        note.StringNumber >= 1 &&
                        note.StringNumber <= 6)
                    .OrderBy(note => note.StartTimeSeconds)
                    .ThenBy(note => note.StringNumber));

            Reset();
        }

        public void Reset()
        {
            _currentIndex = 0;
            _currentNoteStartTimeSeconds = double.NaN;
            _advanceOnNextFrame = false;
        }

        public void Advance(double currentTimeSeconds)
        {
            if (HasFinished)
            {
                return;
            }

            _currentIndex++;
            _currentNoteStartTimeSeconds =
                currentTimeSeconds;
            _advanceOnNextFrame = false;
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
            _advanceOnNextFrame = true;
        }
    }

}