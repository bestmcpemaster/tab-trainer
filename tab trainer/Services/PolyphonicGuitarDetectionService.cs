using NAudio.Dsp;
using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;
using tab_trainer.Services.Pitch;

namespace tab_trainer.Services
{
    /// <summary>
    /// Detects up to six simultaneous pitches in the six-string guitar range
    /// from a shared microphone signal using a windowed spectral analysis.
    /// </summary>
    public sealed class PolyphonicGuitarDetectionService :
        INoteDetectionService,
        IDisposable
    {
        private const int SampleRate = 44100;
        private const int AnalysisBufferSize = 8192;
        private const int FftSize = 32768;
        private const int FftExponent = 15;
        private const int MinimumMidiNote = 35;
        private const int MaximumMidiNote = 88;
        private const int MaximumDetectedNotes = 6;
        private const double MinimumVolume = 0.5;
        private const double RelativeMagnitudeThreshold = 0.06;
        private const double NoiseMagnitudeMultiplier = 6.0;
        private const double HarmonicSuppressionRatio = 0.75;
        private const double ReattackVolumeRatio = 1.25;
        private const double ReattackMinimumVolumeIncrease = 1.0;

        private readonly AudioInputService _audioInputService;
        private readonly float[] _analysisSamples =
            new float[AnalysisBufferSize];

        private readonly double[] _window =
            new double[AnalysisBufferSize];

        private readonly Complex[] _fftBuffer =
            new Complex[FftSize];

        private readonly double[] _candidateMagnitudes =
            new double[
                MaximumMidiNote -
                MinimumMidiNote + 1];

        private int _bufferedSampleCount;
        private double _minimumActiveVolume =
            double.PositiveInfinity;
        private bool _isRunning;
        private bool _isDisposed;

        public PolyphonicGuitarDetectionService(
            AudioInputService audioInputService)
        {
            _audioInputService =
                audioInputService ??
                throw new ArgumentNullException(
                    nameof(audioInputService));

            for (int sampleIndex = 0;
                 sampleIndex < AnalysisBufferSize;
                 sampleIndex++)
            {
                _window[sampleIndex] =
                    FastFourierTransform.HannWindow(
                        sampleIndex,
                        AnalysisBufferSize);
            }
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

            _bufferedSampleCount = 0;
            _minimumActiveVolume =
                double.PositiveInfinity;
            Array.Clear(
                _analysisSamples);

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

            _bufferedSampleCount = 0;
            _minimumActiveVolume =
                double.PositiveInfinity;
            _isRunning = false;
        }

        public void ProcessSamples(
            ReadOnlySpan<float> samples)
        {
            ThrowIfDisposed();

            if (!_isRunning ||
                samples.IsEmpty)
            {
                return;
            }

            AppendSamples(
                samples);

            if (_bufferedSampleCount <
                AnalysisBufferSize)
            {
                EmitNoPitchFrame();
                return;
            }

            double volume =
                CalculateVolume(
                    _analysisSamples);

            if (volume < MinimumVolume)
            {
                _minimumActiveVolume =
                    double.PositiveInfinity;
                EmitNoPitchFrame();
                return;
            }

            bool isFreshAttack =
                !double.IsPositiveInfinity(
                    _minimumActiveVolume) &&
                volume >=
                    _minimumActiveVolume *
                    ReattackVolumeRatio &&
                volume -
                    _minimumActiveVolume >=
                    ReattackMinimumVolumeIncrease;

            if (isFreshAttack)
            {
                EmitNoPitchFrame();
                _minimumActiveVolume = volume;
            }
            else
            {
                _minimumActiveVolume =
                    Math.Min(
                        _minimumActiveVolume,
                        volume);
            }

            IReadOnlyList<DetectedNote> detectedNotes =
                DetectNotes(
                    volume);

            DetectionAvailable?.Invoke(
                this,
                new DetectionFrame
                {
                    Timestamp = DateTime.UtcNow,
                    Notes = detectedNotes
                });
        }

        private void AppendSamples(
            ReadOnlySpan<float> samples)
        {
            if (samples.Length >=
                AnalysisBufferSize)
            {
                samples
                    .Slice(
                        samples.Length -
                        AnalysisBufferSize)
                    .CopyTo(
                        _analysisSamples);

                _bufferedSampleCount =
                    AnalysisBufferSize;

                return;
            }

            int retainedSampleCount =
                Math.Min(
                    _bufferedSampleCount,
                    AnalysisBufferSize -
                    samples.Length);

            if (retainedSampleCount > 0)
            {
                Array.Copy(
                    _analysisSamples,
                    _bufferedSampleCount -
                    retainedSampleCount,
                    _analysisSamples,
                    0,
                    retainedSampleCount);
            }

            samples.CopyTo(
                _analysisSamples.AsSpan(
                    retainedSampleCount));

            _bufferedSampleCount =
                retainedSampleCount +
                samples.Length;
        }

        private IReadOnlyList<DetectedNote> DetectNotes(
            double volume)
        {
            PrepareSpectrum();

            double maximumMagnitude = 0.0;

            for (int midiNote = MinimumMidiNote;
                 midiNote <= MaximumMidiNote;
                 midiNote++)
            {
                double frequency =
                    PitchMath.MidiToFrequency(
                        midiNote);

                double magnitude =
                    GetPeakMagnitude(
                        frequency,
                        out _);

                int candidateIndex =
                    midiNote -
                    MinimumMidiNote;

                _candidateMagnitudes[candidateIndex] =
                    magnitude;

                maximumMagnitude =
                    Math.Max(
                        maximumMagnitude,
                        magnitude);
            }

            if (maximumMagnitude <= 0.0)
            {
                return Array.Empty<DetectedNote>();
            }

            double noiseMagnitude =
                CalculateNoiseMagnitude();

            double magnitudeThreshold =
                Math.Max(
                    maximumMagnitude *
                    RelativeMagnitudeThreshold,
                    noiseMagnitude *
                    NoiseMagnitudeMultiplier);

            List<PitchCandidate> candidates =
                new();

            for (int midiNote = MinimumMidiNote;
                 midiNote <= MaximumMidiNote;
                 midiNote++)
            {
                int candidateIndex =
                    midiNote -
                    MinimumMidiNote;

                double magnitude =
                    _candidateMagnitudes[candidateIndex];

                if (magnitude < magnitudeThreshold ||
                    !IsLocalMaximum(
                        candidateIndex,
                        magnitude))
                {
                    continue;
                }

                double targetFrequency =
                    PitchMath.MidiToFrequency(
                        midiNote);

                GetPeakMagnitude(
                    targetFrequency,
                    out double detectedFrequency);

                candidates.Add(
                    new PitchCandidate(
                        midiNote,
                        detectedFrequency,
                        magnitude));
            }

            List<PitchCandidate> fundamentals =
                SuppressLikelyHarmonics(
                    candidates);

            return fundamentals
                .OrderByDescending(
                    candidate =>
                        candidate.Magnitude)
                .Take(
                    MaximumDetectedNotes)
                .OrderBy(
                    candidate =>
                        candidate.MidiNote)
                .Select(
                    candidate =>
                        CreateDetectedNote(
                            candidate,
                            maximumMagnitude,
                            volume))
                .ToArray();
        }

        private void PrepareSpectrum()
        {
            for (int sampleIndex = 0;
                 sampleIndex < AnalysisBufferSize;
                 sampleIndex++)
            {
                _fftBuffer[sampleIndex].X =
                    (float)(
                        _analysisSamples[sampleIndex] *
                        _window[sampleIndex]);

                _fftBuffer[sampleIndex].Y = 0.0f;
            }

            for (int sampleIndex = AnalysisBufferSize;
                 sampleIndex < FftSize;
                 sampleIndex++)
            {
                _fftBuffer[sampleIndex].X = 0.0f;
                _fftBuffer[sampleIndex].Y = 0.0f;
            }

            FastFourierTransform.FFT(
                true,
                FftExponent,
                _fftBuffer);
        }

        private double GetPeakMagnitude(
            double targetFrequency,
            out double detectedFrequency)
        {
            double lowerFrequency =
                targetFrequency *
                Math.Pow(
                    2.0,
                    -45.0 / 1200.0);

            double upperFrequency =
                targetFrequency *
                Math.Pow(
                    2.0,
                    45.0 / 1200.0);

            int firstBin =
                Math.Max(
                    1,
                    FrequencyToBin(
                        lowerFrequency));

            int lastBin =
                Math.Min(
                    (FftSize / 2) - 2,
                    FrequencyToBin(
                        upperFrequency));

            int peakBin = firstBin;
            double peakMagnitude = 0.0;

            for (int bin = firstBin;
                 bin <= lastBin;
                 bin++)
            {
                double magnitude =
                    GetMagnitude(bin);

                if (magnitude > peakMagnitude)
                {
                    peakMagnitude = magnitude;
                    peakBin = bin;
                }
            }

            double refinedBin =
                RefinePeakBin(
                    peakBin);

            detectedFrequency =
                refinedBin *
                SampleRate /
                FftSize;

            return peakMagnitude;
        }

        private double CalculateNoiseMagnitude()
        {
            int firstBin =
                FrequencyToBin(
                    PitchMath.MidiToFrequency(
                        MinimumMidiNote));

            int lastBin =
                FrequencyToBin(
                    PitchMath.MidiToFrequency(
                        MaximumMidiNote));

            double[] magnitudes =
                new double[
                    lastBin -
                    firstBin + 1];

            for (int bin = firstBin;
                 bin <= lastBin;
                 bin++)
            {
                magnitudes[bin - firstBin] =
                    GetMagnitude(bin);
            }

            Array.Sort(
                magnitudes);

            return magnitudes[
                magnitudes.Length / 2];
        }

        private bool IsLocalMaximum(
            int candidateIndex,
            double magnitude)
        {
            double previousMagnitude =
                candidateIndex > 0
                    ? _candidateMagnitudes[
                        candidateIndex - 1]
                    : 0.0;

            double nextMagnitude =
                candidateIndex + 1 <
                _candidateMagnitudes.Length
                    ? _candidateMagnitudes[
                        candidateIndex + 1]
                    : 0.0;

            return magnitude >=
                       previousMagnitude &&
                   magnitude >=
                       nextMagnitude;
        }

        private static List<PitchCandidate>
            SuppressLikelyHarmonics(
                IReadOnlyList<PitchCandidate> candidates)
        {
            List<PitchCandidate> accepted =
                new();

            foreach (PitchCandidate candidate in
                     candidates.OrderBy(
                         candidate =>
                             candidate.Frequency))
            {
                bool isLikelyHarmonic = false;

                foreach (PitchCandidate lowerCandidate in
                         accepted)
                {
                    double frequencyRatio =
                        candidate.Frequency /
                        lowerCandidate.Frequency;

                    int harmonicNumber =
                        (int)Math.Round(
                            frequencyRatio);

                    if (harmonicNumber < 2 ||
                        harmonicNumber > 6)
                    {
                        continue;
                    }

                    double harmonicFrequency =
                        lowerCandidate.Frequency *
                        harmonicNumber;

                    double centsDifference =
                        Math.Abs(
                            PitchMath.FrequencyToCents(
                                candidate.Frequency,
                                harmonicFrequency));

                    if (centsDifference <= 35.0 &&
                        candidate.Magnitude <
                        lowerCandidate.Magnitude *
                        HarmonicSuppressionRatio)
                    {
                        isLikelyHarmonic = true;
                        break;
                    }
                }

                if (!isLikelyHarmonic)
                {
                    accepted.Add(
                        candidate);
                }
            }

            return accepted;
        }

        private static DetectedNote CreateDetectedNote(
            PitchCandidate candidate,
            double maximumMagnitude,
            double volume)
        {
            MusicalNote musicalNote =
                PitchConverter.FromMidi(
                    candidate.MidiNote);

            return new DetectedNote
            {
                Frequency =
                    candidate.Frequency,
                MidiNote =
                    candidate.MidiNote,
                NoteName =
                    musicalNote.DisplayName,
                CentsOff =
                    PitchMath.FrequencyToCents(
                        candidate.Frequency,
                        musicalNote.Frequency),
                Confidence =
                    Math.Clamp(
                        0.70 +
                        (0.30 *
                         candidate.Magnitude /
                         maximumMagnitude),
                        0.0,
                        1.0),
                Volume = volume
            };
        }

        private double RefinePeakBin(
            int peakBin)
        {
            double previous =
                GetMagnitude(
                    peakBin - 1);

            double current =
                GetMagnitude(
                    peakBin);

            double next =
                GetMagnitude(
                    peakBin + 1);

            double denominator =
                previous -
                (2.0 * current) +
                next;

            if (Math.Abs(denominator) < 1e-12)
            {
                return peakBin;
            }

            double offset =
                0.5 *
                (previous - next) /
                denominator;

            return peakBin +
                   Math.Clamp(
                       offset,
                       -1.0,
                       1.0);
        }

        private double GetMagnitude(
            int bin)
        {
            double real =
                _fftBuffer[bin].X;

            double imaginary =
                _fftBuffer[bin].Y;

            return Math.Sqrt(
                (real * real) +
                (imaginary * imaginary));
        }

        private static int FrequencyToBin(
            double frequency)
        {
            return (int)Math.Round(
                frequency *
                FftSize /
                SampleRate);
        }

        private static double CalculateVolume(
            ReadOnlySpan<float> samples)
        {
            double sumOfSquares = 0.0;

            for (int sampleIndex = 0;
                 sampleIndex < samples.Length;
                 sampleIndex++)
            {
                double sample =
                    samples[sampleIndex];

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

        private void EmitNoPitchFrame()
        {
            DetectionAvailable?.Invoke(
                this,
                new DetectionFrame
                {
                    Timestamp = DateTime.UtcNow
                });
        }

        private void AudioInputService_SamplesAvailable(
            object? sender,
            float[] samples)
        {
            ProcessSamples(
                samples);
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

        private sealed record PitchCandidate(
            int MidiNote,
            double Frequency,
            double Magnitude);
    }
}
