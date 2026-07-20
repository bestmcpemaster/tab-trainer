using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using tab_trainer.Models;

namespace tab_trainer.Controls
{
    public partial class HighwayControl : UserControl
    {
        public const double PlayLineX = 150;
        public const double DefaultNoteStartX = 650;

        private const double FirstStringTop = 27;
        private const double StringSpacing = 60;
        private const double FretTextOffsetX = 16;
        private const double FretTextOffsetY = 9;

        private readonly List<SongNote> _timeline = new();
        private readonly Stopwatch _playbackClock = new();

        private Song? _song;
        private int _currentIndex;

        public HighwayControl()
        {
            InitializeComponent();
        }

        public double CurrentTimeSeconds =>
            _playbackClock.Elapsed.TotalSeconds;

        public bool IsPlaying =>
            _playbackClock.IsRunning;

        public void LoadSong(Song song)
        {
            _song = song;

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

            Canvas.SetLeft(NoteMarker, horizontalPosition);
            Canvas.SetTop(NoteMarker, noteTop);

            Canvas.SetLeft(
                FretNumberText,
                horizontalPosition + FretTextOffsetX);

            Canvas.SetTop(
                FretNumberText,
                noteTop + FretTextOffsetY);

            FretNumberText.Text = fret.ToString();
            NoteMarker.Fill = Brushes.DodgerBlue;
        }

        public void SetNotePosition(double horizontalPosition)
        {
            Canvas.SetLeft(NoteMarker, horizontalPosition);

            Canvas.SetLeft(
                FretNumberText,
                horizontalPosition + FretTextOffsetX);
        }

        public void MarkNoteReached()
        {
            NoteMarker.Fill = Brushes.LimeGreen;
        }

        public void ResetNote()
        {
            SetNotePosition(DefaultNoteStartX);
            NoteMarker.Fill = Brushes.DodgerBlue;
        }
    }
}