using Microsoft.Win32;
using System;
using System.Windows;
using System.Windows.Media;
using tab_trainer.Data;
using tab_trainer.Models;
using tab_trainer.Playback;
using tab_trainer.Presentation;
using tab_trainer.Results;
using tab_trainer.Services;

namespace tab_trainer
{
    public partial class MainWindow : Window
    {
        private Song? _loadedSong;

        private readonly SongImportCoordinator _songImportCoordinator;
        private readonly PlaybackSession _playbackSession = new();
        private readonly ChordPresenter _chordPresenter;
        private readonly AudioInputService _audioInputService;
        private readonly AudioInputMenuPresenter _audioInputMenuPresenter;
        private readonly DetectionFilterService
            _performanceDetectionService;
        private readonly PerformanceEvaluator
            _performanceEvaluator = new();
        private readonly PracticeModeController
            _practiceModeController = new();

        private bool _isPerformanceInputRunning;

        public MainWindow()
        {
            InitializeComponent();

            _audioInputService =
                new AudioInputService();

            YinNoteDetectionService performancePitchDetection =
                new(
                    _audioInputService);

            _performanceDetectionService =
                new DetectionFilterService(
                    performancePitchDetection);

            _performanceDetectionService.DetectionAvailable +=
                PerformanceDetectionService_DetectionAvailable;

            _audioInputMenuPresenter =
                new AudioInputMenuPresenter(
                    SelectInputDeviceMenu,
                    RefreshInputDevicesMenu,
                    _audioInputService);

            _audioInputMenuPresenter.Initialize();

            Highway.SetPlaybackTimeline(
                _playbackSession.Timeline);

            _chordPresenter = new ChordPresenter(
                ChordsMenu,
                ChordDiagram,
                CurrentChordNameText,
                StrumDirectionText,
                StrumDirectionLabel);

            _chordPresenter.ChordSelected +=
                ChordPresenter_ChordSelected;

            _songImportCoordinator = new SongImportCoordinator(
                new GuitarProService(),
                new SongStatisticsService(),
                new SongInformationFormatter());

            CompositionTarget.Rendering += OnRendering;

            _chordPresenter.Initialize("G");

            UpdateStatus(
                "Ready",
                StatusKind.Ready);

            Closed += MainWindow_Closed;
        }

        private void ChordPresenter_ChordSelected(
            object? sender,
            ChordShape chord)
        {
            UpdateStatus(
                $"Selected chord: {chord.Name}",
                StatusKind.Information);
        }

        private void StartButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_playbackSession.IsRunning)
            {
                return;
            }

            if (!Highway.HasPlayableNotes)
            {
                UpdateStatus(
                    "Import a song containing playable guitar notes before starting",
                    StatusKind.Warning);

                MessageBox.Show(
                    "Please import a song containing playable six-string guitar notes.",
                    "Tab Trainer",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            Highway.ResetNote();

            _performanceEvaluator.Reset(
                _playbackSession.Timeline);

            _practiceModeController.Reset(
                Highway.GetSongPlaybackTime(0.0));

            bool isEvaluationActive =
                StartPerformanceInput();

            _playbackSession.Start();

            UpdateStatus(
                GetPlaybackStartedMessage(
                    isEvaluationActive),
                isEvaluationActive
                    ? StatusKind.Listening
                    : StatusKind.Warning);
        }

        private void StopButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _playbackSession.Stop();
            StopPerformanceInput();

            _practiceModeController.Reset(
                Highway.GetSongPlaybackTime(0.0));

            UpdateStatus(
                "Playback stopped",
                StatusKind.Ready);
        }

        private void RestartButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _playbackSession.Stop();
            StopPerformanceInput();

            _performanceEvaluator.Reset(
                _playbackSession.Timeline);

            _practiceModeController.Reset(
                Highway.GetSongPlaybackTime(0.0));

            Highway.ResetNote();

