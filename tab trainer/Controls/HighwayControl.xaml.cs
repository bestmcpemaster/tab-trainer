using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using tab_trainer.Models;
using tab_trainer.Playback;
using tab_trainer.Rendering;

namespace tab_trainer.Controls
{
    public partial class HighwayControl : UserControl
    {
        public const double PlayLineX = 150;
        public const double DefaultNoteStartX = 650;

        private const double FirstStringTop = 27;
        private const double StringSpacing = 60;

        // The note travels 187.5 pixels for every second.
        private const double PixelsPerSecond = 187.5;

        private readonly List<SongNote> _timeline = new();

        private PlaybackTimeline? _playbackTimeline;
        private readonly HighwayRenderer _renderer;

        private Song? _song;
        private int _currentIndex;

        public HighwayControl()
        {
            InitializeComponent();



            _renderer =
    new HighwayRenderer(
        PlayLineX,
        PixelsPerSecond);
        }

        public double NoteSpawnX =>
            Math.Max(
                HighwayCanvas.ActualWidth -
                NoteVisual.Width,
                PlayLineX);

        public bool HasPlayableNotes =>
    _playbackTimeline?.NoteCount > 0;

        public void LoadSong(Song song)
        {
            _song = song;

            PlaybackTimeline playbackTimeline =
    _playbackTimeline ??
    throw new InvalidOperationException(
        "A PlaybackTimeline must be assigned " +
        "before loading a song.");

            playbackTimeline.LoadSong(song);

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

            _currentIndex = 0;
        }

        public void ResetPlayback()
        {
            _currentIndex = 0;
            ResetNote();
        }
        public void SetPlaybackTimeline(
    PlaybackTimeline playbackTimeline)
        {
            _playbackTimeline = playbackTimeline;

            _renderer.SetPlaybackTimeline(
                playbackTimeline);
        }

        public bool UpdatePlaybackFrame(
            double playbackTimeSeconds)
        {
            double leadInSeconds =
                Math.Max(
                    NoteSpawnX - PlayLineX,
                    0) /
                PixelsPerSecond;

            double rendererTimeSeconds =
                playbackTimeSeconds -
                leadInSeconds;

            NoteVisual? currentNote =
                _renderer.GetCurrentNote(
                    rendererTimeSeconds,
                    NoteSpawnX);

            if (currentNote is null)
            {
                return false;
            }

            DisplayNote(
                currentNote.StringNumber,
                currentNote.Fret,
                currentNote.X);

            if (currentNote.IsHit)
            {
                MarkNoteReached();
            }

            return true;
        }

        // Temporary method retained while MainWindow
        // still uses the original one-note-at-a-time
        // animation.
        public bool ShowNextNote()
        {
            if (_currentIndex >=
                _timeline.Count)
            {
                return false;
            }

            SongNote note =
                _timeline[_currentIndex++];

            DisplayNote(
                note.StringNumber,
                note.Fret);

            return true;
        }

        public void DisplayNote(
            int stringNumber,
            int fret,
            double horizontalPosition =
                DefaultNoteStartX)
        {
            double noteTop =
                FirstStringTop +
                ((stringNumber - 1) *
                 StringSpacing);

            Canvas.SetLeft(
                NoteVisual,
                horizontalPosition);

            Canvas.SetTop(
                NoteVisual,
                noteTop);

            NoteTransform.X = 0;

            FretNumberText.Text =
                fret.ToString();

            NoteMarker.Fill =
                Brushes.DodgerBlue;
        }

        public void SetNotePosition(
            double horizontalPosition)
        {
            double basePosition =
                Canvas.GetLeft(NoteVisual);

            if (double.IsNaN(basePosition))
            {
                basePosition =
                    DefaultNoteStartX;
            }

            NoteTransform.X =
                horizontalPosition -
                basePosition;
        }

        public void MarkNoteReached()
        {
            NoteMarker.Fill =
                Brushes.LimeGreen;
        }

        public void ResetNote()
        {
            Canvas.SetLeft(
                NoteVisual,
                NoteSpawnX);

            NoteTransform.X = 0;

            NoteMarker.Fill =
                Brushes.DodgerBlue;
        }
    }
}