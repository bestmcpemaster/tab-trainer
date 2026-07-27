using NAudio.Wave;
using System;
using System.Collections.Generic;

namespace tab_trainer.Services
{
    public sealed class AudioInputService : IDisposable
    {
        private readonly List<WaveInCapabilities> _inputDevices = new();

        private WaveInEvent? _waveIn;
        private double _smoothedInputLevel;
        private bool _isDisposed;

        public IReadOnlyList<WaveInCapabilities> InputDevices =>
            _inputDevices;

        public bool IsRecording => _waveIn is not null;

        public event EventHandler<double>? InputLevelChanged;

        public event EventHandler<float[]>? SamplesAvailable;

        public event EventHandler<Exception>?
            RecordingStoppedUnexpectedly;

        public void RefreshInputDevices()
        {
            ThrowIfDisposed();

            _inputDevices.Clear();

            for (int deviceIndex = 0;
                 deviceIndex < WaveIn.DeviceCount;
                 deviceIndex++)
            {
                WaveInCapabilities device =
                    WaveIn.GetCapabilities(deviceIndex);

                _inputDevices.Add(device);
            }
        }

        public int FindPreferredDeviceIndex()
        {
            for (int index = 0;
                 index < _inputDevices.Count;
                 index++)
            {
                string deviceName =
                    _inputDevices[index].ProductName;

                if (deviceName.Contains(
                    "USB Audio",
                    StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }

            return _inputDevices.Count > 0 ? 0 : -1;
        }

        public void Start(int deviceNumber)
        {
            ThrowIfDisposed();

            if (deviceNumber < 0 ||
                deviceNumber >= _inputDevices.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(deviceNumber),
                    "The selected audio input device is invalid.");
            }

            Stop();

            _smoothedInputLevel = 0;

            try
            {
                _waveIn = new WaveInEvent
                {
                    DeviceNumber = deviceNumber,
                    WaveFormat = new WaveFormat(
                        sampleRate: 44100,
                        channels: 1),
                    BufferMilliseconds = 40
                };

                _waveIn.DataAvailable +=
                    WaveIn_DataAvailable;

                _waveIn.RecordingStopped +=
                    WaveIn_RecordingStopped;

                _waveIn.StartRecording();
            }
            catch
            {
                Stop();
                throw;
            }
        }

        public void Stop()
        {
            if (_waveIn is null)
            {
                return;
            }

            WaveInEvent waveIn = _waveIn;
            _waveIn = null;

            waveIn.DataAvailable -=
                WaveIn_DataAvailable;

            waveIn.RecordingStopped -=
                WaveIn_RecordingStopped;

            try
            {
                waveIn.StopRecording();
            }
            catch
            {
                // The device may already have stopped.
            }

            waveIn.Dispose();
        }

        private void WaveIn_DataAvailable(
            object? sender,
            WaveInEventArgs e)
        {
            int sampleCount =
                e.BytesRecorded / 2;

            float[] samples =
                new float[sampleCount];

            double maximumSample = 0;

            for (int sampleIndex = 0;
                 sampleIndex < sampleCount;
                 sampleIndex++)
            {
                int byteIndex =
                    sampleIndex * 2;

                short sample =
                    BitConverter.ToInt16(
                        e.Buffer,
                        byteIndex);

                float normalizedSample =
                    sample / 32768.0f;

                samples[sampleIndex] =
                    normalizedSample;

                double sampleLevel =
                    Math.Abs(normalizedSample);

                if (sampleLevel > maximumSample)
                {
                    maximumSample = sampleLevel;
                }
            }

            double percentage =
                maximumSample * 100;

            _smoothedInputLevel =
                (_smoothedInputLevel * 0.72) +
                (percentage * 0.28);

            double displayedLevel =
                Math.Clamp(
                    _smoothedInputLevel,
                    0,
                    100);

            InputLevelChanged?.Invoke(
                this,
                displayedLevel);

            SamplesAvailable?.Invoke(
                this,
                samples);
        }

        private void WaveIn_RecordingStopped(
            object? sender,
            StoppedEventArgs e)
        {
            if (e.Exception is not null)
            {
                RecordingStoppedUnexpectedly?.Invoke(
                    this,
                    e.Exception);
            }
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(
                _isDisposed,
                this);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            Stop();
            _isDisposed = true;
        }
    }
}