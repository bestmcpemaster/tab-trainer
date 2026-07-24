using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;
using tab_trainer.Playback;

namespace tab_trainer.Rendering
{
    public sealed class HighwayRenderer
    {
        private const double FirstStringTop = 27;
        private const double StringSpacing = 60;
        private const double NoteWidth = 46;

        private readonly List<SongNote> _timeline = new();

        private int _currentIndex;
        private double _currentNoteStartTimeSeconds;
        private bool _advanceOnNextFrame;

        public HighwayRenderer(
    double playLineX,
    double pixelsPerSecond)
        {
            PlayLineX = playLineX;
            PixelsPerSecond = pixelsPerSecond;
        }
        public void SetPlaybackTimeline(
    PlaybackTimeline playbackTimeline)
        {
            _playbackTimeline =
                playbackTimeline ??
                throw new ArgumentNullException(
                    nameof(playbackTimeline));
        }
        public double PlayLineX { get; }

        public double PixelsPerSecond { get; }

        public int NoteCount => _timeline.Count;
        private PlaybackTimeline? _playbackTimeline;

        public void LoadSong(Song song)
        {
            _timeline.Clear();

            _timeline.AddRange(
                song.Tracks
                    .SelectMany(track => track.Measures)
                    .SelectMany(measure => measure.Beats)
                    .SelectMany(beat => beat.Notes)
                    .Where(note =>
                        note.StringNumber >= 1 &&
                        note.StringNumber <= 6)
                    .OrderBy(note => note.StartTimeSeconds)
                    .ThenBy(note => note.StringNumber));

            _currentIndex = 0;
            _currentNoteStartTimeSeconds = double.NaN;
            _advanceOnNextFrame = false;
        }

        public NoteVisual? GetCurrentNote(
            double currentTimeSeconds,
            double noteSpawnX)
        {
            if (_advanceOnNextFrame)
            {
                _currentIndex++;
                _currentNoteStartTimeSeconds =
                    currentTimeSeconds;

                _advanceOnNextFrame = false;
            }

            if (_currentIndex >= _timeline.Count)
            {
                return null;
            }

            if (double.IsNaN(
                _currentNoteStartTimeSeconds))
            {
                _currentNoteStartTimeSeconds =
                    currentTimeSeconds;
            }

            SongNote note =
                _timeline[_currentIndex];

            double elapsedSeconds =
                currentTimeSeconds -
                _currentNoteStartTimeSeconds;

            double x =
                noteSpawnX -
                (elapsedSeconds * PixelsPerSecond);

            bool isHit =
                x <= PlayLineX;

            if (isHit)
            {
                x = PlayLineX;
                _advanceOnNextFrame = true;
            }

            return CreateNoteVisual(
    note,
    x);
        }

        public IReadOnlyList<NoteVisual> GetVisibleNotes(
            double currentTimeSeconds,
            double viewportWidth)
        {
            List<NoteVisual> visibleNotes = new();

            double noteSpawnX =
                Math.Max(
                    viewportWidth - NoteWidth,
                    PlayLineX);

            NoteVisual? currentNote =
                GetCurrentNote(
                    currentTimeSeconds,
                    noteSpawnX);

            if (currentNote is not null)
            {
                visibleNotes.Add(
    CreateNoteVisual(
        _timeline[_currentIndex],
        currentNote.X));
            }

            return visibleNotes;
        }

        public NoteVisual CreateNoteVisual(
     SongNote note,
     double x)
        {
            double y =
                FirstStringTop +
                ((note.StringNumber - 1) * StringSpacing);

            return new NoteVisual
            {
                X = x,
                Y = y,
                StringNumber = note.StringNumber,
                Fret = note.Fret,
                IsHit = x <= PlayLineX
            };
        }
    }
}