using System;
using tab_trainer.Models;
using tab_trainer.Services.Pitch;

namespace tab_trainer.Services
{
    /// <summary>
    /// Converts microphone samples into detected musical notes
    /// using the YIN pitch-detection algorithm.
    /// </summary>
    public sealed class YinNoteDetectionService :
        INoteDetectionService,
        IDisposable
    {
        private const int SampleRate = 44100;
        private const int DetectorBufferSize = 1764;

        private readonly AudioInputService _audioInputService;
        private readonly YinPitchDetector _pitchDetector;

        private bool _isRunning;
        private bool _isDisposed;

        public YinNoteDetectionService(
            AudioInputService audioInputService)
        {
            _audioInputService =
                audioInputService ??
                throw new ArgumentNullException(
                    nameof(audioInputService));

            _pitchDetector =
                new YinPitchDetector(
                    DetectorBufferSize)
                {
                    MinimumFrequency = 60.0,
                    MaximumFrequency = 1000.0,
                    Threshold = 0.10
                };
        }

        public event EventHandler<DetectionFrame>?
            DetectionAvailable;

        public bool IsRunning =>
            _isRunning;

        public void Start()
        {
            ThrowIfDisposed();

            if (_isRunning)
            {
                return;
            }

            _audioInputService.SamplesAvailable +=
                AudioInputService_SamplesAvailable;

            _isRunning = true;
        }

        public void Stop()
        {
            if (!_isRunning)
            {
                return;
            }

            _audioInputService.SamplesAvailable -=
                AudioInputService_SamplesAvailable;

            _isRunning = false;
        }

        public void ProcessSamples(
            ReadOnlySpan<float> samples)
        {
            ThrowIfDisposed();

            if (!_isRunning)
            {
                return;
            }

            if (samples.Length < DetectorBufferSize)
            {
                EmitNoPitchFrame();
                return;
            }

            float[] detectorSamples =
                samples
                    .Slice(
                        0,
                        DetectorBufferSize)
                    .ToArray();

            double volume =
                CalculateVolume(
                    detectorSamples);

            // Ignore extremely quiet input so ambient noise
            // is less likely to be interpreted as a note.
            if (volume < 0.5)
            {
                EmitNoPitchFrame();
                return;
            }

            PitchDetectionResult result =
                _pitchDetector.DetectPitch(
                    detectorSamples,
                    SampleRate);

            if (!result.IsDetected)
            {
                EmitNoPitchFrame();
                return;
            }

            MusicalNote musicalNote =
                PitchConverter.FromFrequency(
                    result.Frequency);

            double centsOff =
                PitchMath.FrequencyToCents(
                    result.Frequency,
                    musicalNote.Frequency);

            DetectedNote detectedNote =
                new()
                {
                    Frequency =
                        result.Frequency,

                    MidiNote =
                        musicalNote.MidiNumber,

                    NoteName =
                        musicalNote.DisplayName,

                    CentsOff =
                        centsOff,

                    Confidence =
                        result.Confidence,

                    Volume =
                        volume
                };

            DetectionFrame frame =
                new()
                {
                    Timestamp =
                        DateTime.UtcNow,

                    Notes =
                        new[]
                        {
                            detectedNote
                        }
                };

            DetectionAvailable?.Invoke(
                this,
                frame);
        }

        private void EmitNoPitchFrame()
        {
            DetectionAvailable?.Invoke(
                this,
                new DetectionFrame
                {
                    Timestamp =
                        DateTime.UtcNow
                });
        }

        private void AudioInputService_SamplesAvailable(
            object? sender,
            float[] samples)
        {
            ProcessSamples(samples);
        }

        private static double CalculateVolume(
            ReadOnlySpan<float> samples)
        {
            if (samples.IsEmpty)
            {
                return 0.0;
            }

            double sumOfSquares = 0.0;

            for (int index = 0;
                 index < samples.Length;
                 index++)
            {
                double sample =
                    samples[index];

                sumOfSquares +=
                    sample * sample;
            }

            double rootMeanSquare =
                Math.Sqrt(
                    sumOfSquares /
                    samples.Length);

            return Math.Clamp(
                rootMeanSquare * 200.0,
                0.0,
                100.0);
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
