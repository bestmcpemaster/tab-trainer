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

        private PlaybackTimeline? _playbackTimeline;

        public HighwayRenderer(
            double playLineX,
            double pixelsPerSecond)
        {
            PlayLineX = playLineX;
            PixelsPerSecond = pixelsPerSecond;
        }

        public double PlayLineX { get; }

        public double PixelsPerSecond { get; }

        public int NoteCount =>
            _timeline.Count;

        public void SetPlaybackTimeline(
            PlaybackTimeline playbackTimeline)
        {
            _playbackTimeline =
                playbackTimeline ??
                throw new ArgumentNullException(
                    nameof(playbackTimeline));
        }

        public void LoadSong(Song song)
        {
            _timeline.Clear();

            _timeline.AddRange(
                song.Tracks
                    .SelectMany(track =>
                        track.Measures)
                    .SelectMany(measure =>
                        measure.Beats)
                    .SelectMany(beat =>
                        beat.Notes)
                    .Where(note =>
                        note.StringNumber >= 1 &&
                        note.StringNumber <= 6)
                    .OrderBy(note =>
                        note.StartTimeSeconds)
                    .ThenBy(note =>
                        note.StringNumber));

            PlaybackTimeline playbackTimeline =
                GetPlaybackTimeline();

            playbackTimeline.LoadSong(song);
        }

        public NoteVisual? GetCurrentNote(
            double currentTimeSeconds,
            double noteSpawnX)
        {
            PlaybackTimeline playbackTimeline =
                GetPlaybackTimeline();

            if (playbackTimeline.ShouldAdvance)
            {
                playbackTimeline.Advance(
                    currentTimeSeconds);
            }

            if (playbackTimeline.HasFinished)
            {
                return null;
            }

            playbackTimeline.BeginCurrentNote(
                currentTimeSeconds);

            SongNote? note =
                playbackTimeline.CurrentNote;

            if (note is null)
            {
                return null;
            }

            double elapsedSeconds =
                currentTimeSeconds -
                playbackTimeline
                    .CurrentNoteStartTimeSeconds;

            double x =
                noteSpawnX -
                (elapsedSeconds *
                 PixelsPerSecond);

            if (x <= PlayLineX)
            {
                x = PlayLineX;

                playbackTimeline
                    .MarkCurrentNoteComplete();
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
                visibleNotes.Add(currentNote);
            }

            return visibleNotes;
        }

        public NoteVisual CreateNoteVisual(
            SongNote note,
            double x)
        {
            double y =
                FirstStringTop +
                ((note.StringNumber - 1) *
                 StringSpacing);

            return new NoteVisual
            {
                X = x,
                Y = y,
                StringNumber = note.StringNumber,
                Fret = note.Fret,
                IsHit = x <= PlayLineX
            };
        }

        private PlaybackTimeline GetPlaybackTimeline()
        {
            return _playbackTimeline ??
                throw new InvalidOperationException(
                    "A PlaybackTimeline must be assigned " +
                    "before loading or rendering a song.");
        }
    }
}