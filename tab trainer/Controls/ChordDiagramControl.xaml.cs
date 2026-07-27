using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using tab_trainer.Models;

namespace tab_trainer.Controls
{
    public partial class ChordDiagramControl : UserControl
    {
        private const int StringCount = 6;
        private const int VisibleFretCount = 5;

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

            Loaded += ChordDiagramControl_Loaded;
        }

        private static void OnChordChanged(
            DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            ChordDiagramControl control =
                (ChordDiagramControl)dependencyObject;

            control.UpdateChordDisplay();
        }

        private void ChordDiagramControl_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            UpdateChordDisplay();
        }

        private void DiagramCanvas_SizeChanged(
            object sender,
            SizeChangedEventArgs e)
        {
            UpdateChordDisplay();
        }

        private void UpdateChordDisplay()
        {
            if (DiagramCanvas is null)
            {
                return;
            }

            DiagramCanvas.Children.Clear();

            if (Chord is null)
            {
                return;
            }

            double canvasWidth = DiagramCanvas.ActualWidth;
            double canvasHeight = DiagramCanvas.ActualHeight;

            if (canvasWidth <= 0 || canvasHeight <= 0)
            {
                return;
            }

            /*
             * Every measurement is proportional to the available canvas.
             * There are no large fixed minimum sizes, so the diagram can
             * shrink cleanly inside the compact highway HUD.
             */
            double left = Math.Max(8, canvasWidth * 0.12);
            double right = Math.Max(8, canvasWidth * 0.12);
            double top = Math.Max(18, canvasHeight * 0.18);
            double bottom = Math.Max(5, canvasHeight * 0.05);

            double gridWidth =
                Math.Max(
                    1,
                    canvasWidth - left - right);

            double gridHeight =
                Math.Max(
                    1,
                    canvasHeight - top - bottom);

            double stringSpacing =
                gridWidth / (StringCount - 1);

            double fretSpacing =
                gridHeight / VisibleFretCount;

            DrawFretGrid(
                left,
                top,
                gridWidth,
                gridHeight,
                stringSpacing,
                fretSpacing);

            int[] frets = NormalizeArray(Chord.Frets);
            int[] fingers = NormalizeArray(Chord.Fingers);

            DrawStringIndicators(
                frets,
                left,
                top,
                stringSpacing,
                canvasHeight);

            DrawBarres(
                frets,
                fingers,
                left,
                top,
                stringSpacing,
                fretSpacing);

            DrawFingerDots(
                frets,
                fingers,
                left,
                top,
                stringSpacing,
                fretSpacing);
        }

        private static int[] NormalizeArray(int[]? source)
        {
            int[] values = new int[StringCount];

            if (source is null)
            {
                return values;
            }

            Array.Copy(
                source,
                values,
                Math.Min(source.Length, StringCount));

            return values;
        }

        private void DrawFretGrid(
            double left,
            double top,
            double gridWidth,
            double gridHeight,
            double stringSpacing,
            double fretSpacing)
        {
            double normalLineThickness =
                Math.Clamp(
                    Math.Min(gridWidth, gridHeight) * 0.012,
                    1,
                    1.7);

            double nutThickness =
                Math.Clamp(
                    fretSpacing * 0.16,
                    2.5,
                    5);

            for (int stringIndex = 0;
                 stringIndex < StringCount;
                 stringIndex++)
            {
                double x =
                    left + (stringIndex * stringSpacing);

                Line stringLine = new()
                {
                    X1 = x,
                    Y1 = top,
                    X2 = x,
                    Y2 = top + gridHeight,
                    Stroke = Brushes.White,
                    StrokeThickness = normalLineThickness,
                    SnapsToDevicePixels = true
                };

                DiagramCanvas.Children.Add(stringLine);
            }

            for (int fretIndex = 0;
                 fretIndex <= VisibleFretCount;
                 fretIndex++)
            {
                double y =
                    top + (fretIndex * fretSpacing);

                Line fretLine = new()
                {
                    X1 = left,
                    Y1 = y,
                    X2 = left + gridWidth,
                    Y2 = y,
                    Stroke = Brushes.White,
                    StrokeThickness =
                        fretIndex == 0
                            ? nutThickness
                            : normalLineThickness,
                    SnapsToDevicePixels = true
                };

                DiagramCanvas.Children.Add(fretLine);
            }
        }

        private void DrawStringIndicators(
            IReadOnlyList<int> frets,
            double left,
            double top,
            double stringSpacing,
            double canvasHeight)
        {
            double fontSize =
                Math.Clamp(
                    canvasHeight * 0.13,
                    10,
                    18);

            double indicatorY =
                Math.Max(
                    0,
                    top - (fontSize * 1.25));

            for (int stringIndex = 0;
                 stringIndex < StringCount;
                 stringIndex++)
            {
                int fret = frets[stringIndex];

                if (fret > 0)
                {
                    continue;
                }

                string symbol =
                    fret < 0 ? "×" : "○";

                TextBlock indicator = new()
                {
                    Text = symbol,
                    Foreground = Brushes.White,
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center
                };

                indicator.Measure(
                    new Size(
                        double.PositiveInfinity,
                        double.PositiveInfinity));

                double x =
                    left +
                    (stringIndex * stringSpacing) -
                    (indicator.DesiredSize.Width / 2);

                Canvas.SetLeft(indicator, x);
                Canvas.SetTop(indicator, indicatorY);

                DiagramCanvas.Children.Add(indicator);
            }
        }

        private void DrawFingerDots(
            IReadOnlyList<int> frets,
            IReadOnlyList<int> fingers,
            double left,
            double top,
            double stringSpacing,
            double fretSpacing)
        {
            double dotSize =
                Math.Clamp(
                    Math.Min(stringSpacing, fretSpacing) * 0.62,
                    9,
                    26);

            HashSet<int> barreStrings =
                GetBarreStrings(frets, fingers);

            for (int stringIndex = 0;
                 stringIndex < StringCount;
                 stringIndex++)
            {
                int fret = frets[stringIndex];

                if (fret <= 0 ||
                    fret > VisibleFretCount)
                {
                    continue;
                }

                if (barreStrings.Contains(stringIndex))
                {
                    continue;
                }

                double centerX =
                    left + (stringIndex * stringSpacing);

                double centerY =
                    top + ((fret - 0.5) * fretSpacing);

                Ellipse dot = new()
                {
                    Width = dotSize,
                    Height = dotSize,
                    Fill = new SolidColorBrush(
                        Color.FromRgb(63, 169, 245)),
                    Stroke = Brushes.White,
                    StrokeThickness =
                        Math.Clamp(dotSize * 0.08, 1, 1.5)
                };

                Canvas.SetLeft(
                    dot,
                    centerX - (dotSize / 2));

                Canvas.SetTop(
                    dot,
                    centerY - (dotSize / 2));

                DiagramCanvas.Children.Add(dot);

                int finger = fingers[stringIndex];

                if (finger > 0)
                {
                    AddFingerNumber(
                        finger,
                        centerX,
                        centerY,
                        dotSize);
                }
            }
        }

        private void DrawBarres(
            IReadOnlyList<int> frets,
            IReadOnlyList<int> fingers,
            double left,
            double top,
            double stringSpacing,
            double fretSpacing)
        {
            IEnumerable<IGrouping<(int Fret, int Finger), int>>
                groups =
                    Enumerable
                        .Range(0, StringCount)
                        .Where(index =>
                            frets[index] > 0 &&
                            fingers[index] > 0)
                        .GroupBy(index =>
                            (frets[index], fingers[index]))
                        .Where(group =>
                            group.Count() >= 2);

            foreach (
                IGrouping<(int Fret, int Finger), int>
                    group in groups)
            {
                int firstString = group.Min();
                int lastString = group.Max();

                bool coversContinuousRange =
                    Enumerable
                        .Range(
                            firstString,
                            lastString - firstString + 1)
                        .All(index =>
                            frets[index] == group.Key.Fret &&
                            fingers[index] == group.Key.Finger);

                if (!coversContinuousRange)
                {
                    continue;
                }

                if (group.Key.Fret > VisibleFretCount)
                {
                    continue;
                }

                double centerY =
                    top +
                    ((group.Key.Fret - 0.5) *
                     fretSpacing);

                double barHeight =
                    Math.Clamp(
                        Math.Min(
                            stringSpacing,
                            fretSpacing) * 0.58,
                        9,
                        24);

                double startX =
                    left +
                    (firstString * stringSpacing);

                double endX =
                    left +
                    (lastString * stringSpacing);

                Border barre = new()
                {
                    Width =
                        (endX - startX) + barHeight,
                    Height = barHeight,
                    Background = new SolidColorBrush(
                        Color.FromRgb(63, 169, 245)),
                    BorderBrush = Brushes.White,
                    BorderThickness =
                        new Thickness(
                            Math.Clamp(
                                barHeight * 0.08,
                                1,
                                1.5)),
                    CornerRadius =
                        new CornerRadius(barHeight / 2)
                };

                Canvas.SetLeft(
                    barre,
                    startX - (barHeight / 2));

                Canvas.SetTop(
                    barre,
                    centerY - (barHeight / 2));

                DiagramCanvas.Children.Add(barre);

                AddFingerNumber(
                    group.Key.Finger,
                    (startX + endX) / 2,
                    centerY,
                    barHeight);
            }
        }

        private static HashSet<int> GetBarreStrings(
            IReadOnlyList<int> frets,
            IReadOnlyList<int> fingers)
        {
            HashSet<int> result = new();

            IEnumerable<IGrouping<(int Fret, int Finger), int>>
                groups =
                    Enumerable
                        .Range(0, StringCount)
                        .Where(index =>
                            frets[index] > 0 &&
                            fingers[index] > 0)
                        .GroupBy(index =>
                            (frets[index], fingers[index]))
                        .Where(group =>
                            group.Count() >= 2);

            foreach (
                IGrouping<(int Fret, int Finger), int>
                    group in groups)
            {
                int firstString = group.Min();
                int lastString = group.Max();

                bool coversContinuousRange =
                    Enumerable
                        .Range(
                            firstString,
                            lastString - firstString + 1)
                        .All(index =>
                            frets[index] == group.Key.Fret &&
                            fingers[index] == group.Key.Finger);

                if (!coversContinuousRange)
                {
                    continue;
                }

                foreach (int stringIndex in group)
                {
                    result.Add(stringIndex);
                }
            }

            return result;
        }

        private void AddFingerNumber(
            int finger,
            double centerX,
            double centerY,
            double dotSize)
        {
            TextBlock number = new()
            {
                Text = finger.ToString(),
                Foreground = Brushes.White,
                FontSize =
                    Math.Clamp(
                        dotSize * 0.55,
                        7,
                        15),
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center
            };

            number.Measure(
                new Size(
                    double.PositiveInfinity,
                    double.PositiveInfinity));

            Canvas.SetLeft(
                number,
                centerX -
                (number.DesiredSize.Width / 2));

            Canvas.SetTop(
                number,
                centerY -
                (number.DesiredSize.Height / 2));

            DiagramCanvas.Children.Add(number);
        }
    }
}