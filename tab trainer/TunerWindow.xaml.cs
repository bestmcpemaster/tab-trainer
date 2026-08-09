using System;
using System.ComponentModel;
using System.Media;
using System.Windows;
using System.Windows.Media;
using tab_trainer.Services;
using tab_trainer.ViewModels;

namespace tab_trainer
{
    /// <summary>
    /// Composes the tuner UI and owns the lifetime of its audio session.
    /// Tuning decisions and pitch detection remain in their existing owners.
    /// </summary>
    public partial class TunerWindow : Window
    {
        private static readonly TimeSpan InTuneChimeCooldown =
            TimeSpan.FromSeconds(2);

        private readonly AudioInputService _audioInputService;
        private readonly DetectionFilterService _noteDetectionService;
        private readonly TunerViewModel _viewModel;
        private readonly int _inputDeviceNumber;

        private bool _hasStarted;
        private bool _isClosed;
        private DateTime _lastInTuneChimeTime =
            DateTime.MinValue;

        public TunerWindow(
            AudioInputService audioInputService,
            int inputDeviceNumber)
        {
            InitializeComponent();

            _audioInputService =
                audioInputService ??
                throw new ArgumentNullException(
                    nameof(audioInputService));

            if (inputDeviceNumber < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(inputDeviceNumber));
            }

            _inputDeviceNumber =
                inputDeviceNumber;

            YinNoteDetectionService yinDetectionService =
                new(
                    _audioInputService);

            _noteDetectionService =
                new DetectionFilterService(
                    yinDetectionService);

            _viewModel =
                new TunerViewModel(
                    _noteDetectionService,
                    _audioInputService);

            _viewModel.PropertyChanged +=
                TunerViewModel_PropertyChanged;

            DataContext = _viewModel;
        }

        private void TunerViewModel_PropertyChanged(
            object? sender,
            PropertyChangedEventArgs e)
        {
            if (e.PropertyName !=
                    nameof(TunerViewModel.IsInTune) ||
                !_viewModel.HasTuningFeedback ||
                !_viewModel.IsInTune)
            {
                return;
            }

            Dispatcher.BeginInvoke(
                new Action(
                    PlayInTuneChime));
        }

        private void PlayInTuneChime()
        {
            if (_isClosed ||
                !_viewModel.HasTuningFeedback ||
                !_viewModel.IsInTune)
            {
                return;
            }

            DateTime now =
                DateTime.UtcNow;

            if (now - _lastInTuneChimeTime <
                InTuneChimeCooldown)
            {
                return;
            }

            _lastInTuneChimeTime = now;
            SystemSounds.Asterisk.Play();
        }

        private void TunerWindow_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            if (_hasStarted)
            {
                return;
            }

            _hasStarted = true;

            try
            {
                if (_inputDeviceNumber >=
                    _audioInputService.InputDevices.Count)
                {
                    SetAudioStatus(
                        "The selected audio input is no longer available.",
                        Brushes.Gold);

                    return;
                }

                _viewModel.Start();
                _audioInputService.Start(
                    _inputDeviceNumber);

                string deviceName =
                    _audioInputService
                        .InputDevices[_inputDeviceNumber]
                        .ProductName;

                SetAudioStatus(
                    $"Listening to {deviceName}",
                    Brushes.LimeGreen);
            }
            catch (Exception exception)
            {
                _viewModel.Stop();
                _audioInputService.Stop();

                SetAudioStatus(
                    $"Audio input unavailable: {exception.Message}",
                    Brushes.OrangeRed);
            }
        }

        private void SetAudioStatus(
            string message,
            Brush indicatorBrush)
        {
            AudioStatusText.Text = message;
            AudioStatusIndicator.Fill = indicatorBrush;
        }

        private void CloseButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            Close();
        }

        private void TunerWindow_Closed(
            object? sender,
            EventArgs e)
        {
            _isClosed = true;

            _viewModel.PropertyChanged -=
                TunerViewModel_PropertyChanged;

            _viewModel.Dispose();
            _noteDetectionService.Dispose();
            _audioInputService.Stop();
        }
    }
}
