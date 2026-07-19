using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.Wave;
using tab_trainer.Data;
using tab_trainer.Models;
using tab_trainer.Services;

namespace tab_trainer
{
    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _animationTimer;
        private readonly List<WaveInCapabilities> _inputDevices = new();

        private WaveInEvent? _waveIn;
        private ProgressBar? _inputLevelMeter;
        private TextBlock? _inputLevelText;

        private double _notePosition = 650;
        private double _smoothedInputLevel;
        private Song? _loadedSong;
        private readonly List<SongNote> _playableNotes = new();
        private int _currentNoteIndex;
        private readonly GuitarProService _guitarProService = new();

        public MainWindow()
        {
            InitializeComponent();

            BuildChordMenu();
            SelectChord(ChordLibrary.GetByName("G"), updateStatus: false);

            _animationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };

            _animationTimer.Tick += AnimationTimer_Tick;

            CreateInputLevelMeter();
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

            for (int i = 0; i < WaveIn.DeviceCount; i++)
            {
                WaveInCapabilities device = WaveIn.GetCapabilities(i);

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

            int usbDeviceIndex = -1;

            for (int i = 0; i < _inputDevices.Count; i++)
            {
                string deviceName = _inputDevices[i].ProductName;

                if (deviceName.Contains(
                    "USB Audio",
                    StringComparison.OrdinalIgnoreCase))
                {
                    usbDeviceIndex = i;
                    break;
                }
            }

            InputDeviceComboBox.SelectedIndex =
                usbDeviceIndex >= 0 ? usbDeviceIndex : 0;
        }

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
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

            _notePosition = 650;

            Canvas.SetLeft(NoteMarker, _notePosition);
            Canvas.SetLeft(FretNumber, _notePosition + 16);

            NoteMarker.Fill = Brushes.DodgerBlue;

