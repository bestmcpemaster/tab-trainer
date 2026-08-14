using System;
using System.Collections.Generic;
using System.Linq;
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

        private const double NoteWidth = 36;
        private const double PixelsPerSecond = 375;
        private const double FeedbackDurationSeconds = 0.35;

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

            NoteVisual.Visibility =
                Visibility.Collapsed;
        }

        public double NoteSpawnX =>
            Math.Max(
                HighwayCanvas.ActualWidth -
                NoteWidth,
                PlayLineX);

        public bool HasPlayableNotes =>
            _playbackTimeline?.NoteCount > 0;

        public double GetSongPlaybackTime(
            double playbackTimeSeconds)
        {
            return playbackTimeSeconds -
                   GetLeadInSeconds();
        }

        public double GetPlaybackTime(
            double songTimeSeconds)
        {
            return Math.Max(
                0.0,
                songTimeSeconds +
                GetLeadInSeconds());
        }

        public void SeekToSongTime(
            double songTimeSeconds)
        {
            PlaybackTimeline playbackTimeline =
                _playbackTimeline ??
                throw new InvalidOperationException(
                    "A PlaybackTimeline must be assigned " +
                    "before seeking playback.");

            playbackTimeline.Seek(
                songTimeSeconds -
                FeedbackDurationSeconds);

            UpdatePlaybackFrame(
                GetPlaybackTime(
                    songTimeSeconds));
        }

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

            HideAllNoteControls();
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
                GetLeadInSeconds();

            /*
             * Song time begins before zero for rendering purposes.
             * This gives notes time to travel from the right edge
             * instead of appearing immediately when Start is pressed.
             */
            double visualPlaybackTimeSeconds =
                playbackTimeSeconds -
                leadInSeconds;

            playbackTimeline.UpdateCurrentNote(
                visualPlaybackTimeSeconds -
                FeedbackDurationSeconds);

            List<NoteVisual> noteVisuals =
                _renderer.CreateMovingNoteVisuals(
                    playbackTimeline
                        .EnumerateVisibleNotes(
                            visualPlaybackTimeSeconds,
                            leadInSeconds,
                            FeedbackDurationSeconds),
                    visualPlaybackTimeSeconds)
                .ToList();

            EnsureNoteControlCapacity(
                noteVisuals.Count);

            for (int i = 0;
                 i < noteVisuals.Count;
                 i++)
            {
                _noteControls[i].Display(
                    noteVisuals[i]);
            }

            HideUnusedNoteControls(
                noteVisuals.Count);

            bool hasReachedPlaybackEnd =
                visualPlaybackTimeSeconds >=
                playbackTimeline.DurationSeconds +
                FeedbackDurationSeconds;

            if (playbackTimeline.HasFinished &&
                hasReachedPlaybackEnd)
            {
                HideAllNoteControls();

                return false;
            }

            return true;
        }

        private double GetLeadInSeconds()
        {
            return Math.Max(
                       NoteSpawnX - PlayLineX,
                       0) /
                   PixelsPerSecond;
        }

        public void ResetNote()
        {
            HideAllNoteControls();
        }

        private void EnsureNoteControlCapacity(
            int requiredCount)
        {
            while (_noteControls.Count <
                   requiredCount)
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
