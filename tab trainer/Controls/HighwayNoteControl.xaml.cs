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

            NoteMarker.Fill =
                noteVisual.IsHit
                    ? Brushes.LimeGreen
                    : Brushes.DodgerBlue;

            Canvas.SetLeft(
                this,
                noteVisual.X);

            Canvas.SetTop(
                this,
                noteVisual.Y);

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