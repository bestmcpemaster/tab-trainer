using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using tab_trainer.Rendering;

namespace tab_trainer.Controls
{
    public partial class HighwayNoteControl : UserControl
    {
        public HighwayNoteControl()
        {
            InitializeComponent();
        }

        public void Display(
            NoteVisual noteVisual)
        {
            FretNumberText.Text =
                noteVisual.Fret.ToString();

            NoteMarker.Background =
                noteVisual.IsHit
                    ? Brushes.LimeGreen
                    : Brushes.DodgerBlue;

            NoteMarker.Width =
                noteVisual.Width;

            NoteMarker.Height =
                noteVisual.Height;

            NoteMarker.CornerRadius =
                new CornerRadius(
                    noteVisual.CornerRadius);

            Opacity =
                noteVisual.Opacity;

            double controlLeft =
                noteVisual.X -
                (ActualWidth / 2.0);

            double controlTop =
                noteVisual.Y -
                (ActualHeight / 2.0);

            Canvas.SetLeft(
                this,
                Math.Round(controlLeft));

            Canvas.SetTop(
                this,
                Math.Round(controlTop));

            Visibility =
                Visibility.Visible;
        }

        public void Hide()
        {
            Visibility =
                Visibility.Collapsed;
        }
    }
}