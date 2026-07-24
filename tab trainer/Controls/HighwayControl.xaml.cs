using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using tab_trainer.Models;
using tab_trainer.Playback;
using tab_trainer.Rendering;

namespace tab_trainer.Controls
{
    public partial class HighwayControl : UserControl
    {
        public const double PlayLineX = 150;
        public const double DefaultNoteStartX = 650;

        private const double NoteWidth = 46;

        // The note travels 187.5 pixels for every second.
        private const double PixelsPerSecond = 187.5;

        private const int MaximumVisibleNotes = 5;

        private PlaybackTimeline? _playbackTimeline;
        private readonly HighwayRenderer _renderer;

        private readonly List<HighwayNoteControl>
            _noteControls = new();

        public HighwayControl()
        {
            InitializeComponent();

            _renderer =
                new HighwayRenderer(
                    PlayLineX,
                    PixelsPerSecond);

            // The original XAML prototype remains in the file
            // temporarily, but it is no longer displayed.
            NoteVisual.Visibility =
                Visibility.Collapsed;

            for (int i = 0;
                 i < MaximumVisibleNotes;
                 i++)
            {
                HighwayNoteControl noteControl =
                    new HighwayNoteControl
                    {
                        Visibility =
                            Visibility.Collapsed
                    };

                _noteControls.Add(
                    noteControl);

                NotesCanvas.Children.Add(
                    noteControl);
            }
        }

        public double NoteSpawnX =>
            Math.Max(
                HighwayCanvas.ActualWidth -
                NoteWidth,
                PlayLineX);

        public bool HasPlayableNotes =>
            _playbackTimeline?.NoteCount > 0;

        public void LoadSong(
            Song song)
        {
            PlaybackTimeline playbackTimeline =
                _playbackTimeline ??
                throw new InvalidOperationException(
                    "A PlaybackTimeline must be assigned " +
                    "before loading a song.");

            playbackTimeline.LoadSong(
                song);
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
                HideAllNoteControls();

                return false;
            }

            playbackTimeline.BeginCurrentNote(
                rendererTimeSeconds);

            int displayedNoteCount = 0;
            NoteVisual? currentNoteVisual = null;

            IEnumerable<NoteVisual> noteVisuals =
                _renderer.CreateMovingNoteVisuals(
                    playbackTimeline
                        .EnumerateVisibleNotes(
                            MaximumVisibleNotes),
                    rendererTimeSeconds,
                    playbackTimeline
                        .CurrentNoteStartTimeSeconds,
                    NoteSpawnX);

            foreach (NoteVisual noteVisual
                     in noteVisuals)
            {
                if (displayedNoteCount >=
                    _noteControls.Count)
                {
                    break;
                }

                if (currentNoteVisual is null)
                {
                    currentNoteVisual =
                        noteVisual;
                }

                _noteControls[
                    displayedNoteCount]
                    .Display(
                        noteVisual);

                displayedNoteCount++;
            }

            HideUnusedNoteControls(
                displayedNoteCount);

            if (currentNoteVisual is null)
            {
                return false;
            }

            if (currentNoteVisual.IsHit)
            {
                playbackTimeline
                    .MarkCurrentNoteComplete();
            }

            return true;
        }

        public void ResetNote()
        {
            HideAllNoteControls();
        }

        private void HideUnusedNoteControls(
            int displayedNoteCount)
        {
            for (int i = displayedNoteCount;
                 i < _noteControls.Count;
                 i++)
            {
                _noteControls[i].Hide();
            }
        }

        private void HideAllNoteControls()
        {
            HideUnusedNoteControls(
                0);
        }
    }
}