            _animationTimer.Start();
            UpdateStatus("Listening...", StatusKind.Listening);
        }

        private bool StartAudioInput()
        {
            StopAudioInput();

            try
            {
                _waveIn = new WaveInEvent
                {
                    DeviceNumber = InputDeviceComboBox.SelectedIndex,
                    WaveFormat = new WaveFormat(
                        sampleRate: 44100,
                        channels: 1),
                    BufferMilliseconds = 40
                };

                _waveIn.DataAvailable += WaveIn_DataAvailable;
                _waveIn.RecordingStopped += WaveIn_RecordingStopped;

                _waveIn.StartRecording();

                Title = "Tab Trainer — listening to guitar";
                return true;
            }
            catch (Exception exception)
            {
                StopAudioInput();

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

        private void WaveIn_DataAvailable(
            object? sender,
            WaveInEventArgs e)
        {
            double maximumSample = 0;

            for (int index = 0; index < e.BytesRecorded; index += 2)
            {
                short sample = BitConverter.ToInt16(e.Buffer, index);
                double sampleLevel = Math.Abs(sample / 32768.0);

                if (sampleLevel > maximumSample)
                {
                    maximumSample = sampleLevel;
                }
            }

            double percentage = maximumSample * 100;

            _smoothedInputLevel =
                (_smoothedInputLevel * 0.72) +
                (percentage * 0.28);

            Dispatcher.BeginInvoke(() =>
            {
                double displayedLevel =
                    Math.Clamp(_smoothedInputLevel, 0, 100);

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

        private void WaveIn_RecordingStopped(
            object? sender,
            StoppedEventArgs e)
        {
            if (e.Exception is null)
            {
                return;
            }

            Dispatcher.BeginInvoke(() =>
            {
                UpdateStatus(
                    "Audio recording stopped unexpectedly",
                    StatusKind.Error);

                MessageBox.Show(
                    e.Exception.Message,
                    "Audio recording stopped",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            });
        }

        private void AnimationTimer_Tick(
            object? sender,
            EventArgs e)
        {
            _notePosition -= 3;

            Canvas.SetLeft(NoteMarker, _notePosition);
            Canvas.SetLeft(FretNumber, _notePosition + 16);

            if (_notePosition <= 150)
            {
                NoteMarker.Fill = Brushes.LimeGreen;

                if (!DisplayNextImportedNote())
                {
                    _animationTimer.Stop();
                }
            }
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
                _loadedSong = _guitarProService.Load(dialog.FileName);
                Song song = _loadedSong;

                BuildPlayableNoteQueue(song);

                if (_playableNotes.Count == 0)
                {
                    UpdateStatus(
                        "The imported song contains no playable six-string guitar notes",
                        StatusKind.Warning);
                }
                else
                {
                    DisplayNextImportedNote();
                }

                int measureCount = song.Tracks
                    .Sum(track => track.Measures.Count);

                int beatCount = song.Tracks
                    .SelectMany(track => track.Measures)
                    .Sum(measure => measure.Beats.Count);

                int noteCount = song.Tracks
                    .SelectMany(track => track.Measures)
                    .SelectMany(measure => measure.Beats)
                    .Sum(beat => beat.Notes.Count);

                UpdateStatus(
                    $"Loaded {noteCount:N0} notes from {song.Title}",
                    StatusKind.Success);

                MessageBox.Show(
                    $"Title: {song.Title}\n" +
                    $"Artist: {song.Artist}\n" +
                    $"Album: {song.Album}\n" +
                    $"Tempo: {song.Tempo} BPM\n" +
                    $"Time signature: " +
                    $"{song.TimeSignatureNumerator}/" +
                    $"{song.TimeSignatureDenominator}\n\n" +
                    $"Tracks: {song.Tracks.Count:N0}\n" +
                    $"Measures: {measureCount:N0}\n" +
                    $"Beats: {beatCount:N0}\n" +
                    $"Notes: {noteCount:N0}",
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
        private void BuildPlayableNoteQueue(Song song)
        {
            _playableNotes.Clear();

            IEnumerable<SongNote> importedNotes = song.Tracks
                .SelectMany(track => track.Measures)
                .SelectMany(measure => measure.Beats)
                .SelectMany(beat => beat.Notes)
                .Where(note =>
                    note.StringNumber >= 1 &&
                    note.StringNumber <= 6)
                .OrderBy(note => note.StartTimeSeconds)
                .ThenBy(note => note.StringNumber);

            _playableNotes.AddRange(importedNotes);
            _currentNoteIndex = 0;
        }

        private bool DisplayNextImportedNote()
        {
            if (_currentNoteIndex >= _playableNotes.Count)
            {
                UpdateStatus(
                    "Reached the end of the imported notes",
                    StatusKind.Success);

                return false;
            }

            SongNote note = _playableNotes[_currentNoteIndex];
            _currentNoteIndex++;

            DisplayImportedNote(note);

            UpdateStatus(
                $"Note {_currentNoteIndex:N0} of {_playableNotes.Count:N0}: " +
                $"string {note.StringNumber}, fret {note.Fret}",
                StatusKind.Information);

            return true;
        }

        private void DisplayImportedNote(SongNote note)
        {
            const double firstStringTop = 27;
            const double stringSpacing = 60;

            double noteTop =
                firstStringTop +
                ((note.StringNumber - 1) * stringSpacing);

            _notePosition = 650;

            Canvas.SetLeft(NoteMarker, _notePosition);
            Canvas.SetTop(NoteMarker, noteTop);

            Canvas.SetLeft(FretNumber, _notePosition + 16);
            Canvas.SetTop(FretNumber, noteTop + 9);

            FretNumber.Text = note.Fret.ToString();
            NoteMarker.Fill = Brushes.DodgerBlue;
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
            if (_waveIn is null)
            {
                return;
            }

            _waveIn.DataAvailable -= WaveIn_DataAvailable;
            _waveIn.RecordingStopped -= WaveIn_RecordingStopped;

            try
            {
                _waveIn.StopRecording();
            }
            catch
            {
                // The device may already have stopped.
            }

            _waveIn.Dispose();
            _waveIn = null;
        }

        private void MainWindow_Closed(
            object? sender,
            EventArgs e)
        {
            _animationTimer.Stop();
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
