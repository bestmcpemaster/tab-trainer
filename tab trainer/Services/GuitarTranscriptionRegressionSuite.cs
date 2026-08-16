using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Deterministic smoke coverage for timing behaviors that have caused
    /// extractor regressions. It is invoked only by the hidden diagnostic
    /// command-line switch used during development.
    /// </summary>
    internal static class GuitarTranscriptionRegressionSuite
    {
        public static GuitarTranscriptionRegressionReport Run()
        {
            const int sampleRate = 44100;
            const int expectedTempo = 100;
            const double firstOnsetSeconds = 0.30;
            const double sixteenthSeconds = 0.15;
            const int noteCount = 20;

            double[] expectedOnsets = Enumerable
                .Range(0, noteCount)
                .Select(index =>
                    firstOnsetSeconds + index * sixteenthSeconds)
                .ToArray();

            float[] samples = RenderPickedGuitarTestSignal(
                expectedOnsets,
                sampleRate,
                durationSeconds: 3.6);

            GuitarTimingAnalysis timing =
                new GuitarOnsetTimingService().Analyze(
                    samples,
                    sampleRate,
                    CancellationToken.None);

            List<double> onsetErrors = new();

            foreach (double expectedOnset in expectedOnsets)
            {
                GuitarAlignedOnset aligned = timing.AlignToAttack(
                    expectedOnset + 0.14);

                if (aligned.WasAligned)
                {
                    onsetErrors.Add(
                        Math.Abs(aligned.TimeSeconds - expectedOnset));
                }
            }

            double meanOnsetErrorMilliseconds = onsetErrors.Count > 0
                ? onsetErrors.Average() * 1000.0
                : double.PositiveInfinity;

            GuitarQuantizedTime straight = timing.QuantizeTime(
                firstOnsetSeconds + 8 * sixteenthSeconds + 0.028,
                GuitarRhythmQuantization.Adaptive);

            GuitarTimingAnalysis tripletTiming = new(
                Array.Empty<GuitarOnset>(),
                new[]
                {
                    new GuitarTempoSegment(
                        0.0,
                        10.0,
                        120,
                        0.9,
                        0.0)
                },
                120,
                0.9);

            GuitarQuantizedTime triplet = tripletTiming.QuantizeTime(
                1.0 + 1.0 / 6.0 + 0.018,
                GuitarRhythmQuantization.Adaptive);

            GuitarQuantizedTime performed = tripletTiming.QuantizeTime(
                1.234,
                GuitarRhythmQuantization.PreservePerformance);

            GuitarTabDraft verificationDraft =
                CreateVerificationDraft();

            byte[] verificationWave = GuitarTabPlaybackService.RenderWave(
                verificationDraft,
                CancellationToken.None);

            string verificationSourcePath = Path.Combine(
                Path.GetTempPath(),
                "tabtrainer-verification-smoke-" +
                Guid.NewGuid().ToString("N") +
                ".wav");

            GuitarTranscriptionVerificationReport verificationReport;
            GuitarTranscriptionVerificationReport wrongPitchReport;
            GuitarTranscriptionVerificationReport missingNoteReport;

            try
            {
                File.WriteAllBytes(
                    verificationSourcePath,
                    verificationWave);

                verificationReport =
                    new GuitarTranscriptionVerificationService()
                        .VerifyAsync(
                            verificationSourcePath,
                            verificationDraft,
                            verificationWave,
                            progress: null,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult();

                GuitarTabDraft wrongPitchDraft =
                    CreateVerificationDraft();

                wrongPitchDraft.Notes[1].Fret++;

                byte[] wrongPitchWave =
                    GuitarTabPlaybackService.RenderWave(
                        wrongPitchDraft,
                        CancellationToken.None);

                wrongPitchReport =
                    new GuitarTranscriptionVerificationService()
                        .VerifyAsync(
                            verificationSourcePath,
                            wrongPitchDraft,
                            wrongPitchWave,
                            progress: null,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult();

                GuitarTabDraft missingNoteDraft =
                    CreateVerificationDraft();

                missingNoteDraft.Notes.RemoveAt(1);

                byte[] missingNoteWave =
                    GuitarTabPlaybackService.RenderWave(
                        missingNoteDraft,
                        CancellationToken.None);

                missingNoteReport =
                    new GuitarTranscriptionVerificationService()
                        .VerifyAsync(
                            verificationSourcePath,
                            missingNoteDraft,
                            missingNoteWave,
                            progress: null,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult();
            }
            finally
            {
                if (File.Exists(verificationSourcePath))
                {
                    File.Delete(verificationSourcePath);
                }
            }

            string alphaTex = new GuitarTabScoreService()
                .BuildAlphaTex(verificationDraft);

            string scoreBody = alphaTex
                .Split(":16", StringSplitOptions.None)[1]
                .TrimStart();

            bool exportStartsAtFirstNote =
                !scoreBody.StartsWith("r ", StringComparison.Ordinal);

            bool refinementPassed = VerifyAutomaticRefinement();
            bool hybridRecoveryPassed =
                GuitarTranscriptionService.RunLocalRecoveryRegression();
            bool timelineNormalizationPassed =
                VerifyTimelineNormalization();
            bool repeatedPitchChainPassed =
                GuitarTranscriptionVerificationService
                    .RunRepeatedPitchChainRegression();
            bool pitchCorrectionPassed =
                GuitarTranscriptionVerificationService
                    .RunPitchCorrectionRegression();

            bool passed =
                Math.Abs(timing.Tempo - expectedTempo) <= 2 &&
                timing.OnsetCount >= noteCount - 2 &&
                onsetErrors.Count >= noteCount - 2 &&
                meanOnsetErrorMilliseconds <= 35.0 &&
                straight.WasQuantized &&
                Math.Abs(
                    straight.TimeSeconds -
                    (firstOnsetSeconds + 8 * sixteenthSeconds)) <= 0.020 &&
                triplet.WasQuantized &&
                triplet.GridName == "Triplet / swing" &&
                Math.Abs(triplet.TimeSeconds - (1.0 + 1.0 / 6.0)) <=
                    0.012 &&
                !performed.WasQuantized &&
                Math.Abs(performed.TimeSeconds - 1.234) <= 0.000001 &&
                verificationReport.Passed &&
                !wrongPitchReport.Passed &&
                !missingNoteReport.Passed &&
                refinementPassed &&
                hybridRecoveryPassed &&
                timelineNormalizationPassed &&
                repeatedPitchChainPassed &&
                pitchCorrectionPassed &&
                exportStartsAtFirstNote;

            return new GuitarTranscriptionRegressionReport(
                passed,
                timing.Tempo,
                timing.OnsetCount,
                onsetErrors.Count,
                meanOnsetErrorMilliseconds,
                straight.WasQuantized,
                triplet.WasQuantized,
                !performed.WasQuantized,
                straight.TimeSeconds -
                    (firstOnsetSeconds + 8 * sixteenthSeconds),
                triplet.TimeSeconds - (1.0 + 1.0 / 6.0),
                triplet.GridName,
                verificationReport.Passed,
                verificationReport.WholeSongConfidence,
                verificationReport.MinimumNoteConfidence,
                verificationReport.MinimumSilenceConfidence,
                exportStartsAtFirstNote,
                !wrongPitchReport.Passed,
                !missingNoteReport.Passed,
                refinementPassed,
                hybridRecoveryPassed,
                timelineNormalizationPassed,
                repeatedPitchChainPassed,
                pitchCorrectionPassed,
                verificationDraft.Notes
                    .OrderBy(note => note.VerificationConfidence)
                    .First()
                    .VerificationBreakdown);
        }

        private static bool VerifyAutomaticRefinement()
        {
            GuitarTabDraft draft = new();

            GuitarTabNoteDraft falseHighNote = new()
            {
                StartTimeSeconds = 0.50,
                DurationSeconds = 0.30,
                StringNumber = 1,
                Fret = 5,
                AcousticPitchConfidence = 0.30,
                TimingConfidence = 0.70,
                TechniqueConfidence = 0.90
            };

            draft.Notes.Add(falseHighNote);

            for (int stringNumber = 1; stringNumber <= 3; stringNumber++)
            {
                draft.Notes.Add(
                    new GuitarTabNoteDraft
                    {
                        StartTimeSeconds = 1.00,
                        DurationSeconds = 0.40,
                        StringNumber = stringNumber,
                        Fret = stringNumber == 1 ? 8 : 3,
                        AcousticPitchConfidence = 0.30,
                        TimingConfidence = 0.90,
                        TechniqueConfidence = 0.90,
                        GuitarModelEvidence = 0.80,
                        ModelSourceAgreement = 0.95,
                        ModelPassSupport = 0.50
                    });
            }

            GuitarTabNoteDraft unsupportedBend = new()
            {
                StartTimeSeconds = 2.00,
                DurationSeconds = 0.40,
                StringNumber = 2,
                Fret = 3,
                AcousticPitchConfidence = 0.65,
                TimingConfidence = 0.90,
                TechniqueConfidence = 0.50,
                IsBend = true,
                BendSemitones = 1.0
            };

            draft.Notes.Add(unsupportedBend);

            GuitarTabNoteDraft confirmedLocalRecovery = new()
            {
                StartTimeSeconds = 3.00,
                DurationSeconds = 0.40,
                StringNumber = 2,
                Fret = 2,
                DetectionConfidence = 0.95,
                AcousticPitchConfidence = 0.30,
                TimingConfidence = 0.90,
                TechniqueConfidence = 0.90,
                OnsetStrength = 0.10,
                PickAttackStrength = 0.10,
                LocalStemEvidence = 0.95
            };

            draft.Notes.Add(confirmedLocalRecovery);

            GuitarTranscriptionRefinementSummary summary =
                new GuitarTranscriptionVerificationService()
                    .RefineDraft(draft);

            return summary.RemovedNoteCount == 1 &&
                summary.ClearedBendCount == 1 &&
                !draft.Notes.Contains(falseHighNote) &&
                draft.Notes.Count(note =>
                    Math.Abs(note.StartTimeSeconds - 1.00) < 0.001) == 3 &&
                draft.Notes.Contains(confirmedLocalRecovery) &&
                !unsupportedBend.IsBend &&
                VerifyListenBackTrailingRegionRefinement() &&
                VerifyUnverifiedRetriggerRefinement();
        }

        private static bool VerifyUnverifiedRetriggerRefinement()
        {
            GuitarTabDraft draft = new()
            {
                DurationSeconds = 3.0
            };

            draft.Notes.Add(new GuitarTabNoteDraft
            {
                StartTimeSeconds = 1.0,
                DurationSeconds = 0.30,
                StringNumber = 3,
                Fret = 2,
                AcousticPitchConfidence = 0.80,
                TimingConfidence = 0.99,
                VerificationConfidence = 0.98
            });

            draft.Notes.Add(new GuitarTabNoteDraft
            {
                StartTimeSeconds = 1.30,
                DurationSeconds = 0.30,
                StringNumber = 3,
                Fret = 2,
                AcousticPitchConfidence = 0.80,
                TimingConfidence = 0.94,
                VerificationConfidence = 0.94
            });

            GuitarTranscriptionRefinementSummary summary =
                new GuitarTranscriptionVerificationService()
                    .RefineDraft(draft);

            return summary.MergedContinuationCount == 1 &&
                summary.RemovedNoteCount == 1 &&
                draft.Notes.Count == 1 &&
                Math.Abs(draft.Notes[0].DurationSeconds - 0.60) < 0.001;
        }

        private static bool VerifyListenBackTrailingRegionRefinement()
        {
            GuitarTabDraft rejectedDraft = new()
            {
                DurationSeconds = 40.0
            };

            void AddNote(
                GuitarTabDraft draft,
                double start,
                double verificationConfidence)
            {
                draft.Notes.Add(new GuitarTabNoteDraft
                {
                    StartTimeSeconds = start,
                    DurationSeconds = 0.50,
                    StringNumber = 3,
                    Fret = 2,
                    AcousticPitchConfidence = 0.80,
                    TimingConfidence = 0.98,
                    VerificationConfidence = verificationConfidence
                });
            }

            AddNote(rejectedDraft, 5.0, 0.98);
            AddNote(rejectedDraft, 9.0, 0.85);
            AddNote(rejectedDraft, 11.0, 0.82);
            AddNote(rejectedDraft, 14.0, 0.98);
            AddNote(rejectedDraft, 17.0, 0.84);
            AddNote(rejectedDraft, 20.0, 0.88);
            AddNote(rejectedDraft, 22.0, 0.99);

            GuitarTranscriptionRefinementSummary rejectedSummary =
                new GuitarTranscriptionVerificationService()
                    .RefineDraft(rejectedDraft);

            GuitarTabDraft verifiedSparseOutro = new()
            {
                DurationSeconds = 40.0
            };

            AddNote(verifiedSparseOutro, 5.0, 0.98);
            AddNote(verifiedSparseOutro, 9.0, 0.98);
            AddNote(verifiedSparseOutro, 11.0, 0.98);
            AddNote(verifiedSparseOutro, 14.0, 0.98);
            AddNote(verifiedSparseOutro, 17.0, 0.98);
            AddNote(verifiedSparseOutro, 20.0, 0.98);
            AddNote(verifiedSparseOutro, 22.0, 0.98);

            GuitarTranscriptionRefinementSummary verifiedSummary =
                new GuitarTranscriptionVerificationService()
                    .RefineDraft(verifiedSparseOutro);

            return rejectedSummary.RemovedTrailingNoteCount == 6 &&
                rejectedSummary.RemovedNoteCount == 6 &&
                Math.Abs(rejectedDraft.DurationSeconds - 7.5) < 0.001 &&
                verifiedSummary.RemovedTrailingNoteCount == 0 &&
                verifiedSparseOutro.Notes.Count == 7 &&
                Math.Abs(verifiedSparseOutro.DurationSeconds - 40.0) <
                    0.001;
        }

        private static bool VerifyTimelineNormalization()
        {
            GuitarTabDraft draft = new()
            {
                DurationSeconds = 40.0
            };

            void AddNote(double start, int stringNumber)
            {
                draft.Notes.Add(new GuitarTabNoteDraft
                {
                    StartTimeSeconds = start,
                    PerformedStartTimeSeconds = start,
                    DurationSeconds = 0.30,
                    StringNumber = stringNumber,
                    Fret = 2,
                    Confidence = 0.95
                });
            }

            AddNote(1.0, 1);
            AddNote(4.0, 2);

            for (int onsetIndex = 0; onsetIndex < 6; onsetIndex++)
            {
                double start = 10.0 + onsetIndex * 0.5;
                AddNote(start, 2);
                AddNote(start, 4);
            }

            AddNote(20.0, 3);
            draft.Notes[^1].DurationSeconds = 1.0;
            AddNote(35.0, 1);

            GuitarTimelineNormalizationSummary summary =
                GuitarTranscriptionService.NormalizeMusicalTimeline(draft);

            return summary.RemovedLeadingNoteCount == 2 &&
                summary.RemovedTrailingNoteCount == 0 &&
                Math.Abs(summary.SourceOffsetSeconds - 8.0) < 0.001 &&
                Math.Abs(summary.RemovedTrailingSeconds - 2.7) < 0.001 &&
                Math.Abs(draft.SourceTimeOffsetSeconds - 8.0) < 0.001 &&
                Math.Abs(draft.DurationSeconds - 29.3) < 0.001 &&
                Math.Abs(
                    draft.Notes.Min(note => note.StartTimeSeconds) - 2.0) <
                    0.001 &&
                Math.Abs(
                    draft.Notes.Max(note =>
                        note.StartTimeSeconds + note.DurationSeconds) -
                    27.3) < 0.001;
        }

        private static GuitarTabDraft CreateVerificationDraft()
        {
            GuitarTabDraft draft = new()
            {
                Title = "Verification smoke",
                Tempo = 100,
                DurationSeconds = 4.0,
                TempoConfidence = 0.99
            };

            (double Start, int String, int Fret)[] notes =
            {
                (2.00, 5, 0),
                (2.60, 4, 2),
                (3.20, 3, 2)
            };

            foreach ((double start, int stringNumber, int fret) in notes)
            {
                draft.Notes.Add(
                    new GuitarTabNoteDraft
                    {
                        StartTimeSeconds = start,
                        PerformedStartTimeSeconds = start,
                        DurationSeconds = 0.42,
                        StringNumber = stringNumber,
                        Fret = fret,
                        Confidence = 0.999,
                        TimingConfidence = 0.999,
                        StartsWithStrongAttack = true,
                        PickAttackStrength = 1.0,
                        MaximumPitchOffsetCents = 0.0,
                        MinimumPitchOffsetCents = 0.0
                    });
            }

            return draft;
        }

        private static float[] RenderPickedGuitarTestSignal(
            IReadOnlyList<double> onsets,
            int sampleRate,
            double durationSeconds)
        {
            float[] samples = new float[
                (int)Math.Ceiling(durationSeconds * sampleRate)];

            for (int noteIndex = 0;
                 noteIndex < onsets.Count;
                 noteIndex++)
            {
                double frequency = 110.0 * Math.Pow(
                    2.0,
                    (noteIndex % 8) / 12.0);

                int startSample = (int)Math.Round(
                    onsets[noteIndex] * sampleRate);

                int noteSampleCount = (int)Math.Round(
                    0.13 * sampleRate);

                for (int index = 0; index < noteSampleCount; index++)
                {
                    int destination = startSample + index;

                    if (destination >= samples.Length)
                    {
                        break;
                    }

                    double time = index / (double)sampleRate;
                    double attack = 1.0 - Math.Exp(-time * 900.0);
                    double decay = Math.Exp(-time * 12.0);
                    double waveform =
                        Math.Sin(2.0 * Math.PI * frequency * time) +
                        Math.Sin(4.0 * Math.PI * frequency * time) * 0.34 +
                        Math.Sin(6.0 * Math.PI * frequency * time) * 0.14;

                    samples[destination] += (float)(
                        waveform * attack * decay * 0.24);
                }
            }

            return samples;
        }
    }

    internal sealed record GuitarTranscriptionRegressionReport(
        bool Passed,
        int EstimatedTempo,
        int DetectedOnsetCount,
        int AlignedOnsetCount,
        double MeanOnsetErrorMilliseconds,
        bool StraightQuantizationPassed,
        bool TripletQuantizationPassed,
        bool PreserveTimingPassed,
        double StraightTimingErrorSeconds,
        double TripletTimingErrorSeconds,
        string TripletGridName,
        bool VerificationPassed,
        double WholeSongConfidence,
        double MinimumNoteConfidence,
        double MinimumSilenceConfidence,
        bool ExportStartsAtFirstNote,
        bool WrongPitchRejected,
        bool MissingNoteRejected,
        bool RefinementPassed,
        bool HybridRecoveryPassed,
        bool TimelineNormalizationPassed,
        bool RepeatedPitchChainPassed,
        bool PitchCorrectionPassed,
        string MinimumNoteBreakdown);
}
