using System;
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

        

        private PlaybackTimeline? _playbackTimeline;
        private readonly HighwayRenderer _renderer;

       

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
            PlaybackTimeline playbackTimeline =
                _playbackTimeline ??
                throw new InvalidOperationException(
                    "A PlaybackTimeline must be assigned " +
                    "before loading a song.");

            playbackTimeline.LoadSong(song);
        }

        public void ResetPlayback()
        {
            _playbackTimeline?.Reset();
            ResetNote();
        }
        public void SetPlaybackTimeline(
     PlaybackTimeline playbackTimeline)
        {
            _playbackTimeline =
                playbackTimeline ??
                throw new ArgumentNullException(
                    nameof(playbackTimeline));
        }

        public bool UpdatePlaybackFrame(
    double playbackTimeSeconds)
        {
            PlaybackTimeline playbackTimeline =
                _playbackTimeline ??
                throw new InvalidOperationException(
                    "A PlaybackTimeline must be assigned " +
                    "before rendering playback.");

            double leadInSeconds =
                Math.Max(
                    NoteSpawnX - PlayLineX,
                    0) /
                PixelsPerSecond;

            double rendererTimeSeconds =
                playbackTimeSeconds -
                leadInSeconds;

            if (playbackTimeline.ShouldAdvance)
            {
                playbackTimeline.Advance(
                    rendererTimeSeconds);
            }

            if (playbackTimeline.HasFinished)
            {
                return false;
            }

            playbackTimeline.BeginCurrentNote(
                rendererTimeSeconds);

            SongNote? note =
                playbackTimeline.CurrentNote;

            if (note is null)
            {
                return false;
            }

            NoteVisual currentNote =
                _renderer.CreateMovingNoteVisual(
                    note,
                    rendererTimeSeconds,
                    playbackTimeline
                        .CurrentNoteStartTimeSeconds,
                    NoteSpawnX);

            DisplayNote(
                currentNote.StringNumber,
                currentNote.Fret,
                currentNote.X);

            if (currentNote.IsHit)
            {
                playbackTimeline
                    .MarkCurrentNoteComplete();

                MarkNoteReached();
            }

            return true;
        }

        // Temporary method retained while MainWindow
        // still uses the original one-note-at-a-time
        // animation.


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