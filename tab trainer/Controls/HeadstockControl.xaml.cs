using System.Windows.Controls;

using System.Windows;
using System.Windows.Media;

namespace tab_trainer.Controls
{
    /// <summary>
    /// Displays a fixed six-string guitar headstock.
    ///
    /// This control owns only the visual representation
    /// and six-string selection interaction.
    /// It does not own tuning or pitch-detection logic.
    /// </summary>
    public partial class HeadstockControl : UserControl
    {
        public static readonly DependencyProperty SelectedStringProperty =
            DependencyProperty.Register(
                nameof(SelectedString),
                typeof(int),
                typeof(HeadstockControl),
                new FrameworkPropertyMetadata(
                    6,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnSelectedStringChanged),
                IsValidStringNumber);

        public int SelectedString
        {
            get => (int)GetValue(SelectedStringProperty);
            set => SetValue(SelectedStringProperty, value);
        }

        public HeadstockControl()
        {
            InitializeComponent();

            UpdateSelectionVisuals();
        }

        private static bool IsValidStringNumber(
            object value)
        {
            return value is int stringNumber &&
                   stringNumber is >= 1 and <= 6;
        }

        private static void OnSelectedStringChanged(
            DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            HeadstockControl control =
                (HeadstockControl)dependencyObject;

            control.UpdateSelectionVisuals();
        }

        private void TuningPeg_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is not Button button ||
                !int.TryParse(
                    button.Tag?.ToString(),
                    out int stringNumber))
            {
                return;
            }

            SetCurrentValue(
                SelectedStringProperty,
                stringNumber);
        }

        private void UpdateSelectionVisuals()
        {
            if (String1Line is null)
            {
                return;
            }

            Brush selectedBrush =
                (Brush)FindResource(
                    "SelectedStringBrush");

            String1Line.Stroke =
                GetStringBrush(
                    1,
                    selectedBrush);

            String2Line.Stroke =
                GetStringBrush(
                    2,
                    selectedBrush);

            String3Line.Stroke =
                GetStringBrush(
                    3,
                    selectedBrush);

            String4Line.Stroke =
                GetStringBrush(
                    4,
                    selectedBrush);

            String5Line.Stroke =
                GetStringBrush(
                    5,
                    selectedBrush);

            String6Line.Stroke =
                GetStringBrush(
                    6,
                    selectedBrush);

            String1PegHighlight.Visibility =
                GetSelectionVisibility(1);

            String2PegHighlight.Visibility =
                GetSelectionVisibility(2);

            String3PegHighlight.Visibility =
                GetSelectionVisibility(3);

            String4PegHighlight.Visibility =
                GetSelectionVisibility(4);

            String5PegHighlight.Visibility =
                GetSelectionVisibility(5);

            String6PegHighlight.Visibility =
                GetSelectionVisibility(6);
        }

        private Brush GetStringBrush(
            int stringNumber,
            Brush selectedBrush)
        {
            if (SelectedString == stringNumber)
            {
                return selectedBrush;
            }

            return (Brush)FindResource(
                $"String{stringNumber}Brush");
        }

        private Visibility GetSelectionVisibility(
            int stringNumber)
        {
            return SelectedString == stringNumber
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }
}
