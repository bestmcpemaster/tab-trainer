using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using tab_trainer.Models;

namespace tab_trainer.Controls
{
    public partial class ChordDiagramControl : UserControl
    {
        public static readonly DependencyProperty ChordProperty =
            DependencyProperty.Register(
                nameof(Chord),
                typeof(ChordShape),
                typeof(ChordDiagramControl),
                new PropertyMetadata(null, OnChordChanged));

        public ChordShape? Chord
        {
            get => (ChordShape?)GetValue(ChordProperty);
            set => SetValue(ChordProperty, value);
        }

        public ChordDiagramControl()
        {
            InitializeComponent();
            UpdateChordDisplay();
        }

        private static void OnChordChanged(
            DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            var control = (ChordDiagramControl)dependencyObject;
            control.UpdateChordDisplay();
        }

        private void UpdateChordDisplay()
        {
            ChordNameText.Text = Chord?.Name ?? "-";

            DiagramCanvas.Children.Clear();

            DrawStrings();
        }

        private void DrawStrings()
        {
            const double left = 20;
            const double top = 20;
            const double spacing = 30;
            const double height = 170;

            for (int i = 0; i < 6; i++)
            {
                Line stringLine = new Line
                {
                    X1 = left + (i * spacing),
                    Y1 = top,
                    X2 = left + (i * spacing),
                    Y2 = top + height,
                    Stroke = Brushes.White,
                    StrokeThickness = 2
                };

                DiagramCanvas.Children.Add(stringLine);
            }
        }
    }
}