using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;

namespace tab_trainer.Rendering
{
    public sealed class HighwayRenderer
    {
        private const double FirstStringTop = 27;
        private const double StringSpacing = 60;
        private const double NoteStartX = 650;

        private readonly List<SongNote> _timeline = new();

        private double _timelineStartSeconds;

        public HighwayRenderer(
            double playLineX,
            double pixelsPerSecond)
        {
            PlayLineX = playLineX;
            PixelsPerSecond = pixelsPerSecond;
        }

        public double PlayLineX { get; }

        public double PixelsPerSecond { get; }

        public int NoteCount => _timeline.Count;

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

            _timelineStartSeconds =
                _timeline.Count > 0
                    ? _timeline[0].StartTimeSeconds
                    : 0;
        }

        private NoteVisual BuildNoteVisual(
            SongNote note,
            double currentTimeSeconds)
        {
            double relativeStartTime =
                note.StartTimeSeconds - _timelineStartSeconds;

            double calculatedX =
                PlayLineX +
                ((relativeStartTime - currentTimeSeconds) *
                 PixelsPerSecond);

            double x = Math.Min(
                calculatedX,
                NoteStartX);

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

        public NoteVisual? GetCurrentNote(
            double currentTimeSeconds)
        {
            foreach (SongNote note in _timeline)
            {
                double relativeStartTime =
                    note.StartTimeSeconds -
                    _timelineStartSeconds;

                double x =
                    PlayLineX +
                    ((relativeStartTime -
                      currentTimeSeconds) *
                     PixelsPerSecond);

                if (x < PlayLineX - 50)
                {
                    continue;
                }

                return BuildNoteVisual(
                    note,
                    currentTimeSeconds);
            }

            return null;
        }

        public IReadOnlyList<NoteVisual> GetVisibleNotes(
            double currentTimeSeconds,
            double viewportWidth)
        {
            List<NoteVisual> visibleNotes = new();

            foreach (SongNote note in _timeline)
            {
                double relativeStartTime =
                    note.StartTimeSeconds -
                    _timelineStartSeconds;

                double x =
                    PlayLineX +
                    ((relativeStartTime -
                      currentTimeSeconds) *
                     PixelsPerSecond);

                if (x < 0)
                {
                    continue;
                }

                if (x > viewportWidth)
                {
                    break;
                }

                visibleNotes.Add(
                    BuildNoteVisual(
                        note,
                        currentTimeSeconds));
            }

            return visibleNotes;
        }
    }
}