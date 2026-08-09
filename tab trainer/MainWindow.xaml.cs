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

        public MainWindow()
        {
            InitializeComponent();

            _audioInputService =
                new AudioInputService();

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
            _playbackSession.Start();

            UpdateStatus(
                "Playback started",
                StatusKind.Listening);
        }

        private void StopButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _playbackSession.Stop();

            UpdateStatus(
                "Playback stopped",
                StatusKind.Ready);
        }

        private void RestartButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            _playbackSession.Stop();
            Highway.ResetNote();

            UpdateStatus(
                "Returned to the beginning",
                StatusKind.Information);
        }

        private void AnimationTimer_Tick(
            object? sender,
            EventArgs e)
        {
            bool noteDisplayed =
                Highway.UpdatePlaybackFrame(
                    _playbackSession.CurrentTimeSeconds);

            if (noteDisplayed)
            {
                return;
            }

            _playbackSession.Complete();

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

        private void MainWindow_Closed(
            object? sender,
            EventArgs e)
        {
            CompositionTarget.Rendering -= OnRendering;

            _playbackSession.Stop();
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
