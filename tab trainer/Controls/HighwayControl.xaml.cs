using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using tab_trainer.Models;
using tab_trainer.Rendering;

namespace tab_trainer.Controls
{
    public partial class HighwayControl : UserControl
    {
        public const double PlayLineX = 150;
        public const double DefaultNoteStartX = 650;
        public double NoteSpawnX =>
     Math.Max(
         HighwayCanvas.ActualWidth - NoteVisual.Width,
         PlayLineX);

        private const double FirstStringTop = 27;
        private const double StringSpacing = 60;
       

        // The note travels 200 pixels for every second of song time.
        private const double PixelsPerSecond = 187.5;

        // This places a note at DefaultNoteStartX when playback begins.
        private const double LeadInSeconds =
            (DefaultNoteStartX - PlayLineX) / PixelsPerSecond;

        private const double NotePassedDistance = 50;

        private readonly List<SongNote> _timeline = new();
        private readonly Stopwatch _playbackClock = new();

        private readonly HighwayRenderer _renderer =
            new(PlayLineX, PixelsPerSecond);

        private Song? _song;
        private int _currentIndex;

        public HighwayControl()
        {
            InitializeComponent();
        }

        public double CurrentTimeSeconds =>
            _playbackClock.Elapsed.TotalSeconds - LeadInSeconds;

        public bool IsPlaying =>
            _playbackClock.IsRunning;

        public bool HasPlayableNotes =>
        _renderer.NoteCount > 0;

        public void LoadSong(Song song)
        {
            _song = song;
            _renderer.LoadSong(song);

            _playbackClock.Reset();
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
        }

        public void StartPlayback()
        {
            _playbackClock.Restart();
        }

        public void StopPlayback()
        {
            _playbackClock.Stop();
        }

        public void ResetPlayback()
        {
            _playbackClock.Reset();
            _currentIndex = 0;

            ResetNote();
        }

        public bool UpdatePlaybackFrame()
        {

            NoteVisual? currentNote =
    _renderer.GetCurrentNote(CurrentTimeSeconds);

            if (currentNote != null)
            {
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
            return false;
        }

        // Temporary method retained while MainWindow still uses
        // the original one-note-at-a-time animation.
        public bool ShowNextNote()
        {
            if (_currentIndex >= _timeline.Count)
            {
                return false;
            }

            SongNote note = _timeline[_currentIndex++];

            DisplayNote(
                note.StringNumber,
                note.Fret);

            return true;
        }

        public void DisplayNote(
    int stringNumber,
    int fret,
    double horizontalPosition = DefaultNoteStartX)
        {
            double noteTop =
                FirstStringTop +
                ((stringNumber - 1) * StringSpacing);

            Canvas.SetLeft(NoteVisual, horizontalPosition);
            Canvas.SetTop(NoteVisual, noteTop);

            NoteTransform.X = 0;

            FretNumberText.Text = fret.ToString();
            NoteMarker.Fill = Brushes.DodgerBlue;
        }

        public void SetNotePosition(double horizontalPosition)
        {
            double basePosition =
                Canvas.GetLeft(NoteVisual);

            if (double.IsNaN(basePosition))
            {
                basePosition = DefaultNoteStartX;
            }

            NoteTransform.X =
                horizontalPosition - basePosition;
        }

        public void MarkNoteReached()
        {
            NoteMarker.Fill = Brushes.LimeGreen;
        }

        public void ResetNote()
        {
            Canvas.SetLeft(NoteVisual, NoteSpawnX);
            NoteTransform.X = 0;

            NoteMarker.Fill = Brushes.DodgerBlue;
        }
    }
}