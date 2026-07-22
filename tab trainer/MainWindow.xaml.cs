using tab_trainer.Results;
using Microsoft.Win32;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using tab_trainer.Controls;
using tab_trainer.Data;
using tab_trainer.Models;
using tab_trainer.Services;

namespace tab_trainer
{
    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _animationTimer;
        private readonly AudioInputService _audioInputService = new();

        private readonly List<WaveInCapabilities> _inputDevices = new();

        
        private ProgressBar? _inputLevelMeter;
        private TextBlock? _inputLevelText;

        private double _notePosition = 650;
        private double _noteStartX;

        private readonly Stopwatch _noteTravelClock = new();

        private const double NotePixelsPerSecond = 187.5;
        private double NoteTravelDurationSeconds =>
    Math.Max(
        (_noteStartX - HighwayControl.PlayLineX) /
        NotePixelsPerSecond,
        0.1);

       
        private Song? _loadedSong;
        private readonly GuitarProService _guitarProService = new();
        private readonly SongStatisticsService _songStatisticsService = new();
        private readonly SongInformationFormatter _songInformationFormatter = new();
        private readonly SongImportCoordinator _songImportCoordinator;
        private bool _isAnimating;
        private void AudioInputService_InputLevelChanged(
    object? sender,
    double displayedLevel)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_inputLevelMeter is not null)
                {
                    _inputLevelMeter.Value = displayedLevel;
                }

                if (_inputLevelText is not null)
                {
                    _inputLevelText.Text =
                        $"Input level: {displayedLevel:0}%";
                }
            });
        }

        private void AudioInputService_RecordingStoppedUnexpectedly(
            object? sender,
            Exception exception)
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateStatus(
                    "Audio recording stopped unexpectedly",
                    StatusKind.Error);

                MessageBox.Show(
                    exception.Message,
                    "Audio recording stopped",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            });
        }

        public MainWindow()
        {
            InitializeComponent();
            _songImportCoordinator = new SongImportCoordinator(
            _guitarProService,
            _songStatisticsService,
            _songInformationFormatter);
            CompositionTarget.Rendering += OnRendering;

            BuildChordMenu();
            SelectChord(ChordLibrary.GetByName("G"), updateStatus: false);

            _animationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };

            _animationTimer.Tick += AnimationTimer_Tick;

            CreateInputLevelMeter();

            _audioInputService.InputLevelChanged +=
                AudioInputService_InputLevelChanged;

            _audioInputService.RecordingStoppedUnexpectedly +=
                AudioInputService_RecordingStoppedUnexpectedly;

            LoadInputDevices();

            UpdateStatus("Ready", StatusKind.Ready);

            Closed += MainWindow_Closed;
        }

        private void BuildChordMenu()
        {
            ChordsMenu.Items.Clear();

            foreach (ChordShape chord in ChordLibrary.All)
            {
                MenuItem chordMenuItem = new()
                {
                    Header = chord.Name,
                    Tag = chord,
                    IsCheckable = true
                };

                chordMenuItem.Click += ChordMenuItem_Click;
                ChordsMenu.Items.Add(chordMenuItem);
            }
        }

        private void ChordMenuItem_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem &&
                menuItem.Tag is ChordShape chord)
            {
                SelectChord(chord);
            }
        }

        private void SelectChord(
            ChordShape chord,
            bool updateStatus = true)
        {
            ChordDiagram.Chord = chord;
            CurrentChordNameText.Text = chord.Name;

            if (chord.Direction == StrumDirection.Up)
            {
                StrumDirectionText.Text = "↑";
                StrumDirectionLabel.Text = "Up strum";
            }
            else
            {
                StrumDirectionText.Text = "↓";
                StrumDirectionLabel.Text = "Down strum";
            }

            foreach (object item in ChordsMenu.Items)
            {
                if (item is MenuItem menuItem)
                {
                    menuItem.IsChecked =
                        menuItem.Tag is ChordShape menuChord &&
                        ReferenceEquals(menuChord, chord);
                }
            }

            if (updateStatus)
            {
                UpdateStatus(
                    $"Selected chord: {chord.Name}",
                    StatusKind.Information);
            }
        }

        private void CreateInputLevelMeter()
        {
            if (Content is not Grid outerGrid ||
                outerGrid.Children.Count == 0 ||
                outerGrid.Children[0] is not Grid mainGrid)
            {
                return;
            }

            StackPanel meterPanel = new()
            {
                Orientation = Orientation.Vertical,
                Width = 220,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 15, 0, 0)
            };

            Grid.SetRow(meterPanel, 3);

            _inputLevelText = new TextBlock
            {
                Text = "Input level: 0%",
                Foreground = Brushes.White,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 5)
            };

            _inputLevelMeter = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Height = 18,
                Width = 220
            };

            meterPanel.Children.Add(_inputLevelText);
            meterPanel.Children.Add(_inputLevelMeter);

            mainGrid.Children.Add(meterPanel);
        }

        private void LoadInputDevices()
        {
            InputDeviceComboBox.Items.Clear();
            _inputDevices.Clear();

            _audioInputService.RefreshInputDevices();

            foreach (WaveInCapabilities device
                     in _audioInputService.InputDevices)
            {
                _inputDevices.Add(device);
                InputDeviceComboBox.Items.Add(device);
            }

            if (InputDeviceComboBox.Items.Count == 0)
            {
                UpdateStatus(
                    "No audio input devices were found",
                    StatusKind.Warning);

                MessageBox.Show(
                    "No audio input devices were found.",
                    "Tab Trainer",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            InputDeviceComboBox.SelectedIndex =
                _audioInputService.FindPreferredDeviceIndex();
        }

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            if (_animationTimer.IsEnabled)
            {
                return;
            }
            if (InputDeviceComboBox.SelectedIndex < 0)
            {
                UpdateStatus(
                    "Select an audio input device before starting",
                    StatusKind.Warning);

                MessageBox.Show("Please select an audio input device.");
                return;
            }

            if (!StartAudioInput())
            {
                return;
            }

            _noteStartX = Highway.NoteSpawnX;
            _notePosition = _noteStartX;
            _noteTravelClock.Restart();

            Highway.ResetPlayback();
            Highway.StartPlayback();
            Highway.SetNotePosition(_notePosition);

            _isAnimating = true;
            UpdateStatus("Listening...", StatusKind.Listening);
        }

        private bool StartAudioInput()
        {
            try
            {
                _audioInputService.Start(
                    InputDeviceComboBox.SelectedIndex);

                Title = "Tab Trainer — listening to guitar";
                return true;
            }
            catch (Exception exception)
            {
                _audioInputService.Stop();

                UpdateStatus(
                    "The selected audio input could not be started",
                    StatusKind.Error);

                MessageBox.Show(
                    "The selected audio input could not be started.\n\n" +
                    exception.Message,
                    "Audio input error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                return false;
            }
        }

       

       

        private void AnimationTimer_Tick(
    object? sender,
    EventArgs e)
        {
            double elapsedSeconds =
     _noteTravelClock.Elapsed.TotalSeconds;

            double progress =
                Math.Clamp(
                    elapsedSeconds / NoteTravelDurationSeconds,
                    0,
                    1);

            _notePosition =
                _noteStartX -
                ((_noteStartX - HighwayControl.PlayLineX) * progress);

            Highway.SetNotePosition(_notePosition);

            if (_notePosition <= HighwayControl.PlayLineX)
            {
                Highway.MarkNoteReached();

                if (Highway.ShowNextNote())
                {
                    _noteStartX = Highway.NoteSpawnX;
                    _notePosition = _noteStartX;

                    _noteTravelClock.Restart();

                    Highway.SetNotePosition(_notePosition);
                }
                else
                {
                    _isAnimating = false;
                    _noteTravelClock.Stop();

                    Highway.StopPlayback();
                    StopAudioInput();

                    UpdateStatus(
                        "Reached the end of the imported notes",
                        StatusKind.Success);
                }
            }
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (!_isAnimating)
            {
                return;
            }

            AnimationTimer_Tick(sender, e);
        }


        private void OpenGuitarPro_Click(object sender, RoutedEventArgs e)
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

                if (!Highway.ShowNextNote())
                {
                    UpdateStatus(
                        "The imported song contains no playable six-string guitar notes",
                        StatusKind.Warning);
                }
                else
                {
                    Highway.SetNotePosition(Highway.NoteSpawnX);
                }

                UpdateStatus(
                    result.StatusMessage,
                    StatusKind.Success);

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
       

       

       

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void About_Click(object sender, RoutedEventArgs e)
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

        private void StopAudioInput()
        {
            _audioInputService.Stop();
        }

        private void MainWindow_Closed(
            object? sender,
            EventArgs e)
        {
            _isAnimating = false;
            Highway.StopPlayback();
            StopAudioInput();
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
