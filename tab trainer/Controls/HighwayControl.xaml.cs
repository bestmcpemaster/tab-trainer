using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using tab_trainer.Models;
using System.Collections.Generic;
using System.Linq;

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

        public HighwayControl()
        {
            InitializeComponent();
        }
        private Song? _song;

        private readonly List<SongNote> _timeline = new();

        private int _currentIndex;
        public bool ShowNextNote()
        {
            if (_currentIndex >= _timeline.Count)
                return false;

            SongNote note = _timeline[_currentIndex++];

            DisplayNote(
                note.StringNumber,
                note.Fret);

            return true;
        }
        public void LoadSong(Song song)
        {
            _song = song;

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