            UpdateStatus(
                "Returned to the beginning",
                StatusKind.Information);
        }

        private void AnimationTimer_Tick(
            object? sender,
            EventArgs e)
        {
            double playbackTimeSeconds =
                _playbackSession.CurrentTimeSeconds;

            if (_isPerformanceInputRunning)
            {
                _performanceEvaluator.MarkReachedNotes(
                    _playbackSession.Timeline,
                    Highway.GetSongPlaybackTime(
                        playbackTimeSeconds));
            }

            double songTimeSeconds =
                Highway.GetSongPlaybackTime(
                    playbackTimeSeconds);

            bool shouldPracticeWait =
                _isPerformanceInputRunning &&
                _practiceModeController.ShouldWait(
                    _playbackSession.Timeline,
                    songTimeSeconds);

            if (shouldPracticeWait)
            {
                _playbackSession.Pause();
            }

            bool noteDisplayed =
                Highway.UpdatePlaybackFrame(
                    playbackTimeSeconds);

            if (shouldPracticeWait)
            {
                SongNote? waitingNote =
                    _practiceModeController.WaitingNote;

                if (waitingNote is not null)
                {
                    UpdateStatus(
                        $"Practice Mode — play string " +
                        $"{waitingNote.StringNumber}, " +
                        $"fret {waitingNote.Fret}",
                        StatusKind.Listening);
                }

                return;
            }

            if (noteDisplayed)
            {
                return;
            }

            _playbackSession.Complete();
            StopPerformanceInput();

            _practiceModeController.Reset(
                Highway.GetSongPlaybackTime(0.0));

            UpdateStatus(
                "Reached the end of the imported notes",
                StatusKind.Success);
        }

        private void OnRendering(
            object? sender,
            EventArgs e)
        {
            if (_playbackSession.State != PlaybackState.Playing)
            {
                return;
            }

            AnimationTimer_Tick(sender, e);
        }

        private void OpenTuner_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (_playbackSession.IsRunning)
            {
                _playbackSession.Stop();
                StopPerformanceInput();

                _practiceModeController.Reset(
                    Highway.GetSongPlaybackTime(0.0));

                UpdateStatus(
                    "Playback stopped for the tuner",
                    StatusKind.Information);
            }

            int deviceNumber =
                _audioInputMenuPresenter
                    .SelectedDeviceNumber;

            if (deviceNumber < 0)
            {
                _audioInputMenuPresenter.RefreshDevices();

                deviceNumber =
                    _audioInputMenuPresenter
                        .SelectedDeviceNumber;
            }

            if (deviceNumber < 0)
            {
                UpdateStatus(
                    "No audio input device is available",
                    StatusKind.Warning);

                MessageBox.Show(
                    "Connect or enable an audio input device, " +
                    "then choose Input > Refresh Devices.",
                    "Guitar Tuner",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            TunerWindow tunerWindow =
                new(
                    _audioInputService,
                    deviceNumber)
                {
                    Owner = this
                };

            tunerWindow.ShowDialog();
        }

        private void OpenGuitarPro_Click(
            object sender,
            RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Title = "Open Guitar Pro File",
                Filter =
                    "Guitar Pro files (*.gp3;*.gp4;*.gp5;*.gpx;*.gp)|" +
                    "*.gp3;*.gp4;*.gp5;*.gpx;*.gp|" +
                    "All files (*.*)|*.*"
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                SongImportResult result =
                    _songImportCoordinator.Import(dialog.FileName);

                _loadedSong = result.Song;
                Song song = _loadedSong;

                Highway.LoadSong(song);

                _performanceEvaluator.Reset(
                    _playbackSession.Timeline);

                _practiceModeController.Reset(
                    Highway.GetSongPlaybackTime(0.0));

                if (!Highway.HasPlayableNotes)
                {
                    UpdateStatus(
                        "The imported song contains no playable six-string guitar notes",
                        StatusKind.Warning);
                }
                else
                {
                    Highway.ResetNote();

                    UpdateStatus(
                        result.StatusMessage,
                        StatusKind.Success);
                }

                MessageBox.Show(
                    result.InformationText,
                    "Imported Song Information",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                UpdateStatus(
                    "Unable to load Guitar Pro file",
                    StatusKind.Error);

                MessageBox.Show(
                    exception.Message,
                    "Guitar Pro Import",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void Exit_Click(
            object sender,
            RoutedEventArgs e)
        {
            Close();
        }

        private void About_Click(
            object sender,
            RoutedEventArgs e)
        {
            MessageBox.Show(
                "Tab Trainer\n\nGuitar practice with your own tabs.",
                "About Tab Trainer",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void PracticeModeToggle_Checked(
            object sender,
            RoutedEventArgs e)
        {
            double activationSongTime =
                Highway.GetSongPlaybackTime(
                    _playbackSession.IsRunning
                        ? _playbackSession.CurrentTimeSeconds
                        : 0.0);

            _practiceModeController.Enable(
                activationSongTime);

            UpdateStatus(
                "Practice Mode enabled",
                StatusKind.Information);
        }

        private void PracticeModeToggle_Unchecked(
            object sender,
            RoutedEventArgs e)
        {
            _practiceModeController.Disable();

            if (_playbackSession.State ==
                PlaybackState.Paused)
            {
                _playbackSession.Resume();
            }

            UpdateStatus(
                "Practice Mode disabled",
                StatusKind.Information);
        }

        private void UpdateStatus(
            string message,
            StatusKind kind)
        {
            StatusText.Text = message;

            StatusIndicator.Fill = kind switch
            {
                StatusKind.Ready => Brushes.YellowGreen,
                StatusKind.Listening => Brushes.DodgerBlue,
                StatusKind.Success => Brushes.LimeGreen,
                StatusKind.Information => Brushes.DeepSkyBlue,
                StatusKind.Warning => Brushes.Gold,
                StatusKind.Error => Brushes.OrangeRed,
                _ => Brushes.LightGray
            };
        }

        private bool StartPerformanceInput()
        {
            int deviceNumber =
                _audioInputMenuPresenter
                    .SelectedDeviceNumber;

            if (deviceNumber < 0)
            {
                _audioInputMenuPresenter.RefreshDevices();

                deviceNumber =
                    _audioInputMenuPresenter
                        .SelectedDeviceNumber;
            }

            if (deviceNumber < 0)
            {
                return false;
            }

            try
            {
                _performanceDetectionService.Start();
                _audioInputService.Start(deviceNumber);
                _isPerformanceInputRunning = true;

                return true;
            }
            catch
            {
                StopPerformanceInput();
                return false;
            }
        }

        private string GetPlaybackStartedMessage(
            bool isEvaluationActive)
        {
            if (!isEvaluationActive)
            {
                return _practiceModeController.IsEnabled
                    ? "Playback started — Practice Mode needs an input device"
                    : "Playback started without input evaluation";
            }

            return _practiceModeController.IsEnabled
                ? "Practice Mode started — play each note at the line"
                : "Playback started — listening for your guitar";
        }

        private void StopPerformanceInput()
        {
            _isPerformanceInputRunning = false;

            _audioInputService.Stop();
            _performanceDetectionService.Stop();
        }

        private void PerformanceDetectionService_DetectionAvailable(
            object? sender,
            DetectionFrame frame)
        {
            Dispatcher.BeginInvoke(
                new Action(
                    () =>
                    {
                        if (!_isPerformanceInputRunning ||
                            !_playbackSession.IsRunning)
                        {
                            return;
                        }

                        if (!frame.HasNotes)
                        {
                            _performanceEvaluator
                                .ObserveNoDetection();

                            return;
                        }

                        DetectedNote detectedNote =
                            frame.Notes[0];

                        double songTimeSeconds =
                            Highway.GetSongPlaybackTime(
                                _playbackSession
                                    .CurrentTimeSeconds);

                        _performanceEvaluator
                            .EvaluateDetection(
                                _playbackSession.Timeline,
                                detectedNote,
                                songTimeSeconds);

                        if (_playbackSession.State ==
                                PlaybackState.Paused &&
                            _practiceModeController
                                .TryCompleteWaitingNote())
                        {
                            _playbackSession.Resume();

                            UpdateStatus(
                                "Correct — continuing Practice Mode",
                                StatusKind.Success);
                        }
                    }));
        }

        private void MainWindow_Closed(
            object? sender,
            EventArgs e)
        {
            CompositionTarget.Rendering -= OnRendering;

            _playbackSession.Stop();
            StopPerformanceInput();

            _performanceDetectionService.DetectionAvailable -=
                PerformanceDetectionService_DetectionAvailable;

            _performanceDetectionService.Dispose();
            _audioInputService.Dispose();
        }

        private enum StatusKind
        {
            Ready,
            Listening,
            Success,
            Information,
            Warning,
            Error
        }
    }
}
