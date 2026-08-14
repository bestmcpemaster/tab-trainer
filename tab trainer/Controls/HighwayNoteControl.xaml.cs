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
            Width =
                noteVisual.Width;

            Height =
                noteVisual.Height;

            FretNumberText.Text =
                noteVisual.Fret.ToString();

            NoteMarker.CornerRadius =
                new CornerRadius(
                    noteVisual.CornerRadius);

            NoteMarker.Background =
                noteVisual.EvaluationState switch
                {
                    Models.NoteEvaluationState.Correct =>
                        Brushes.LimeGreen,
                    Models.NoteEvaluationState.Almost =>
                        Brushes.Gold,
                    Models.NoteEvaluationState.Wrong =>
                        Brushes.OrangeRed,
                    _ => Brushes.DeepSkyBlue
                };

            Opacity =
                noteVisual.Opacity;

            /*
             * NoteVisual.X and NoteVisual.Y represent the center
             * of the note, so subtract half the rendered size.
             */
            double left =
                noteVisual.X -
                (noteVisual.Width / 2.0);

            double top =
                noteVisual.Y -
                (noteVisual.Height / 2.0);

            Canvas.SetLeft(
                this,
                Math.Round(left));

            Canvas.SetTop(
                this,
                Math.Round(top));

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
