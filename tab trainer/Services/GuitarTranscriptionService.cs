using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Produces a local, confidence-rated six-string guitar draft from decoded
    /// audio. The detector is intentionally conservative: it follows dominant
    /// pitched energy and marks the result as a draft instead of claiming stem
    /// separation or studio-quality automatic transcription.
    /// </summary>
    public sealed class GuitarTranscriptionService
    {
        private const int FrameSize = 12288;
        private const int FftSize = 32768;
        private const int FftExponent = 15;
        private const int HopSize = 1024;
        private const int MinimumMidiNote = 40;
        private const int MaximumMidiNote = 88;
        private const int MaximumNotesPerFrame = 6;
        private const int MaximumFret = 24;
        private const double MinimumAcceptedNoteConfidence = 0.64;
        private const double MinimumPickAttackStrength = 0.50;

        private static readonly int[] StandardTuning =
        {
            64,
            59,
            55,
            50,
            45,
            40
        };

        public Task<GuitarTabDraft> TranscribeAsync(
            string filePath,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException(
                    "An audio file path is required.",
                    nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    "The audio file could not be found.",
                    filePath);
            }

            return Task.Run(
                () => Transcribe(
                    filePath,
                    progress,
                    cancellationToken),
                cancellationToken);
        }

        private static GuitarTabDraft Transcribe(
            string filePath,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            progress?.Report(0.0);

            DecodedAudio audio = DecodeMono(
                filePath,
                progress,
                cancellationToken);

            if (audio.Samples.Length < 256)
            {
                throw new InvalidDataException(
                    "The selected recording is too short to transcribe.");
            }

            double globalRms = CalculateRms(audio.Samples);

            if (globalRms < 0.0005)
            {
                throw new InvalidDataException(
                    "The recording is effectively silent. Increase the input level or choose another file.");
            }

            double[] window = CreateWindow();
            Complex[] fftBuffer = new Complex[FftSize];
            double[] magnitudes = new double[FftSize / 2];
            double[] previousMagnitudes = new double[FftSize / 2];
            List<double> onsetStrengths = new();
            List<double> pickAttackStrengths = new();
            List<RawNote> completedNotes = new();
            Dictionary<int, ActiveNote> activeNotes = new();

            int frameCount = Math.Max(
                1,
                1 + Math.Max(0, audio.Samples.Length - FrameSize) /
                    HopSize);

            double previousRms = 0.0;
            int lastStrongAttackFrame = int.MinValue / 2;
            double hopSeconds =
                (double)HopSize / audio.SampleRate;

            for (int frameIndex = 0;
                 frameIndex < frameCount;
                 frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int sampleOffset = frameIndex * HopSize;
                double frameRms = PrepareSpectrum(
                    audio.Samples,
                    sampleOffset,
                    window,
                    fftBuffer,
                    magnitudes);

                double onsetStrength = CalculateOnsetStrength(
                    magnitudes,
                    previousMagnitudes);

                double pickAttackStrength =
                    CalculatePickAttackStrength(
                        magnitudes,
                        previousMagnitudes,
                        audio.SampleRate);

                onsetStrengths.Add(onsetStrength);
                pickAttackStrengths.Add(pickAttackStrength);

                double recentOnsetMedian = GetRecentMedian(
                    onsetStrengths,
                    count: 24,
                    excludeLast: true);

                bool hasRmsAttack =
                    previousRms > 0.0 &&
                    frameRms >= previousRms * 1.3 &&
                    frameRms - previousRms >= globalRms * 0.08;

                bool hasSpectralAttack =
                    previousRms > 0.0 &&
                    onsetStrength >= Math.Max(
                        0.035,
                        recentOnsetMedian * 2.4) &&
                    frameRms >= previousRms * 1.08 &&
                    frameRms - previousRms >= globalRms * 0.02;

                bool isAttack =
                    frameIndex == 0 ||
                    hasRmsAttack ||
                    hasSpectralAttack;

                if (isAttack)
                {
                    lastStrongAttackFrame = frameIndex;
                }

                bool hasRecentStrongAttack =
                    frameIndex - lastStrongAttackFrame <= 6;

                double recentPickAttackStrength =
                    GetRecentMaximum(
                        pickAttackStrengths,
                        count: 6);

                double frameTimeSeconds =
                    frameIndex == 0
                        ? 0.0
                        : (sampleOffset + FrameSize * 0.5) /
                          audio.SampleRate;

                IReadOnlyList<FramePitch> framePitches =
                    frameRms >= Math.Max(0.0015, globalRms * 0.16)
                        ? DetectFramePitches(
                            magnitudes,
                            audio.SampleRate)
                        : Array.Empty<FramePitch>();

                UpdateActiveNotes(
                    activeNotes,
                    completedNotes,
                    framePitches,
                    frameTimeSeconds,
                    hopSeconds,
                    isAttack,
                    hasRecentStrongAttack,
                    onsetStrength,
                    recentPickAttackStrength);

                Array.Copy(
                    magnitudes,
                    previousMagnitudes,
                    magnitudes.Length);

                previousRms = frameRms;

                if (frameIndex % 16 == 0)
                {
                    progress?.Report(
                        0.15 +
                        0.72 * frameIndex /
                        Math.Max(1.0, frameCount));
                }
            }

            foreach (ActiveNote activeNote in activeNotes.Values)
            {
                FinishActiveNote(
                    activeNote,
                    completedNotes,
                    hopSeconds);
            }

            int tempo = EstimateTempo(
                onsetStrengths,
                hopSeconds);

            GuitarTabDraft draft = BuildDraft(
                filePath,
                audio.DurationSeconds,
                tempo,
                completedNotes,
                cancellationToken);

            if (draft.Notes.Count == 0)
            {
                throw new InvalidDataException(
                    "No stable guitar notes were found. Try a cleaner guitar recording or raise the source level.");
            }

            progress?.Report(1.0);
            return draft;
        }

        private static DecodedAudio DecodeMono(
            string filePath,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            using AudioFileReader reader = new(filePath);

            ISampleProvider sampleProvider =
                reader.WaveFormat.SampleRate == 44100
                    ? reader
                    : new WdlResamplingSampleProvider(
                        reader,
                        44100);

            int channelCount = sampleProvider.WaveFormat.Channels;
            int sampleRate = sampleProvider.WaveFormat.SampleRate;

            if (channelCount <= 0 || sampleRate <= 0)
            {
                throw new InvalidDataException(
                    "The decoded audio stream is invalid.");
            }

            List<float> monoSamples = new(
                (int)Math.Min(
                    int.MaxValue,
                    Math.Max(4096.0, reader.TotalTime.TotalSeconds * sampleRate)));

            int readBufferSize =
                Math.Max(
                    channelCount,
                    32768 / channelCount * channelCount);

            float[] readBuffer = new float[readBufferSize];
            int samplesRead;

            while ((samplesRead = sampleProvider.Read(
                       readBuffer,
                       0,
                       readBuffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int completeFrameSampleCount =
                    samplesRead - samplesRead % channelCount;

                for (int sampleIndex = 0;
                     sampleIndex < completeFrameSampleCount;
                     sampleIndex += channelCount)
                {
                    double channelSum = 0.0;

                    for (int channelIndex = 0;
                         channelIndex < channelCount;
                         channelIndex++)
                    {
                        channelSum +=
                            readBuffer[sampleIndex + channelIndex];
                    }

                    monoSamples.Add(
                        (float)(channelSum / channelCount));
                }

                if (reader.Length > 0)
                {
                    progress?.Report(
                        0.15 * Math.Clamp(
                            (double)reader.Position / reader.Length,
                            0.0,
                            1.0));
                }
            }

            return new DecodedAudio(
                monoSamples.ToArray(),
                sampleRate,
                reader.TotalTime.TotalSeconds);
        }

        private static double[] CreateWindow()
        {
            double[] window = new double[FrameSize];

            for (int index = 0; index < window.Length; index++)
            {
                window[index] =
                    FastFourierTransform.HannWindow(
                        index,
                        FrameSize);
            }

            return window;
        }

        private static double PrepareSpectrum(
            float[] samples,
            int sampleOffset,
            double[] window,
            Complex[] fftBuffer,
            double[] magnitudes)
        {
            double sumOfSquares = 0.0;

            for (int index = 0; index < FftSize; index++)
            {
                double sample = 0.0;

                if (index < FrameSize &&
                    sampleOffset + index < samples.Length)
                {
                    sample = samples[sampleOffset + index];
                    sumOfSquares += sample * sample;
                    sample *= window[index];
                }

                fftBuffer[index].X = (float)sample;
                fftBuffer[index].Y = 0.0f;
            }

            FastFourierTransform.FFT(
                true,
                FftExponent,
                fftBuffer);

            for (int bin = 0; bin < magnitudes.Length; bin++)
            {
                double real = fftBuffer[bin].X;
                double imaginary = fftBuffer[bin].Y;

                magnitudes[bin] =
                    Math.Sqrt(real * real + imaginary * imaginary);
            }

            return Math.Sqrt(sumOfSquares / FrameSize);
        }

        private static double CalculateOnsetStrength(
            double[] magnitudes,
            double[] previousMagnitudes)
        {
            double positiveChange = 0.0;
            double totalMagnitude = 0.0;

            for (int bin = 2; bin < magnitudes.Length; bin++)
            {
                double change =
                    magnitudes[bin] - previousMagnitudes[bin];

                if (change > 0.0)
                {
                    positiveChange += change;
                }

                totalMagnitude += magnitudes[bin];
            }

            return totalMagnitude > 0.0
                ? positiveChange / totalMagnitude
                : 0.0;
        }

        private static double GetRecentMedian(
            IReadOnlyList<double> values,
            int count,
            bool excludeLast)
        {
            int availableCount = values.Count - (excludeLast ? 1 : 0);

            if (availableCount <= 0)
            {
                return 0.0;
            }

            int firstIndex = Math.Max(
                0,
                availableCount - count);

            double[] recent = values
                .Skip(firstIndex)
                .Take(availableCount - firstIndex)
                .OrderBy(value => value)
                .ToArray();

            return recent[recent.Length / 2];
        }

        private static double GetRecentMaximum(
            IReadOnlyList<double> values,
            int count)
        {
            if (values.Count == 0)
            {
                return 0.0;
            }

            int firstIndex = Math.Max(0, values.Count - count);
            double maximum = 0.0;

            for (int index = firstIndex; index < values.Count; index++)
            {
                maximum = Math.Max(maximum, values[index]);
            }

            return maximum;
        }

        private static double CalculatePickAttackStrength(
            IReadOnlyList<double> magnitudes,
            IReadOnlyList<double> previousMagnitudes,
            int sampleRate)
        {
            int firstBin = Math.Clamp(
                (int)Math.Round(2200.0 * FftSize / sampleRate),
                1,
                magnitudes.Count - 1);

            int lastBin = Math.Clamp(
                (int)Math.Round(9000.0 * FftSize / sampleRate),
                firstBin,
                magnitudes.Count - 1);

            double positiveChange = 0.0;
            double currentEnergy = 0.0;

            for (int bin = firstBin; bin <= lastBin; bin++)
            {
                double magnitude = magnitudes[bin];
                double change =
                    magnitude - previousMagnitudes[bin];

                if (change > 0.0)
                {
                    positiveChange += change;
                }

                currentEnergy += magnitude;
            }

            return currentEnergy > 0.0
                ? positiveChange / currentEnergy
                : 0.0;
        }

        private static IReadOnlyList<FramePitch> DetectFramePitches(
            double[] magnitudes,
            int sampleRate)
        {
            List<FramePitch> candidates = new();

            for (int midiNote = MinimumMidiNote;
                 midiNote <= MaximumMidiNote;
                 midiNote++)
            {
                double frequency =
                    440.0 * Math.Pow(
                        2.0,
                        (midiNote - 69) / 12.0);

                double fundamentalMagnitude = GetPeakMagnitude(
                    magnitudes,
                    sampleRate,
                    frequency,
                    out double detectedFrequency);

                double score = GetPitchSalience(
                    magnitudes,
                    sampleRate,
                    frequency,
                    fundamentalMagnitude);

                candidates.Add(
                    new FramePitch(
                        midiNote,
                        score,
                        0.0,
                        fundamentalMagnitude,
                        1200.0 * Math.Log2(
                            detectedFrequency / frequency)));
            }

            double maximumScore =
                candidates.Max(candidate => candidate.Score);

            if (maximumScore <= 0.00001)
            {
                return Array.Empty<FramePitch>();
            }

            double medianScore = candidates
                .Select(candidate => candidate.Score)
                .OrderBy(score => score)
                .ElementAt(candidates.Count / 2);

            double maximumFundamentalMagnitude = candidates.Max(
                candidate => candidate.FundamentalMagnitude);

            double medianFundamentalMagnitude = candidates
                .Select(candidate => candidate.FundamentalMagnitude)
                .OrderBy(magnitude => magnitude)
                .ElementAt(candidates.Count / 2);

            List<FramePitch> localPeaks = new();

            for (int candidateIndex = 0;
                 candidateIndex < candidates.Count;
                 candidateIndex++)
            {
                FramePitch candidate = candidates[candidateIndex];
                double previousScore = candidateIndex > 0
                    ? candidates[candidateIndex - 1].Score
                    : 0.0;

                double nextScore = candidateIndex + 1 < candidates.Count
                    ? candidates[candidateIndex + 1].Score
                    : 0.0;

                if (candidate.Score < maximumScore * 0.07 ||
                    candidate.Score < medianScore * 4.0 ||
                    candidate.FundamentalMagnitude <
                        maximumFundamentalMagnitude * 0.03 ||
                    candidate.FundamentalMagnitude <
                        medianFundamentalMagnitude * 2.0 ||
                    candidate.Score < previousScore ||
                    candidate.Score < nextScore)
                {
                    continue;
                }

                bool isWeakHarmonic = localPeaks.Any(
                    lowerPitch =>
                    {
                        int interval =
                            candidate.MidiNote -
                            lowerPitch.MidiNote;

                        bool isHarmonicInterval =
                            interval == 12 ||
                            interval == 19 ||
                            interval == 24 ||
                            interval == 28 ||
                            interval == 31;

                        double suppressionRatio =
                            interval == 12
                                ? 0.78
                                : 0.92;

                        return isHarmonicInterval &&
                            candidate.Score <
                                lowerPitch.Score * suppressionRatio;
                    });

                if (isWeakHarmonic)
                {
                    continue;
                }

                double confidence = Math.Clamp(
                    0.35 +
                    0.6 * candidate.Score / maximumScore,
                    0.0,
                    0.98);

                localPeaks.Add(
                    candidate with
                    {
                        Confidence = confidence
                    });
            }

            return localPeaks
                .OrderByDescending(candidate => candidate.Score)
                .Take(MaximumNotesPerFrame)
                .OrderBy(candidate => candidate.MidiNote)
                .ToArray();
        }

        private static double GetPeakMagnitude(
            IReadOnlyList<double> magnitudes,
            int sampleRate,
            double targetFrequency)
        {
            return GetPeakMagnitude(
                magnitudes,
                sampleRate,
                targetFrequency,
                out _);
        }

        private static double GetPeakMagnitude(
            IReadOnlyList<double> magnitudes,
            int sampleRate,
            double targetFrequency,
            out double detectedFrequency)
        {
            double lowerFrequency =
                targetFrequency *
                Math.Pow(2.0, -45.0 / 1200.0);

            double upperFrequency =
                targetFrequency *
                Math.Pow(2.0, 45.0 / 1200.0);

            int firstBin = Math.Max(
                1,
                (int)Math.Ceiling(
                    lowerFrequency * FftSize / sampleRate));

            int lastBin = Math.Min(
                magnitudes.Count - 1,
                (int)Math.Floor(
                    upperFrequency * FftSize / sampleRate));

            if (firstBin > lastBin)
            {
                int targetBin = Math.Clamp(
                    (int)Math.Round(
                        targetFrequency * FftSize / sampleRate),
                    1,
                    magnitudes.Count - 1);

                firstBin = targetBin;
                lastBin = targetBin;
            }

            double peakMagnitude = 0.0;
            int peakBin = firstBin;

            for (int bin = firstBin; bin <= lastBin; bin++)
            {
                if (magnitudes[bin] <= peakMagnitude)
                {
                    continue;
                }

                peakMagnitude = magnitudes[bin];
                peakBin = bin;
            }

            double refinedBin = peakBin;

            if (peakBin > 0 && peakBin + 1 < magnitudes.Count)
            {
                double left = magnitudes[peakBin - 1];
                double center = magnitudes[peakBin];
                double right = magnitudes[peakBin + 1];
                double denominator =
                    left - 2.0 * center + right;

                if (Math.Abs(denominator) > 0.000000001)
                {
                    refinedBin += Math.Clamp(
                        0.5 * (left - right) / denominator,
                        -0.5,
                        0.5);
                }
            }

            detectedFrequency =
                refinedBin * sampleRate / FftSize;

            return peakMagnitude;
        }

        private static double GetPitchSalience(
            IReadOnlyList<double> magnitudes,
            int sampleRate,
            double fundamentalFrequency,
            double fundamentalMagnitude)
        {
            // A plucked electric-guitar fundamental can be much quieter than
            // its overtones. Scoring only the loudest bin made those overtones
            // appear as extra notes, so decoded chords were rendered as a
            // dissonant pile. Accumulating the harmonic series gives the
            // actual played fundamental the strongest combined evidence.
            double score = fundamentalMagnitude;

            for (int harmonic = 2; harmonic <= 6; harmonic++)
            {
                double harmonicFrequency =
                    fundamentalFrequency * harmonic;

                if (harmonicFrequency >= sampleRate * 0.48)
                {
                    break;
                }

                score += GetPeakMagnitude(
                    magnitudes,
                    sampleRate,
                    harmonicFrequency) /
                    Math.Sqrt(harmonic);
            }

            return score;
        }

        private static void UpdateActiveNotes(
            Dictionary<int, ActiveNote> activeNotes,
            List<RawNote> completedNotes,
            IReadOnlyList<FramePitch> framePitches,
            double frameTimeSeconds,
            double hopSeconds,
            bool isAttack,
            bool hasRecentStrongAttack,
            double onsetStrength,
            double pickAttackStrength)
        {
            HashSet<int> presentMidiNotes = framePitches
                .Select(pitch => pitch.MidiNote)
                .ToHashSet();

            foreach (int midiNote in activeNotes.Keys.ToArray())
            {
                ActiveNote activeNote = activeNotes[midiNote];

                if (presentMidiNotes.Contains(midiNote))
                {
                    FramePitch pitch = framePitches.First(
                        candidate => candidate.MidiNote == midiNote);

                    bool isPitchReattack =
                        isAttack &&
                        frameTimeSeconds - activeNote.StartTimeSeconds >=
                            hopSeconds * 3.0 &&
                        pitch.Score >= activeNote.LastScore * 1.28;

                    if (isPitchReattack)
                    {
                        FinishActiveNote(
                            activeNote,
                            completedNotes,
                            hopSeconds);

                        activeNotes.Remove(midiNote);
                        continue;
                    }

                    activeNote.LastSeenTimeSeconds = frameTimeSeconds;
                    activeNote.MissingFrameCount = 0;
                    activeNote.ConfidenceSum += pitch.Confidence;
                    activeNote.ObservedFrameCount++;
                    activeNote.LastScore = pitch.Score;
                    activeNote.MaximumPitchOffsetCents = Math.Max(
                        activeNote.MaximumPitchOffsetCents,
                        pitch.PitchOffsetCents);

                    activeNote.MinimumPitchOffsetCents = Math.Min(
                        activeNote.MinimumPitchOffsetCents,
                        pitch.PitchOffsetCents);
                    continue;
                }

                activeNote.MissingFrameCount++;

                if (activeNote.MissingFrameCount <= 3)
                {
                    continue;
                }

                FinishActiveNote(
                    activeNote,
                    completedNotes,
                    hopSeconds);

                activeNotes.Remove(midiNote);
            }

            foreach (FramePitch pitch in framePitches)
            {
                if (activeNotes.ContainsKey(pitch.MidiNote))
                {
                    continue;
                }

                activeNotes[pitch.MidiNote] =
                    new ActiveNote
                    {
                        MidiNote = pitch.MidiNote,
                        StartTimeSeconds = frameTimeSeconds,
                        LastSeenTimeSeconds = frameTimeSeconds,
                        ConfidenceSum = pitch.Confidence,
                        ObservedFrameCount = 1,
                        StartsWithStrongAttack = hasRecentStrongAttack,
                        OnsetStrength = onsetStrength,
                        PickAttackStrength = pickAttackStrength,
                        LastScore = pitch.Score,
                        MaximumPitchOffsetCents = pitch.PitchOffsetCents,
                        MinimumPitchOffsetCents = pitch.PitchOffsetCents
                    };
            }
        }

        private static void FinishActiveNote(
            ActiveNote activeNote,
            List<RawNote> completedNotes,
            double hopSeconds)
        {
            double duration =
                activeNote.LastSeenTimeSeconds -
                activeNote.StartTimeSeconds +
                hopSeconds;

            if (duration < 0.075 ||
                activeNote.ObservedFrameCount < 2)
            {
                return;
            }

            completedNotes.Add(
                new RawNote(
                    activeNote.MidiNote,
                    activeNote.StartTimeSeconds,
                    duration,
                    activeNote.ConfidenceSum /
                    activeNote.ObservedFrameCount,
                    activeNote.StartsWithStrongAttack,
                    activeNote.OnsetStrength,
                    activeNote.PickAttackStrength,
                    activeNote.MaximumPitchOffsetCents,
                    activeNote.MinimumPitchOffsetCents));
        }

        private static int EstimateTempo(
            IReadOnlyList<double> onsetStrengths,
            double hopSeconds)
        {
            if (onsetStrengths.Count < 24)
            {
                return 120;
            }

            double mean = onsetStrengths.Average();
            double bestScore = double.NegativeInfinity;
            int bestTempo = 120;

            for (int tempo = 70; tempo <= 170; tempo++)
            {
                int lag = (int)Math.Round(
                    60.0 / tempo / hopSeconds);

                if (lag <= 0 || lag >= onsetStrengths.Count)
                {
                    continue;
                }

                double numerator = 0.0;
                double leftEnergy = 0.0;
                double rightEnergy = 0.0;

                for (int index = lag;
                     index < onsetStrengths.Count;
                     index++)
                {
                    double left = onsetStrengths[index] - mean;
                    double right = onsetStrengths[index - lag] - mean;

                    numerator += left * right;
                    leftEnergy += left * left;
                    rightEnergy += right * right;
                }

                double denominator =
                    Math.Sqrt(leftEnergy * rightEnergy);

                if (denominator <= 0.0)
                {
                    continue;
                }

                double score = numerator / denominator;

                // Prefer the central guitar-practice range when octave-related
                // autocorrelation peaks are otherwise nearly identical.
                score -= Math.Abs(tempo - 115) * 0.0007;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestTempo = tempo;
                }
            }

            return bestScore >= 0.06
                ? bestTempo
                : 120;
        }

        private static GuitarTabDraft BuildDraft(
            string filePath,
            double durationSeconds,
            int tempo,
            IEnumerable<RawNote> rawNotes,
            CancellationToken cancellationToken)
        {
            double gridSeconds = 60.0 / tempo / 4.0;

            List<QuantizedNote> quantizedNotes = rawNotes
                .Where(note =>
                    note.MidiNote >= MinimumMidiNote &&
                    note.MidiNote <= MaximumMidiNote &&
                    note.Confidence >= MinimumAcceptedNoteConfidence)
                .Select(note =>
                {
                    double start = Math.Round(
                        note.StartTimeSeconds / gridSeconds) *
                        gridSeconds;

                    double quantizedDuration = Math.Max(
                        gridSeconds,
                        Math.Round(note.DurationSeconds / gridSeconds) *
                            gridSeconds);

                    return new QuantizedNote(
                        note.MidiNote,
                        Math.Max(0.0, start),
                        quantizedDuration,
                        note.Confidence,
                        note.StartsWithStrongAttack,
                        note.OnsetStrength,
                        note.PickAttackStrength,
                        note.MaximumPitchOffsetCents,
                        note.MinimumPitchOffsetCents);
                })
                .GroupBy(note => new
                {
                    StartSlot = (int)Math.Round(
                        note.StartTimeSeconds / gridSeconds),
                    note.MidiNote
                })
                .Select(group => group
                    .OrderByDescending(note => note.Confidence)
                    .ThenByDescending(note => note.DurationSeconds)
                    .First())
                .OrderBy(note => note.StartTimeSeconds)
                .ThenByDescending(note => note.MidiNote)
                .ToList();

            RemoveShortHarmonicBursts(
                quantizedNotes,
                gridSeconds);

            GuitarTabDraft draft = new()
            {
                Title = Path.GetFileNameWithoutExtension(filePath) +
                    " - extracted guitar",
                SourceFilePath = Path.GetFullPath(filePath),
                Tempo = tempo,
                DurationSeconds = durationSeconds
            };

            int[] previousFrets =
            {
                0,
                0,
                0,
                0,
                0,
                0
            };

            StringAssignment? previousSingleAssignment = null;
            double previousSingleEndSeconds = double.NegativeInfinity;

            foreach (IGrouping<double, QuantizedNote> chordGroup in
                     quantizedNotes.GroupBy(note => note.StartTimeSeconds))
            {
                cancellationToken.ThrowIfCancellationRequested();

                List<QuantizedNote> chordNotes = chordGroup
                    .OrderByDescending(note => note.Confidence)
                    .Take(MaximumNotesPerFrame)
                    .OrderByDescending(note => note.MidiNote)
                    .ToList();

                QuantizedNote? singleNote =
                    chordNotes.Count == 1
                        ? chordNotes[0]
                        : null;

                LegatoPreference? legatoPreference =
                    singleNote is not null &&
                    !HasPickedAttack(singleNote) &&
                    previousSingleAssignment is not null &&
                    singleNote.StartTimeSeconds -
                        previousSingleEndSeconds <=
                        Math.Max(0.35, gridSeconds * 2.5)
                        ? new LegatoPreference(
                            previousSingleAssignment.StringNumber,
                            previousSingleAssignment.Fret)
                        : null;

                IReadOnlyList<StringAssignment> assignments =
                    AssignStrings(
                        chordNotes,
                        previousFrets,
                        legatoPreference);

                foreach (StringAssignment assignment in assignments)
                {
                    previousFrets[assignment.StringNumber - 1] =
                        assignment.Fret;

                    draft.Notes.Add(
                        new GuitarTabNoteDraft
                        {
                            StartTimeSeconds =
                                assignment.Note.StartTimeSeconds,
                            DurationSeconds =
                                assignment.Note.DurationSeconds,
                            StringNumber = assignment.StringNumber,
                            Fret = assignment.Fret,
                            Confidence = assignment.Note.Confidence,
                            StartsWithStrongAttack =
                                assignment.Note.StartsWithStrongAttack,
                            OnsetStrength =
                                assignment.Note.OnsetStrength,
                            PickAttackStrength =
                                assignment.Note.PickAttackStrength,
                            MaximumPitchOffsetCents =
                                assignment.Note.MaximumPitchOffsetCents,
                            MinimumPitchOffsetCents =
                                assignment.Note.MinimumPitchOffsetCents
                        });
                }

                if (assignments.Count == 1)
                {
                    previousSingleAssignment = assignments[0];
                    previousSingleEndSeconds =
                        assignments[0].Note.StartTimeSeconds +
                        assignments[0].Note.DurationSeconds;
                }
                else
                {
                    previousSingleAssignment = null;
                    previousSingleEndSeconds = double.NegativeInfinity;
                }
            }

            AlignLateChordTones(draft.Notes, gridSeconds);
            MergeUnpickedContinuations(draft.Notes, gridSeconds);
            ShortenOverlappingStringNotes(draft.Notes, gridSeconds);
            InferTechniques(draft.Notes, gridSeconds);

            draft.AverageConfidence =
                draft.Notes.Count > 0
                    ? draft.Notes.Average(note => note.Confidence)
                    : 0.0;

            return draft;
        }

        private static void RemoveShortHarmonicBursts(
            ICollection<QuantizedNote> notes,
            double gridSeconds)
        {
            List<QuantizedNote> snapshot = notes.ToList();

            foreach (QuantizedNote candidate in snapshot)
            {
                if (candidate.DurationSeconds > gridSeconds * 2.25)
                {
                    continue;
                }

                bool hasSustainedLowerFundamental = snapshot.Any(
                    lower =>
                    {
                        int interval =
                            candidate.MidiNote - lower.MidiNote;

                        return lower.StartTimeSeconds ==
                                   candidate.StartTimeSeconds &&
                            lower.DurationSeconds >=
                                candidate.DurationSeconds * 2.0 &&
                            (interval == 12 ||
                             interval == 19 ||
                             interval == 24 ||
                             interval == 28 ||
                             interval == 31);
                    });

                if (hasSustainedLowerFundamental)
                {
                    notes.Remove(candidate);
                }
            }
        }

        private static IReadOnlyList<StringAssignment> AssignStrings(
            IReadOnlyList<QuantizedNote> notes,
            IReadOnlyList<int> previousFrets,
            LegatoPreference? legatoPreference)
        {
            List<QuantizedNote> confidenceOrder = notes
                .OrderByDescending(note => note.Confidence)
                .ToList();

            for (int retainedNoteCount = confidenceOrder.Count;
                 retainedNoteCount >= 1;
                 retainedNoteCount--)
            {
                List<QuantizedNote> workingNotes = confidenceOrder
                    .Take(retainedNoteCount)
                    .OrderByDescending(note => note.MidiNote)
                    .ToList();

                List<StringAssignment> current = new();
                List<StringAssignment>? best = null;
                double bestCost = double.PositiveInfinity;

                SearchAssignments(
                    noteIndex: 0,
                    usedStrings: new HashSet<int>(),
                    cost: 0.0);

                if (best is not null)
                {
                    return best;
                }

                void SearchAssignments(
                    int noteIndex,
                    HashSet<int> usedStrings,
                    double cost)
                {
                    if (cost >= bestCost)
                    {
                        return;
                    }

                    if (noteIndex >= workingNotes.Count)
                    {
                        bestCost = cost;
                        best = current.ToList();
                        return;
                    }

                    QuantizedNote note = workingNotes[noteIndex];

                    for (int stringNumber = 1;
                         stringNumber <= StandardTuning.Length;
                         stringNumber++)
                    {
                        if (usedStrings.Contains(stringNumber))
                        {
                            continue;
                        }

                        int fret =
                            note.MidiNote -
                            StandardTuning[stringNumber - 1];

                        if (fret < 0 || fret > MaximumFret)
                        {
                            continue;
                        }

                        double assignmentCost =
                            Math.Abs(
                                fret -
                                previousFrets[stringNumber - 1]) * 0.18 +
                            fret * 0.025 +
                            (stringNumber - 1) * 0.002;

                        if (legatoPreference is not null)
                        {
                            if (stringNumber ==
                                    legatoPreference.StringNumber &&
                                Math.Abs(
                                    fret -
                                    legatoPreference.Fret) <= 7)
                            {
                                assignmentCost *= 0.15;
                            }
                            else
                            {
                                assignmentCost += 0.65;
                            }
                        }

                        usedStrings.Add(stringNumber);
                        current.Add(
                            new StringAssignment(
                                note,
                                stringNumber,
                                fret));

                        SearchAssignments(
                            noteIndex + 1,
                            usedStrings,
                            cost + assignmentCost);

                        current.RemoveAt(current.Count - 1);
                        usedStrings.Remove(stringNumber);
                    }
                }
            }

            return Array.Empty<StringAssignment>();
        }

        private static void ShortenOverlappingStringNotes(
            IEnumerable<GuitarTabNoteDraft> notes,
            double minimumDurationSeconds)
        {
            foreach (IGrouping<int, GuitarTabNoteDraft> stringGroup in
                     notes.GroupBy(note => note.StringNumber))
            {
                List<GuitarTabNoteDraft> ordered = stringGroup
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToList();

                for (int index = 0; index < ordered.Count - 1; index++)
                {
                    GuitarTabNoteDraft current = ordered[index];
                    GuitarTabNoteDraft next = ordered[index + 1];

                    if (current.StartTimeSeconds +
                        current.DurationSeconds <=
                        next.StartTimeSeconds)
                    {
                        continue;
                    }

                    current.DurationSeconds = Math.Max(
                        minimumDurationSeconds,
                        next.StartTimeSeconds -
                        current.StartTimeSeconds);
                }
            }
        }

        private static void AlignLateChordTones(
            ICollection<GuitarTabNoteDraft> notes,
            double gridSeconds)
        {
            List<GuitarTabNoteDraft> snapshot = notes
                .OrderBy(note => note.StartTimeSeconds)
                .ToList();

            List<IGrouping<double, GuitarTabNoteDraft>> chordOnsets = snapshot
                .GroupBy(note => note.StartTimeSeconds)
                .Where(group => group.Count() >= 2)
                .ToList();

            foreach (GuitarTabNoteDraft note in snapshot)
            {
                if (HasPickedAttack(note))
                {
                    continue;
                }

                IGrouping<double, GuitarTabNoteDraft>? matchingChord =
                    chordOnsets
                        .Where(group =>
                            group.Key < note.StartTimeSeconds &&
                            note.StartTimeSeconds - group.Key <= 0.75 &&
                            group.Any(chordNote =>
                                chordNote.StartTimeSeconds +
                                    chordNote.DurationSeconds >=
                                note.StartTimeSeconds - gridSeconds))
                        .OrderByDescending(group => group.Key)
                        .FirstOrDefault(group =>
                            group.Any(chordNote =>
                            {
                                int interval =
                                    note.MidiNote - chordNote.MidiNote;

                                return interval == 12 || interval == 24;
                            }));

                if (matchingChord is null)
                {
                    continue;
                }

                double originalEnd =
                    note.StartTimeSeconds + note.DurationSeconds;

                note.StartTimeSeconds = matchingChord.Key;
                note.DurationSeconds = Math.Max(
                    gridSeconds,
                    originalEnd - matchingChord.Key);
            }
        }

        private static void MergeUnpickedContinuations(
            ICollection<GuitarTabNoteDraft> notes,
            double gridSeconds)
        {
            foreach (IGrouping<int, GuitarTabNoteDraft> stringGroup in
                     notes.GroupBy(note => note.StringNumber).ToArray())
            {
                List<GuitarTabNoteDraft> ordered = stringGroup
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToList();

                for (int index = 0; index < ordered.Count - 1; index++)
                {
                    GuitarTabNoteDraft current = ordered[index];
                    GuitarTabNoteDraft next = ordered[index + 1];
                    double gap =
                        next.StartTimeSeconds -
                        (current.StartTimeSeconds +
                         current.DurationSeconds);

                    if (current.Fret != next.Fret ||
                        HasPickedAttack(next) ||
                        gap > Math.Max(0.12, gridSeconds * 1.25))
                    {
                        continue;
                    }

                    double mergedEnd = Math.Max(
                        current.StartTimeSeconds +
                            current.DurationSeconds,
                        next.StartTimeSeconds +
                            next.DurationSeconds);

                    current.DurationSeconds =
                        mergedEnd - current.StartTimeSeconds;

                    current.Confidence = Math.Max(
                        current.Confidence,
                        next.Confidence);

                    current.MaximumPitchOffsetCents = Math.Max(
                        current.MaximumPitchOffsetCents,
                        next.MaximumPitchOffsetCents);

                    current.MinimumPitchOffsetCents = Math.Min(
                        current.MinimumPitchOffsetCents,
                        next.MinimumPitchOffsetCents);

                    notes.Remove(next);
                    ordered.RemoveAt(index + 1);
                    index--;
                }
            }
        }

        private static void InferTechniques(
            ICollection<GuitarTabNoteDraft> notes,
            double gridSeconds)
        {
            List<GuitarTabNoteDraft> allNotes = notes
                .OrderBy(note => note.StartTimeSeconds)
                .ThenBy(note => note.StringNumber)
                .ToList();

            Dictionary<double, int> onsetSizes = allNotes
                .GroupBy(note => note.StartTimeSeconds)
                .ToDictionary(group => group.Key, group => group.Count());

            double maximumEndGap = Math.Max(
                0.12,
                gridSeconds * 1.25);

            double maximumStartGap = Math.Max(
                0.60,
                gridSeconds * 4.0);

            foreach (IGrouping<int, GuitarTabNoteDraft> stringGroup in
                     allNotes.GroupBy(note => note.StringNumber))
            {
                List<GuitarTabNoteDraft> ordered = stringGroup
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToList();

                for (int index = 0; index < ordered.Count - 1; index++)
                {
                    GuitarTabNoteDraft current = ordered[index];
                    GuitarTabNoteDraft next = ordered[index + 1];

                    int fretChange = next.Fret - current.Fret;
                    double endGap =
                        next.StartTimeSeconds -
                        (current.StartTimeSeconds +
                         current.DurationSeconds);

                    double startGap =
                        next.StartTimeSeconds -
                        current.StartTimeSeconds;

                    if (HasPickedAttack(next) ||
                        fretChange == 0 ||
                        Math.Abs(fretChange) > 7 ||
                        endGap > maximumEndGap ||
                        startGap > maximumStartGap ||
                        onsetSizes[current.StartTimeSeconds] > 1 ||
                        onsetSizes[next.StartTimeSeconds] > 1)
                    {
                        continue;
                    }

                    bool isUpwardBend =
                        fretChange > 0 &&
                        fretChange <= 4 &&
                        current.MaximumPitchOffsetCents >= 25.0;

                    if (isUpwardBend)
                    {
                        current.IsBend = true;
                        current.BendSemitones = fretChange;
                        next.IsLegatoDestination = true;
                        continue;
                    }

                    if (fretChange > 0)
                    {
                        current.IsHammerOn = true;
                    }
                    else
                    {
                        current.IsPullOff = true;
                    }

                    next.IsLegatoDestination = true;
                }
            }

            CollapseBendChains(notes, gridSeconds);
        }

        private static void CollapseBendChains(
            ICollection<GuitarTabNoteDraft> notes,
            double gridSeconds)
        {
            foreach (IGrouping<int, GuitarTabNoteDraft> stringGroup in
                     notes.GroupBy(note => note.StringNumber).ToArray())
            {
                List<GuitarTabNoteDraft> ordered = stringGroup
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToList();

                for (int index = 0; index < ordered.Count - 1; index++)
                {
                    GuitarTabNoteDraft origin = ordered[index];
                    GuitarTabNoteDraft intermediate = ordered[index + 1];

                    double gap =
                        intermediate.StartTimeSeconds -
                        (origin.StartTimeSeconds +
                         origin.DurationSeconds);

                    if (!origin.IsBend ||
                        !intermediate.IsBend ||
                        !intermediate.IsLegatoDestination ||
                        gap > Math.Max(0.12, gridSeconds * 1.25))
                    {
                        continue;
                    }

                    origin.BendSemitones = Math.Clamp(
                        origin.BendSemitones +
                            intermediate.BendSemitones,
                        0.0,
                        4.0);

                    origin.DurationSeconds = Math.Max(
                        origin.DurationSeconds,
                        intermediate.StartTimeSeconds +
                            intermediate.DurationSeconds -
                            origin.StartTimeSeconds);

                    notes.Remove(intermediate);
                    ordered.RemoveAt(index + 1);
                    index--;
                }
            }
        }

        private static bool HasPickedAttack(
            QuantizedNote note)
        {
            return note.StartsWithStrongAttack ||
                note.PickAttackStrength >= MinimumPickAttackStrength;
        }

        private static bool HasPickedAttack(
            GuitarTabNoteDraft note)
        {
            return note.StartsWithStrongAttack ||
                note.PickAttackStrength >= MinimumPickAttackStrength;
        }

        private static double CalculateRms(
            IReadOnlyList<float> samples)
        {
            double sumOfSquares = 0.0;

            for (int index = 0; index < samples.Count; index++)
            {
                double sample = samples[index];
                sumOfSquares += sample * sample;
            }

            return Math.Sqrt(
                sumOfSquares /
                Math.Max(1, samples.Count));
        }

        private sealed record DecodedAudio(
            float[] Samples,
            int SampleRate,
            double DurationSeconds);

        private sealed record FramePitch(
            int MidiNote,
            double Score,
            double Confidence,
            double FundamentalMagnitude,
            double PitchOffsetCents);

        private sealed record RawNote(
            int MidiNote,
            double StartTimeSeconds,
            double DurationSeconds,
            double Confidence,
            bool StartsWithStrongAttack,
            double OnsetStrength,
            double PickAttackStrength,
            double MaximumPitchOffsetCents,
            double MinimumPitchOffsetCents);

        private sealed record QuantizedNote(
            int MidiNote,
            double StartTimeSeconds,
            double DurationSeconds,
            double Confidence,
            bool StartsWithStrongAttack,
            double OnsetStrength,
            double PickAttackStrength,
            double MaximumPitchOffsetCents,
            double MinimumPitchOffsetCents);

        private sealed record StringAssignment(
            QuantizedNote Note,
            int StringNumber,
            int Fret);

        private sealed record LegatoPreference(
            int StringNumber,
            int Fret);

        private sealed class ActiveNote
        {
            public int MidiNote { get; init; }

            public double StartTimeSeconds { get; init; }

            public double LastSeenTimeSeconds { get; set; }

            public int MissingFrameCount { get; set; }

            public double ConfidenceSum { get; set; }

            public int ObservedFrameCount { get; set; }

            public bool StartsWithStrongAttack { get; init; }

            public double OnsetStrength { get; init; }

            public double PickAttackStrength { get; init; }

            public double LastScore { get; set; }

            public double MaximumPitchOffsetCents { get; set; }

            public double MinimumPitchOffsetCents { get; set; }
        }
    }
}
