using System.Windows.Controls;

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace tab_trainer.Controls
{
    /// <summary>
    /// Displays a fixed six-string guitar headstock.
    ///
    /// This control owns only the visual representation,
    /// six-string selection, and tuning-feedback display.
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

        public static readonly DependencyProperty
            HasTuningFeedbackProperty =
                DependencyProperty.Register(
                    nameof(HasTuningFeedback),
                    typeof(bool),
                    typeof(HeadstockControl),
                    new PropertyMetadata(
                        false,
                        OnTuningFeedbackChanged));

        public static readonly DependencyProperty
            IsTargetInTuneProperty =
                DependencyProperty.Register(
                    nameof(IsTargetInTune),
                    typeof(bool),
                    typeof(HeadstockControl),
                    new PropertyMetadata(
                        false,
                        OnTuningFeedbackChanged));

        public int SelectedString
        {
            get => (int)GetValue(SelectedStringProperty);
            set => SetValue(SelectedStringProperty, value);
        }

        public bool HasTuningFeedback
        {
            get => (bool)GetValue(HasTuningFeedbackProperty);
            set => SetValue(HasTuningFeedbackProperty, value);
        }

        public bool IsTargetInTune
        {
            get => (bool)GetValue(IsTargetInTuneProperty);
            set => SetValue(IsTargetInTuneProperty, value);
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

        private static void OnTuningFeedbackChanged(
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

            string feedbackState =
                GetFeedbackState();

            Brush pegBackground =
                (Brush)FindResource(
                    $"{feedbackState}PegBackgroundBrush");

            Brush pegBorder =
                (Brush)FindResource(
                    $"{feedbackState}PegBorderBrush");

            Effect pegGlow =
                (Effect)FindResource(
                    $"{feedbackState}PegGlow");

            UpdatePegHighlight(
                String1PegHighlight,
                1,
                pegBackground,
                pegBorder,
                pegGlow);

            UpdatePegHighlight(
                String2PegHighlight,
                2,
                pegBackground,
                pegBorder,
                pegGlow);

            UpdatePegHighlight(
                String3PegHighlight,
                3,
                pegBackground,
                pegBorder,
                pegGlow);

            UpdatePegHighlight(
                String4PegHighlight,
                4,
                pegBackground,
                pegBorder,
                pegGlow);

            UpdatePegHighlight(
                String5PegHighlight,
                5,
                pegBackground,
                pegBorder,
                pegGlow);

            UpdatePegHighlight(
                String6PegHighlight,
                6,
                pegBackground,
                pegBorder,
                pegGlow);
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

        private string GetFeedbackState()
        {
            if (!HasTuningFeedback)
            {
                return "Selected";
            }

            return IsTargetInTune
                ? "Correct"
                : "Incorrect";
        }

        private void UpdatePegHighlight(
            Border highlight,
            int stringNumber,
            Brush background,
            Brush border,
            Effect glow)
        {
            bool isSelected =
                SelectedString == stringNumber;

            highlight.Visibility =
                isSelected
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            highlight.Background = background;
            highlight.BorderBrush = border;
            highlight.Effect =
                isSelected
                    ? glow
                    : null;
        }
    }
}
