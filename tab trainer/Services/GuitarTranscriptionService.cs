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
            return TranscribeAsync(
                filePath,
                new GuitarTranscriptionOptions(),
                progress,
                cancellationToken);
        }

        internal Task<GuitarSongTimingDiagnostic> DiagnoseTimingAsync(
            string filePath,
            CancellationToken cancellationToken)
        {
            return Task.Run(
                () =>
                {
                    DecodedAudio audio = DecodeMono(
                        filePath,
                        progress: null,
                        cancellationToken);

                    GuitarTimingAnalysis timing =
                        new GuitarOnsetTimingService().Analyze(
                            audio.Samples,
                            audio.SampleRate,
                            cancellationToken);

                    int bucketSampleCount = Math.Max(
                        1,
                        audio.SampleRate / 4);

                    List<double> bucketRms = new();
                    for (int first = 0;
                         first < audio.Samples.Length;
                         first += bucketSampleCount)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int last = Math.Min(
                            audio.Samples.Length,
                            first + bucketSampleCount);
                        double sum = 0.0;

                        for (int index = first; index < last; index++)
                        {
                            sum += audio.Samples[index] *
                                audio.Samples[index];
                        }

                        bucketRms.Add(Math.Sqrt(
                            sum / Math.Max(1, last - first)));
                    }

                    double[] sortedRms = bucketRms
                        .OrderBy(value => value)
                        .ToArray();

                    double floor = GetPercentile(sortedRms, 0.10);
                    double typicalPeak = GetPercentile(sortedRms, 0.95);
                    double activeThreshold = Math.Max(
                        0.0005,
                        floor + (typicalPeak - floor) * 0.04);

                    int firstActiveBucket = bucketRms.FindIndex(
                        value => value >= activeThreshold);
                    int lastActiveBucket = bucketRms.FindLastIndex(
                        value => value >= activeThreshold);

                    return new GuitarSongTimingDiagnostic(
                        audio.DurationSeconds,
                        audio.SampleRate,
                        CalculateRms(audio.Samples),
                        floor,
                        typicalPeak,
                        activeThreshold,
                        firstActiveBucket < 0
                            ? null
                            : firstActiveBucket * 0.25,
                        lastActiveBucket < 0
                            ? null
                            : Math.Min(
                                audio.DurationSeconds,
                                (lastActiveBucket + 1) * 0.25),
                        timing.Tempo,
                        timing.TempoConfidence,
                        timing.OnsetCount,
                        timing.FirstOnsetTimeSeconds,
                        timing.LastOnsetTimeSeconds,
                        timing.TempoMap.Select(segment =>
                            new GuitarTempoSegmentDiagnostic(
                                segment.StartTimeSeconds,
                                segment.EndTimeSeconds,
                                segment.Tempo,
                                segment.Confidence))
                            .ToArray());
                },
                cancellationToken);

            static double GetPercentile(
                IReadOnlyList<double> sortedValues,
                double percentile)
            {
                if (sortedValues.Count == 0)
                {
                    return 0.0;
                }

                int index = Math.Clamp(
                    (int)Math.Round(
                        (sortedValues.Count - 1) * percentile),
                    0,
                    sortedValues.Count - 1);

                return sortedValues[index];
            }
        }

        public async Task<GuitarTabDraft> TranscribeAsync(
            string filePath,
            GuitarTranscriptionOptions options,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            return await TranscribeAsync(
                filePath,
                options,
                progress,
                detailedProgress: null,
                cancellationToken);
        }

        public async Task<GuitarTabDraft> TranscribeAsync(
            string filePath,
            GuitarTranscriptionOptions options,
            IProgress<double>? progress,
            IProgress<GuitarTranscriptionProgress>? detailedProgress,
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

            GuitarModelTranscriptionResult? modelResult = null;
            IProgress<double>? localProgress = progress;
            IProgress<GuitarTranscriptionProgress>? localDetailedProgress =
                detailedProgress;

            if (options.AnalysisMode == GuitarAnalysisMode.HighAccuracy &&
                options.PreferModelBackedAnalysis)
            {
                modelResult = await new GuitarModelTranscriptionService()
                    .TryTranscribeAsync(
                        filePath,
                        progress,
                        cancellationToken,
                        detailedProgress);

                localProgress = progress is null
                    ? null
                    : new Progress<double>(value =>
                        progress.Report(0.72 + value * 0.27));

                localDetailedProgress = detailedProgress is null
                    ? null
                    : new Progress<GuitarTranscriptionProgress>(value =>
                        detailedProgress.Report(value with
                        {
                            Fraction = Math.Clamp(
                                0.72 + value.Fraction * 0.27,
                                0.72,
                                0.99)
                        }));
            }

            return await Task.Run(
                () => Transcribe(
                    filePath,
                    options,
                    modelResult,
                    localProgress,
                    localDetailedProgress,
                    cancellationToken),
                cancellationToken);
        }

        private static GuitarTabDraft Transcribe(
            string filePath,
            GuitarTranscriptionOptions options,
            GuitarModelTranscriptionResult? modelResult,
            IProgress<double>? progress,
            IProgress<GuitarTranscriptionProgress>? detailedProgress,
            CancellationToken cancellationToken)
        {
            progress?.Report(0.0);
            detailedProgress?.Report(new GuitarTranscriptionProgress(
                0.0,
                "Decoding source audio",
                Path.GetFileName(filePath)));

            DecodedAudio audio = DecodeMono(
                filePath,
                progress,
                cancellationToken);

            detailedProgress?.Report(new GuitarTranscriptionProgress(
                0.15,
                "Analyzing rhythm and timing",
                $"Decoded {audio.DurationSeconds:0.0} seconds of audio"));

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

            DecodedAudio timingAudio =
                modelResult?.GuitarStemWave is not null
                    ? DecodeWaveMono(
                        modelResult.GuitarStemWave,
                        cancellationToken)
                    : audio;

            GuitarTimingAnalysis timingAnalysis =
                new GuitarOnsetTimingService().Analyze(
                    timingAudio.Samples,
                    timingAudio.SampleRate,
                    cancellationToken);

            detailedProgress?.Report(new GuitarTranscriptionProgress(
                0.18,
                "Rhythm map complete",
                $"Detected {timingAnalysis.OnsetCount} onset candidates"));

            double[] window = CreateWindow();
            Complex[] fftBuffer = new Complex[FftSize];
            double[] magnitudes = new double[FftSize / 2];
            double[] previousMagnitudes = new double[FftSize / 2];
            List<double> onsetStrengths = new();
            List<double> pickAttackStrengths = new();
            List<RawNote> completedNotes = new();

            DecodedAudio localAnalysisAudio =
                modelResult?.Succeeded == true
                    ? timingAudio
                    : audio;

            double localAnalysisRms = CalculateRms(
                localAnalysisAudio.Samples);

            int frameCount = Math.Max(
                1,
                1 + Math.Max(
                    0,
                    localAnalysisAudio.Samples.Length - FrameSize) /
                    HopSize);

            double previousRms = 0.0;
            int lastStrongAttackFrame = int.MinValue / 2;
            double hopSeconds =
                (double)HopSize / localAnalysisAudio.SampleRate;

            if (modelResult?.Succeeded == true)
            {
                completedNotes.AddRange(
                    modelResult.Notes.Select(note =>
                        new RawNote(
                            note.MidiNote,
                            note.StartTimeSeconds,
                            note.DurationSeconds,
                            Math.Clamp(
                                note.DetectionEvidence > 0.0
                                    ? note.DetectionEvidence
                                    : note.Confidence,
                                0.0,
                                1.0),
                            note.OnsetEvidence >= 0.58,
                            note.OnsetEvidence,
                            Math.Max(
                                note.OnsetEvidence,
                                note.GuitarModelEvidence * 0.55),
                            note.MaximumPitchOffsetCents,
                            note.MinimumPitchOffsetCents,
                            false,
                            note.SuggestedStringNumber,
                            note.SuggestedFret,
                            note.DurationEvidence,
                            note.PassSupport,
                            note.SourceAgreement,
                            note.GuitarModelEvidence)));

                progress?.Report(0.88);
                detailedProgress?.Report(new GuitarTranscriptionProgress(
                    0.88,
                    "Importing model notes",
                    $"Processing {completedNotes.Count} confidence-rated notes",
                    completedNotes.Count,
                    completedNotes.Count));
            }
            List<RawNote> localNotes = new();
            Dictionary<int, ActiveNote> localActiveNotes = new();

            for (int frameIndex = 0;
                 frameIndex < frameCount;
                 frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int sampleOffset = frameIndex * HopSize;
                double frameRms = PrepareSpectrum(
                    localAnalysisAudio.Samples,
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
                    frameRms - previousRms >= localAnalysisRms * 0.08;

                bool hasSpectralAttack =
                    previousRms > 0.0 &&
                    onsetStrength >= Math.Max(
                        0.035,
                        recentOnsetMedian * 2.4) &&
                    frameRms >= previousRms * 1.08 &&
                    frameRms - previousRms >= localAnalysisRms * 0.02;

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
                          localAnalysisAudio.SampleRate;

                IReadOnlyList<FramePitch> framePitches =
                    frameRms >= Math.Max(
                        0.0015,
                        localAnalysisRms * 0.16)
                        ? DetectFramePitches(
                            magnitudes,
                            localAnalysisAudio.SampleRate)
                        : Array.Empty<FramePitch>();

                UpdateActiveNotes(
                    localActiveNotes,
                    localNotes,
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
                    double detectionStart =
                        modelResult?.Succeeded == true ? 0.89 : 0.15;

                    double detectionLength =
                        modelResult?.Succeeded == true ? 0.08 : 0.72;

                    double detectionProgress =
                        detectionStart +
                        detectionLength * frameIndex /
                        Math.Max(1.0, frameCount);

                    progress?.Report(detectionProgress);
                    detailedProgress?.Report(
                        new GuitarTranscriptionProgress(
                            detectionProgress,
                            modelResult?.Succeeded == true
                                ? "Recovering model gaps from the guitar stem"
                                : "Detecting guitar notes",
                            $"Spectrum frame {frameIndex + 1} of {frameCount}",
                            frameIndex + 1,
                            frameCount));
                }
            }

            foreach (ActiveNote activeNote in localActiveNotes.Values)
            {
                FinishActiveNote(
                    activeNote,
                    localNotes,
                    hopSeconds);
            }

            if (modelResult?.Succeeded == true)
            {
                IReadOnlyList<RawNote> recoveredNotes =
                    SelectLocalRecoveryNotes(completedNotes, localNotes);

                completedNotes.AddRange(recoveredNotes);
                detailedProgress?.Report(new GuitarTranscriptionProgress(
                    0.98,
                    "Model-gap recovery complete",
                    $"Recovered {recoveredNotes.Count} strongly supported " +
                    $"{(recoveredNotes.Count == 1 ? "note" : "notes")} from the isolated guitar stem",
                    recoveredNotes.Count,
                    recoveredNotes.Count));
            }
            else
            {
                completedNotes.AddRange(localNotes);
            }

            detailedProgress?.Report(new GuitarTranscriptionProgress(
                0.90,
                "Building playable guitar tab",
                "Assigning strings, frets, chords, and techniques"));

            GuitarTabDraft draft = BuildDraft(
                filePath,
                audio.DurationSeconds,
                timingAnalysis,
                options,
                completedNotes,
                cancellationToken);

            detailedProgress?.Report(new GuitarTranscriptionProgress(
                0.98,
                "Finalizing transcription",
                $"Created {draft.Notes.Count} playable tab notes"));

            if (modelResult?.Succeeded == true)
            {
                draft.UsedModelBackedAnalysis = true;
                draft.AnalysisDescription = modelResult.EngineName;
                draft.VerificationSourceWaveData =
                    modelResult.GuitarStemWave;

                draft.VerificationSourceDescription =
                    modelResult.GuitarStemWave is not null
                        ? "Demucs isolated guitar stem"
                        : "Original audio";
            }
            else if (!string.IsNullOrWhiteSpace(modelResult?.Warning))
            {
                draft.AnalysisWarning = modelResult.Warning;
            }

            if (draft.Notes.Count == 0)
            {
                throw new InvalidDataException(
                    "No stable guitar notes were found. Try a cleaner guitar recording or raise the source level.");
            }

            progress?.Report(1.0);
            detailedProgress?.Report(new GuitarTranscriptionProgress(
                1.0,
                "Transcription complete",
                $"Finished {draft.Notes.Count} notes"));
            return draft;
        }

        internal static GuitarTimelineNormalizationSummary
            NormalizeMusicalTimeline(GuitarTabDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);

            const double preRollSeconds = 2.0;
            const double postRollSeconds = 2.0;

            List<GuitarTabNoteDraft> ordered = draft.Notes
                .OrderBy(note => note.StartTimeSeconds)
                .ToList();

            if (ordered.Count == 0)
            {
                return new GuitarTimelineNormalizationSummary(
                    0,
                    0,
                    0.0,
                    0.0,
                    draft.DurationSeconds);
            }

            double originalDuration = draft.DurationSeconds;
            double firstDetectedStart = ordered[0].StartTimeSeconds;
            double musicalStart = firstDetectedStart;
            double[] onsetTimes = ordered
                .Select(note => note.StartTimeSeconds)
                .Distinct()
                .OrderBy(value => value)
                .ToArray();

            foreach (double candidateStart in onsetTimes)
            {
                const double stableWindowSeconds = 4.0;

                int windowOnsetCount = onsetTimes.Count(value =>
                    value >= candidateStart &&
                    value <= candidateStart + stableWindowSeconds);

                int windowNoteCount = ordered.Count(note =>
                    note.StartTimeSeconds >= candidateStart &&
                    note.StartTimeSeconds <=
                        candidateStart + stableWindowSeconds);

                if (windowOnsetCount < 6 || windowNoteCount < 8)
                {
                    continue;
                }

                GuitarTabNoteDraft[] preceding = ordered
                    .Where(note => note.StartTimeSeconds < candidateStart)
                    .ToArray();

                if (preceding.Length == 0)
                {
                    musicalStart = candidateStart;
                    break;
                }

                int precedingOnsetCount = preceding
                    .Select(note => note.StartTimeSeconds)
                    .Distinct()
                    .Count();

                double precedingEnd = preceding.Max(note =>
                    note.StartTimeSeconds + note.DurationSeconds);

                bool hasSparseDetachedLeadIn =
                    candidateStart - firstDetectedStart >= 4.0 &&
                    precedingOnsetCount <= 8 &&
                    candidateStart - precedingEnd >= 2.0;

                if (hasSparseDetachedLeadIn)
                {
                    musicalStart = candidateStart;
                }

                break;
            }

            GuitarTabNoteDraft[] leadingRemovals = ordered
                .Where(note =>
                    note.StartTimeSeconds < musicalStart - 0.001)
                .ToArray();

            foreach (GuitarTabNoteDraft note in leadingRemovals)
            {
                draft.Notes.Remove(note);
            }

            ordered = draft.Notes
                .OrderBy(note => note.StartTimeSeconds)
                .ToList();

            // Ending decisions are intentionally deferred until the
            // listen-back pass has compared each candidate note with the
            // isolated source. Pitch repetition and sparse timing alone are
            // valid musical choices and must not be treated as artifacts.
            GuitarTabNoteDraft[] trailingRemovals =
                Array.Empty<GuitarTabNoteDraft>();

            double finalOriginalEnd = draft.Notes.Count > 0
                ? draft.Notes.Max(note =>
                    note.StartTimeSeconds + note.DurationSeconds)
                : musicalStart;

            double sourceSliceStart = Math.Max(
                0.0,
                musicalStart - preRollSeconds);

            double sourceSliceEnd = Math.Min(
                originalDuration,
                finalOriginalEnd + postRollSeconds);

            foreach (GuitarTabNoteDraft note in draft.Notes)
            {
                note.StartTimeSeconds = Math.Max(
                    0.0,
                    note.StartTimeSeconds - sourceSliceStart);

                note.PerformedStartTimeSeconds = Math.Max(
                    0.0,
                    note.PerformedStartTimeSeconds - sourceSliceStart);
            }

            draft.SourceTimeOffsetSeconds += sourceSliceStart;
            draft.DurationSeconds = Math.Max(
                0.0,
                sourceSliceEnd - sourceSliceStart);

            return new GuitarTimelineNormalizationSummary(
                leadingRemovals.Length,
                trailingRemovals.Length,
                sourceSliceStart,
                Math.Max(0.0, originalDuration - sourceSliceEnd),
                draft.DurationSeconds);
        }

        internal static bool RunLocalRecoveryRegression()
        {
            RawNote modelNote = new(
                60,
                1.00,
                0.80,
                0.95,
                true,
                0.20,
                0.20,
                0.0,
                0.0,
                false);

            RawNote gapNote = new(
                61,
                0.20,
                0.35,
                0.95,
                true,
                0.10,
                0.10,
                0.0,
                0.0,
                false);

            RawNote overlappingNote = gapNote with
            {
                StartTimeSeconds = 1.10
            };

            RawNote missingChordTone = gapNote with
            {
                MidiNote = 55,
                StartTimeSeconds = 1.02
            };

            RawNote unsupportedHighNote = gapNote with
            {
                MidiNote = 72,
                StartTimeSeconds = 2.20,
                Confidence = 0.92
            };

            RawNote weakNote = gapNote with
            {
                StartTimeSeconds = 3.20,
                Confidence = 0.86
            };

            IReadOnlyList<RawNote> recovered = SelectLocalRecoveryNotes(
                new[] { modelNote },
                new[]
                {
                    gapNote,
                    overlappingNote,
                    missingChordTone,
                    unsupportedHighNote,
                    weakNote
                });

            return recovered.Count == 2 &&
                recovered.Any(note =>
                    note.MidiNote == gapNote.MidiNote &&
                    note.StartTimeSeconds == gapNote.StartTimeSeconds &&
                    note.LocalStemEvidence >= 0.95) &&
                recovered.Any(note =>
                    note.MidiNote == missingChordTone.MidiNote &&
                    note.StartTimeSeconds ==
                        missingChordTone.StartTimeSeconds &&
                    note.LocalStemEvidence >= 0.95);
        }

        private static IReadOnlyList<RawNote> SelectLocalRecoveryNotes(
            IReadOnlyList<RawNote> modelNotes,
            IEnumerable<RawNote> localNotes)
        {
            List<RawNote> recovered = new();

            foreach (RawNote candidate in localNotes
                         .OrderBy(note => note.StartTimeSeconds)
                         .ThenByDescending(note => note.Confidence))
            {
                bool hasStrongLocalEvidence =
                    candidate.Confidence >= 0.90 &&
                    candidate.DurationSeconds >= 0.10 &&
                    Math.Max(
                        candidate.OnsetStrength,
                        candidate.PickAttackStrength) >= 0.04;

                if (!hasStrongLocalEvidence)
                {
                    continue;
                }

                if (candidate.MidiNote >= 67 &&
                    (candidate.Confidence < 0.94 ||
                     candidate.DurationSeconds < 0.18 ||
                     Math.Max(
                         candidate.OnsetStrength,
                         candidate.PickAttackStrength) < 0.08))
                {
                    continue;
                }

                double candidateEnd =
                    candidate.StartTimeSeconds +
                    candidate.DurationSeconds;

                RawNote[] overlappingModelNotes = modelNotes
                    .Where(existing =>
                    {
                        double overlap = Math.Min(
                                candidateEnd,
                                existing.StartTimeSeconds +
                                    existing.DurationSeconds) -
                            Math.Max(
                                candidate.StartTimeSeconds,
                                existing.StartTimeSeconds);

                        return overlap >= Math.Max(
                            0.06,
                            Math.Min(
                                candidate.DurationSeconds,
                                existing.DurationSeconds) * 0.25);
                    })
                    .ToArray();

                int[] upperHarmonicIntervals = { 12, 19, 24, 28, 31 };

                bool canRecoverMissingChordTone =
                    overlappingModelNotes.Length > 0 &&
                    candidate.Confidence >= 0.94 &&
                    candidate.DurationSeconds >= 0.12 &&
                    Math.Max(
                        candidate.OnsetStrength,
                        candidate.PickAttackStrength) >= 0.08 &&
                    overlappingModelNotes.Any(existing =>
                        Math.Abs(
                            existing.StartTimeSeconds -
                            candidate.StartTimeSeconds) <= 0.12) &&
                    overlappingModelNotes.All(existing =>
                        Math.Abs(existing.MidiNote - candidate.MidiNote) >= 3) &&
                    !overlappingModelNotes.Any(existing =>
                        candidate.MidiNote > existing.MidiNote &&
                        upperHarmonicIntervals.Contains(
                            candidate.MidiNote - existing.MidiNote));

                if (overlappingModelNotes.Length == 0 ||
                    canRecoverMissingChordTone)
                {
                    recovered.Add(candidate with
                    {
                        LocalStemEvidence = candidate.Confidence
                    });
                }
            }

            return recovered;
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

        private static DecodedAudio DecodeWaveMono(
            byte[] waveData,
            CancellationToken cancellationToken)
        {
            using MemoryStream stream = new(waveData, writable: false);
            using WaveFileReader reader = new(stream);

            ISampleProvider sampleProvider = reader.ToSampleProvider();

            if (sampleProvider.WaveFormat.SampleRate != 44100)
            {
                sampleProvider = new WdlResamplingSampleProvider(
                    sampleProvider,
                    44100);
            }

            int channelCount = sampleProvider.WaveFormat.Channels;
            int sampleRate = sampleProvider.WaveFormat.SampleRate;
            float[] buffer = new float[
                Math.Max(
                    channelCount,
                    32768 / channelCount * channelCount)];

            List<float> monoSamples = new();
            int read;

            while ((read = sampleProvider.Read(
                       buffer,
                       0,
                       buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int complete = read - read % channelCount;

                for (int sampleIndex = 0;
                     sampleIndex < complete;
                     sampleIndex += channelCount)
                {
                    double sum = 0.0;

                    for (int channel = 0;
                         channel < channelCount;
                         channel++)
                    {
                        sum += buffer[sampleIndex + channel];
                    }

                    monoSamples.Add((float)(sum / channelCount));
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
                    activeNote.MinimumPitchOffsetCents,
                    true));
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
            GuitarTimingAnalysis timingAnalysis,
            GuitarTranscriptionOptions options,
            IEnumerable<RawNote> rawNotes,
            CancellationToken cancellationToken)
        {
            int tempo = timingAnalysis.Tempo;
            double gridSeconds = 60.0 / tempo / 4.0;

            GuitarTranscriptionCalibrationProfile calibration =
                new GuitarTranscriptionFeedbackService()
                    .LoadCalibrationProfile();

            double baseMinimumConfidence =
                options.AnalysisMode == GuitarAnalysisMode.HighAccuracy
                    ? 0.56
                    : MinimumAcceptedNoteConfidence;

            double calibratedMinimumConfidence = calibration
                .RecordingCount > 0
                    ? Math.Clamp(
                        baseMinimumConfidence +
                        calibration.FalsePositiveRate * 0.10 -
                        calibration.MissedNoteRate * 0.10,
                        0.50,
                        0.76)
                    : baseMinimumConfidence;

            List<QuantizedNote> quantizedNotes = rawNotes
                .Where(note =>
                    note.MidiNote >= MinimumMidiNote &&
                    note.MidiNote <= MaximumMidiNote &&
                    note.Confidence >= calibratedMinimumConfidence)
                .Select(note =>
                {
                    double calibratedStartTime = Math.Max(
                        0.0,
                        note.StartTimeSeconds +
                        calibration.TimingBiasSeconds);

                    GuitarAlignedOnset alignedOnset =
                        timingAnalysis.AlignToAttack(
                            calibratedStartTime,
                            note.CompensateCenteredPitchWindow);

                    GuitarQuantizedTime quantizedTime =
                        timingAnalysis.QuantizeTime(
                            alignedOnset.TimeSeconds,
                            options.Quantization);

                    double quantizedDuration =
                        timingAnalysis.QuantizeDuration(
                            note.DurationSeconds,
                            quantizedTime.TimeSeconds,
                            options.Quantization);

                    double timingConfidence = Math.Clamp(
                        alignedOnset.Confidence * 0.58 +
                        quantizedTime.Confidence * 0.42,
                        0.0,
                        1.0);

                    return new QuantizedNote(
                        note.MidiNote,
                        Math.Max(0.0, quantizedTime.TimeSeconds),
                        quantizedDuration,
                        note.Confidence,
                        note.StartTimeSeconds,
                        timingConfidence,
                        quantizedTime.WasQuantized,
                        quantizedTime.GridName,
                        note.StartsWithStrongAttack,
                        note.OnsetStrength,
                        note.PickAttackStrength,
                        note.MaximumPitchOffsetCents,
                        note.MinimumPitchOffsetCents,
                        note.SuggestedStringNumber,
                        note.SuggestedFret,
                        note.ModelDurationEvidence,
                        note.PassSupport,
                        note.SourceAgreement,
                        note.GuitarModelEvidence,
                        note.LocalStemEvidence);
                })
                .OrderBy(note => note.StartTimeSeconds)
                .ThenByDescending(note => note.MidiNote)
                .ToList();

            quantizedNotes = DeduplicatePitchEvents(quantizedNotes);
            quantizedNotes = NormalizeStrummedChordOnsets(quantizedNotes);

            RemoveShortHarmonicBursts(
                quantizedNotes,
                gridSeconds);

            GuitarTabDraft draft = new()
            {
                Title = Path.GetFileNameWithoutExtension(filePath) +
                    " - extracted guitar",
                SourceFilePath = Path.GetFullPath(filePath),
                Tempo = tempo,
                DurationSeconds = durationSeconds,
                TempoConfidence = timingAnalysis.TempoConfidence,
                AnalysisDescription = options.AnalysisMode ==
                    GuitarAnalysisMode.HighAccuracy
                        ? "High Accuracy local analysis"
                        : "Fast local analysis",
                RhythmDescription = options.Quantization switch
                {
                    GuitarRhythmQuantization.PreservePerformance =>
                        "Performed timing (not quantized)",
                    GuitarRhythmQuantization.StrictSixteenth =>
                        "Strict sixteenth-note grid",
                    _ =>
                        "Adaptive straight, triplet, and swing timing"
                }
            };

            List<IReadOnlyList<QuantizedNote>> chordGroups = quantizedNotes
                .GroupBy(note => note.StartTimeSeconds)
                .Select(group =>
                    (IReadOnlyList<QuantizedNote>)group
                        .OrderByDescending(note => note.Confidence)
                        .Take(MaximumNotesPerFrame)
                        .OrderByDescending(note => note.MidiNote)
                        .ToArray())
                .ToList();

            IReadOnlyList<IReadOnlyList<StringAssignment>> phraseAssignments =
                AssignStringsAcrossPhrase(
                    chordGroups,
                    gridSeconds,
                    calibration.RecordingCount > 0
                        ? calibration.PreferredFret
                        : null,
                    cancellationToken);

            foreach (IReadOnlyList<StringAssignment> assignments in
                     phraseAssignments)
            {
                cancellationToken.ThrowIfCancellationRequested();

                foreach (StringAssignment assignment in assignments)
                {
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
                            DetectionConfidence =
                                assignment.Note.Confidence,
                            PerformedStartTimeSeconds =
                                assignment.Note.PerformedStartTimeSeconds,
                            TimingConfidence =
                                assignment.Note.TimingConfidence,
                            DetectionTimingConfidence =
                                assignment.Note.TimingConfidence,
                            WasQuantized =
                                assignment.Note.WasQuantized,
                            RhythmGrid =
                                assignment.Note.RhythmGrid,
                            StartsWithStrongAttack =
                                assignment.Note.StartsWithStrongAttack,
                            OnsetStrength =
                                assignment.Note.OnsetStrength,
                            PickAttackStrength =
                                assignment.Note.PickAttackStrength,
                            MaximumPitchOffsetCents =
                                assignment.Note.MaximumPitchOffsetCents,
                            MinimumPitchOffsetCents =
                                assignment.Note.MinimumPitchOffsetCents,
                            ModelDurationEvidence =
                                assignment.Note.ModelDurationEvidence,
                            ModelPassSupport =
                                assignment.Note.PassSupport,
                            ModelSourceAgreement =
                                assignment.Note.SourceAgreement,
                            GuitarModelEvidence =
                                assignment.Note.GuitarModelEvidence,
                            LocalStemEvidence =
                                assignment.Note.LocalStemEvidence,
                            SuggestedStringNumber =
                                assignment.Note.SuggestedStringNumber,
                            SuggestedFret =
                                assignment.Note.SuggestedFret
                        });
                }
            }

            AlignLateChordTones(draft.Notes, gridSeconds);
            MergeUnpickedContinuations(draft.Notes, gridSeconds);
            ShortenOverlappingStringNotes(draft.Notes);
            InferTechniques(draft.Notes, gridSeconds);

            if (options.Quantization ==
                    GuitarRhythmQuantization.Adaptive &&
                draft.Notes.Count > 0 &&
                draft.Notes.All(note => !note.WasQuantized))
            {
                draft.RhythmDescription =
                    "Performed timing preserved because the tempo map was not confident enough to snap safely";
            }

            draft.AverageConfidence =
                draft.Notes.Count > 0
                    ? draft.Notes.Average(note => note.Confidence)
                    : 0.0;

            draft.AverageTimingConfidence =
                draft.Notes.Count > 0
                    ? draft.Notes.Average(note =>
                        note.TimingConfidence)
                    : 0.0;

            return draft;
        }

        private static List<QuantizedNote> DeduplicatePitchEvents(
            IEnumerable<QuantizedNote> notes)
        {
            List<QuantizedNote> deduplicated = new();

            foreach (QuantizedNote note in notes
                         .OrderBy(candidate => candidate.StartTimeSeconds)
                         .ThenByDescending(candidate => candidate.Confidence))
            {
                int duplicateIndex = deduplicated.FindIndex(candidate =>
                    candidate.MidiNote == note.MidiNote &&
                    Math.Abs(
                        candidate.StartTimeSeconds -
                        note.StartTimeSeconds) <= 0.035);

                if (duplicateIndex < 0)
                {
                    deduplicated.Add(note);
                    continue;
                }

                QuantizedNote existing = deduplicated[duplicateIndex];

                if (note.Confidence > existing.Confidence ||
                    note.DurationSeconds > existing.DurationSeconds * 1.5)
                {
                    deduplicated[duplicateIndex] = note;
                }
            }

            return deduplicated
                .OrderBy(note => note.StartTimeSeconds)
                .ThenByDescending(note => note.MidiNote)
                .ToList();
        }

        private static List<QuantizedNote> NormalizeStrummedChordOnsets(
            IReadOnlyList<QuantizedNote> notes)
        {
            const double maximumStrumSpreadSeconds = 0.075;
            List<QuantizedNote> normalized = new();
            int index = 0;

            while (index < notes.Count)
            {
                QuantizedNote first = notes[index];
                List<QuantizedNote> cluster = new() { first };
                int nextIndex = index + 1;

                while (nextIndex < notes.Count &&
                       notes[nextIndex].StartTimeSeconds -
                           first.StartTimeSeconds <=
                       maximumStrumSpreadSeconds)
                {
                    if (notes[nextIndex].MidiNote != first.MidiNote &&
                        cluster.All(existing =>
                            existing.MidiNote != notes[nextIndex].MidiNote))
                    {
                        cluster.Add(notes[nextIndex]);
                    }

                    nextIndex++;
                }

                bool isSustainedChord =
                    cluster.Count >= 2 &&
                    cluster.Count(note =>
                        note.DurationSeconds >= 0.10) >= 2;

                if (isSustainedChord)
                {
                    double chordStart = cluster.Min(note =>
                        note.StartTimeSeconds);

                    foreach (QuantizedNote note in cluster)
                    {
                        double originalEnd =
                            note.StartTimeSeconds + note.DurationSeconds;

                        normalized.Add(
                            note with
                            {
                                StartTimeSeconds = chordStart,
                                DurationSeconds = Math.Max(
                                    0.04,
                                    originalEnd - chordStart)
                            });
                    }

                    index = nextIndex;
                }
                else
                {
                    normalized.Add(first);
                    index++;
                }
            }

            return normalized
                .OrderBy(note => note.StartTimeSeconds)
                .ThenByDescending(note => note.MidiNote)
                .ToList();
        }

        private static IReadOnlyList<IReadOnlyList<StringAssignment>>
            AssignStringsAcrossPhrase(
                IReadOnlyList<IReadOnlyList<QuantizedNote>> chordGroups,
                double gridSeconds,
                double? preferredFret,
                CancellationToken cancellationToken)
        {
            if (chordGroups.Count == 0)
            {
                return Array.Empty<IReadOnlyList<StringAssignment>>();
            }

            List<IReadOnlyList<ChordAssignmentCandidate>> layers = new();

            foreach (IReadOnlyList<QuantizedNote> chordGroup in chordGroups)
            {
                cancellationToken.ThrowIfCancellationRequested();

                IReadOnlyList<ChordAssignmentCandidate> candidates =
                    GenerateChordAssignmentCandidates(
                        chordGroup,
                        preferredFret);

                if (candidates.Count == 0)
                {
                    layers.Add(
                        new[]
                        {
                            new ChordAssignmentCandidate(
                                Array.Empty<StringAssignment>(),
                                8.0,
                                0.0)
                        });
                }
                else
                {
                    layers.Add(candidates);
                }
            }

            List<double[]> costs = new(layers.Count);
            List<int[]> previousCandidateIndexes = new(layers.Count);

            double[] firstCosts = layers[0]
                .Select(candidate => candidate.IntrinsicCost)
                .ToArray();

            costs.Add(firstCosts);
            previousCandidateIndexes.Add(
                Enumerable.Repeat(-1, firstCosts.Length).ToArray());

            for (int layerIndex = 1;
                 layerIndex < layers.Count;
                 layerIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                IReadOnlyList<ChordAssignmentCandidate> currentLayer =
                    layers[layerIndex];

                IReadOnlyList<ChordAssignmentCandidate> previousLayer =
                    layers[layerIndex - 1];

                double[] currentCosts = Enumerable
                    .Repeat(double.PositiveInfinity, currentLayer.Count)
                    .ToArray();

                int[] currentPrevious = Enumerable
                    .Repeat(-1, currentLayer.Count)
                    .ToArray();

                for (int currentIndex = 0;
                     currentIndex < currentLayer.Count;
                     currentIndex++)
                {
                    for (int previousIndex = 0;
                         previousIndex < previousLayer.Count;
                         previousIndex++)
                    {
                        double candidateCost =
                            costs[layerIndex - 1][previousIndex] +
                            currentLayer[currentIndex].IntrinsicCost +
                            CalculatePhraseTransitionCost(
                                previousLayer[previousIndex],
                                currentLayer[currentIndex],
                                gridSeconds);

                        if (candidateCost < currentCosts[currentIndex])
                        {
                            currentCosts[currentIndex] = candidateCost;
                            currentPrevious[currentIndex] = previousIndex;
                        }
                    }
                }

                costs.Add(currentCosts);
                previousCandidateIndexes.Add(currentPrevious);
            }

            int selectedCandidateIndex = Array.IndexOf(
                costs[^1],
                costs[^1].Min());

            IReadOnlyList<StringAssignment>[] selected =
                new IReadOnlyList<StringAssignment>[layers.Count];

            for (int layerIndex = layers.Count - 1;
                 layerIndex >= 0;
                 layerIndex--)
            {
                selected[layerIndex] =
                    layers[layerIndex][selectedCandidateIndex].Assignments;

                selectedCandidateIndex =
                    previousCandidateIndexes[layerIndex]
                        [selectedCandidateIndex];

                if (layerIndex > 0 && selectedCandidateIndex < 0)
                {
                    selectedCandidateIndex = 0;
                }
            }

            return selected;
        }

        private static IReadOnlyList<ChordAssignmentCandidate>
            GenerateChordAssignmentCandidates(
                IReadOnlyList<QuantizedNote> notes,
                double? preferredFret)
        {
            List<QuantizedNote> confidenceOrder = notes
                .OrderByDescending(note => note.Confidence)
                .ToList();

            List<ChordAssignmentCandidate> candidates = new();

            for (int retainedNoteCount = confidenceOrder.Count;
                 retainedNoteCount >= 1;
                 retainedNoteCount--)
            {
                List<QuantizedNote> retainedNotes = confidenceOrder
                    .Take(retainedNoteCount)
                    .OrderByDescending(note => note.MidiNote)
                    .ToList();

                double droppedConfidence = confidenceOrder
                    .Skip(retainedNoteCount)
                    .Sum(note => note.Confidence);

                Search(
                    noteIndex: 0,
                    usedStrings: new HashSet<int>(),
                    assignments: new List<StringAssignment>());

                if (candidates.Count >= 24 &&
                    retainedNoteCount == confidenceOrder.Count)
                {
                    break;
                }

                void Search(
                    int noteIndex,
                    HashSet<int> usedStrings,
                    List<StringAssignment> assignments)
                {
                    if (candidates.Count > 192)
                    {
                        return;
                    }

                    if (noteIndex >= retainedNotes.Count)
                    {
                        int[] frets = assignments
                            .Where(assignment => assignment.Fret > 0)
                            .Select(assignment => assignment.Fret)
                            .ToArray();

                        double centerFret = frets.Length > 0
                            ? frets.Average()
                            : 0.0;

                        int fretSpan = frets.Length > 0
                            ? frets.Max() - frets.Min()
                            : 0;

                        double intrinsicCost =
                            droppedConfidence * 2.8 +
                            centerFret * 0.018 +
                            Math.Max(0, fretSpan - 5) * 0.34 +
                            (preferredFret is not null
                                ? Math.Abs(
                                    centerFret - preferredFret.Value) *
                                    0.012
                                : 0.0) +
                            assignments.Sum(assignment =>
                            {
                                int? suggestedString = assignment.Note
                                    .SuggestedStringNumber;

                                int? suggestedFret = assignment.Note
                                    .SuggestedFret;

                                if (suggestedString is null ||
                                    suggestedFret is null)
                                {
                                    return 0.0;
                                }

                                bool agrees =
                                    assignment.StringNumber ==
                                        suggestedString.Value &&
                                    assignment.Fret == suggestedFret.Value;

                                return agrees
                                    ? -0.72 * assignment.Note
                                        .GuitarModelEvidence
                                    : 0.95 * assignment.Note
                                        .GuitarModelEvidence;
                            });

                        candidates.Add(
                            new ChordAssignmentCandidate(
                                assignments.ToArray(),
                                intrinsicCost,
                                centerFret));

                        return;
                    }

                    QuantizedNote note = retainedNotes[noteIndex];

                    for (int stringNumber = 1;
                         stringNumber <= StandardTuning.Length;
                         stringNumber++)
                    {
                        if (usedStrings.Contains(stringNumber))
                        {
                            continue;
                        }

                        int fret = note.MidiNote -
                            StandardTuning[stringNumber - 1];

                        if (fret < 0 || fret > MaximumFret)
                        {
                            continue;
                        }

                        usedStrings.Add(stringNumber);
                        assignments.Add(
                            new StringAssignment(
                                note,
                                stringNumber,
                                fret));

                        Search(
                            noteIndex + 1,
                            usedStrings,
                            assignments);

                        assignments.RemoveAt(assignments.Count - 1);
                        usedStrings.Remove(stringNumber);
                    }
                }
            }

            return candidates
                .OrderBy(candidate => candidate.IntrinsicCost)
                .ThenByDescending(candidate => candidate.Assignments.Count)
                .Take(32)
                .ToArray();
        }

        private static double CalculatePhraseTransitionCost(
            ChordAssignmentCandidate previous,
            ChordAssignmentCandidate current,
            double gridSeconds)
        {
            if (previous.Assignments.Count == 0 ||
                current.Assignments.Count == 0)
            {
                return 1.0;
            }

            double cost = Math.Abs(
                current.CenterFret - previous.CenterFret) * 0.11;

            foreach (StringAssignment assignment in current.Assignments)
            {
                StringAssignment? samePitch = previous.Assignments
                    .FirstOrDefault(candidate =>
                        candidate.Note.MidiNote == assignment.Note.MidiNote);

                if (samePitch is not null)
                {
                    cost += samePitch.StringNumber == assignment.StringNumber
                        ? -0.24
                        : 0.20;
                }
            }

            if (previous.Assignments.Count == 1 &&
                current.Assignments.Count == 1)
            {
                StringAssignment previousNote = previous.Assignments[0];
                StringAssignment currentNote = current.Assignments[0];
                double gap = currentNote.Note.StartTimeSeconds -
                    (previousNote.Note.StartTimeSeconds +
                     previousNote.Note.DurationSeconds);

                bool isLegatoCandidate =
                    !HasPickedAttack(currentNote.Note) &&
                    gap <= Math.Max(0.14, gridSeconds * 1.25) &&
                    Math.Abs(currentNote.Fret - previousNote.Fret) <= 7;

                if (isLegatoCandidate)
                {
                    cost += currentNote.StringNumber ==
                        previousNote.StringNumber
                            ? -0.75
                            : 1.20;
                }
            }

            foreach (StringAssignment assignment in current.Assignments)
            {
                StringAssignment? sameString = previous.Assignments
                    .FirstOrDefault(candidate =>
                        candidate.StringNumber == assignment.StringNumber);

                if (sameString is not null)
                {
                    cost += Math.Abs(
                        assignment.Fret - sameString.Fret) * 0.035;
                }
            }

            return cost;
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
            IEnumerable<GuitarTabNoteDraft> notes)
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

                    current.DurationSeconds =
                        next.StartTimeSeconds -
                        current.StartTimeSeconds;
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

                    double pitchExcursionCents =
                        current.MaximumPitchOffsetCents -
                        current.MinimumPitchOffsetCents;

                    double requiredBendContourCents = Math.Max(
                        75.0,
                        fretChange * 65.0);

                    bool isUpwardBend =
                        fretChange > 0 &&
                        fretChange <= 4 &&
                        current.DurationSeconds >= 0.20 &&
                        current.MaximumPitchOffsetCents >=
                            requiredBendContourCents &&
                        current.MaximumPitchOffsetCents >=
                            Math.Abs(
                                current.MinimumPitchOffsetCents) * 1.60;

                    if (isUpwardBend)
                    {
                        current.IsBend = true;
                        current.BendSemitones = fretChange;
                        next.IsLegatoDestination = true;
                        continue;
                    }

                    bool isContinuousSlide =
                        current.DurationSeconds >= 0.16 &&
                        Math.Abs(fretChange) >= 2 &&
                        pitchExcursionCents >= 20.0 &&
                        (current.MaximumPitchOffsetCents >= 15.0 ||
                         current.MinimumPitchOffsetCents <= -15.0);

                    if (isContinuousSlide)
                    {
                        current.IsSlide = true;
                        current.SlideSemitones = fretChange;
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

            foreach (GuitarTabNoteDraft note in allNotes)
            {
                double pitchExcursionCents =
                    note.MaximumPitchOffsetCents -
                    note.MinimumPitchOffsetCents;

                bool hasOneSidedBendContour =
                    !note.IsSlide &&
                    onsetSizes[note.StartTimeSeconds] == 1 &&
                    note.DurationSeconds >= 0.22 &&
                    note.MaximumPitchOffsetCents >= 80.0 &&
                    note.MaximumPitchOffsetCents >=
                        Math.Abs(note.MinimumPitchOffsetCents) * 1.80;

                if (!note.IsBend && hasOneSidedBendContour)
                {
                    note.IsBend = true;
                    note.BendSemitones = Math.Clamp(
                        Math.Round(
                            note.MaximumPitchOffsetCents / 50.0) /
                        2.0,
                        0.5,
                        4.0);
                }

                note.HasVibrato =
                    !note.IsBend &&
                    !note.IsSlide &&
                    note.DurationSeconds >= 0.22 &&
                    pitchExcursionCents is >= 24.0 and <= 180.0 &&
                    note.MaximumPitchOffsetCents >= 8.0 &&
                    note.MinimumPitchOffsetCents <= -8.0;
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
            double MinimumPitchOffsetCents,
            bool CompensateCenteredPitchWindow,
            int? SuggestedStringNumber = null,
            int? SuggestedFret = null,
            double ModelDurationEvidence = 0.0,
            double PassSupport = 0.0,
            double SourceAgreement = 0.0,
            double GuitarModelEvidence = 0.0,
            double LocalStemEvidence = 0.0);

        private sealed record QuantizedNote(
            int MidiNote,
            double StartTimeSeconds,
            double DurationSeconds,
            double Confidence,
            double PerformedStartTimeSeconds,
            double TimingConfidence,
            bool WasQuantized,
            string RhythmGrid,
            bool StartsWithStrongAttack,
            double OnsetStrength,
            double PickAttackStrength,
            double MaximumPitchOffsetCents,
            double MinimumPitchOffsetCents,
            int? SuggestedStringNumber = null,
            int? SuggestedFret = null,
            double ModelDurationEvidence = 0.0,
            double PassSupport = 0.0,
            double SourceAgreement = 0.0,
            double GuitarModelEvidence = 0.0,
            double LocalStemEvidence = 0.0);

        private sealed record StringAssignment(
            QuantizedNote Note,
            int StringNumber,
            int Fret);

        private sealed record ChordAssignmentCandidate(
            IReadOnlyList<StringAssignment> Assignments,
            double IntrinsicCost,
            double CenterFret);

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

    internal sealed record GuitarSongTimingDiagnostic(
        double DurationSeconds,
        int SampleRate,
        double OverallRms,
        double NoiseFloorRms,
        double TypicalPeakRms,
        double ActiveThresholdRms,
        double? FirstActiveTimeSeconds,
        double? LastActiveTimeSeconds,
        int GlobalTempo,
        double GlobalTempoConfidence,
        int OnsetCount,
        double? FirstOnsetTimeSeconds,
        double? LastOnsetTimeSeconds,
        IReadOnlyList<GuitarTempoSegmentDiagnostic> TempoSegments);

    internal sealed record GuitarTempoSegmentDiagnostic(
        double StartTimeSeconds,
        double EndTimeSeconds,
        int Tempo,
        double Confidence);

    internal sealed record GuitarTimelineNormalizationSummary(
        int RemovedLeadingNoteCount,
        int RemovedTrailingNoteCount,
        double SourceOffsetSeconds,
        double RemovedTrailingSeconds,
        double DurationSeconds)
    {
        public bool Changed =>
            RemovedLeadingNoteCount > 0 ||
            RemovedTrailingNoteCount > 0 ||
            SourceOffsetSeconds > 0.001 ||
            RemovedTrailingSeconds > 0.001;
    }
}
