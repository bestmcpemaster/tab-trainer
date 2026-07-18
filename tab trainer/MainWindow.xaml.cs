using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.Wave;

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

        public MainWindow()
        {
            InitializeComponent();

            _animationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };

            _animationTimer.Tick += AnimationTimer_Tick;

            CreateInputLevelMeter();
            LoadInputDevices();

            Closed += MainWindow_Closed;
        }

        private void CreateInputLevelMeter()
        {
            if (Content is not Grid mainGrid)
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

            // Bottom controls are now on row 3 because the menu uses row 0.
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
                MessageBox.Show("Please select an audio input device.");
                return;
            }

            StartAudioInput();

            _notePosition = 650;

            Canvas.SetLeft(NoteMarker, _notePosition);
            Canvas.SetLeft(FretNumber, _notePosition + 16);

            NoteMarker.Fill = Brushes.DodgerBlue;

            _animationTimer.Start();
        }

        private void StartAudioInput()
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
            }
            catch (Exception exception)
            {
                StopAudioInput();

                MessageBox.Show(
                    "The selected audio input could not be started.\n\n" +
                    exception.Message,
                    "Audio input error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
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
                _animationTimer.Stop();
                NoteMarker.Fill = Brushes.LimeGreen;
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

            if (dialog.ShowDialog() == true)
            {
                MessageBox.Show(
                    $"Selected file:\n{dialog.FileName}",
                    "Tab Trainer",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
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
    }
}