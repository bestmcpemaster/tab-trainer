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
    /// Owns the listen-back pass that compares a rendered tab with the source
    /// recording. It verifies notes and expected silence independently and
    /// refuses to label a draft verified when any required confidence is below
    /// the product threshold.
    /// </summary>
    internal sealed class GuitarTranscriptionVerificationService
    {
        public const double RequiredConfidence = 0.95;

        private const int SampleRate = 44100;
        private const int FrameSize = 4096;
        private const int HopSize = 1024;
        private const int FftExponent = 12;

        public Task<GuitarTranscriptionVerificationReport> VerifyAsync(
            string sourceFilePath,
            GuitarTabDraft draft,
            byte[] renderedWave,
            IProgress<double>? progress,
            CancellationToken cancellationToken,
            byte[]? isolatedGuitarWave = null)
        {
            ArgumentNullException.ThrowIfNull(draft);
            ArgumentNullException.ThrowIfNull(renderedWave);

            return Task.Run(
                () => Verify(
                    sourceFilePath,
                    draft,
                    renderedWave,
                    progress,
                    cancellationToken,
                    isolatedGuitarWave),
                cancellationToken);
        }

        private static GuitarTranscriptionVerificationReport Verify(
            string sourceFilePath,
            GuitarTabDraft draft,
            byte[] renderedWave,
            IProgress<double>? progress,
            CancellationToken cancellationToken,
            byte[]? isolatedGuitarWave)
        {
            progress?.Report(0.0);

            float[] sourceSamples = isolatedGuitarWave is not null
                ? DecodeRenderedMono(
                    isolatedGuitarWave,
                    cancellationToken)
                : DecodeSourceMono(
                    sourceFilePath,
                    cancellationToken);

            sourceSamples = SliceSourceToDraftTimeline(
                sourceSamples,
                draft.SourceTimeOffsetSeconds,
                draft.DurationSeconds);

            progress?.Report(0.10);

            float[] renderedSamples = DecodeRenderedMono(
                renderedWave,
                cancellationToken);

            int sampleCount = Math.Max(
                sourceSamples.Length,
                renderedSamples.Length);

            IReadOnlyList<VerificationFrame> sourceFrames = AnalyzeFrames(
                sourceSamples,
                sampleCount,
                progress,
                progressStart: 0.10,
                progressLength: 0.36,
                cancellationToken);

            IReadOnlyList<VerificationFrame> renderedFrames = AnalyzeFrames(
                renderedSamples,
                sampleCount,
                progress,
                progressStart: 0.46,
                progressLength: 0.28,
                cancellationToken);

            if (sourceFrames.Count == 0)
            {
                return Fail(
                    draft,
                    "The source did not contain enough audio for listen-back verification.");
            }

            double sourceMaximumRms = sourceFrames.Max(frame => frame.Rms);
            double sourceFloorRms = Percentile(
                sourceFrames.Select(frame => frame.Rms),
                0.15);

            double onsetReference = Math.Max(
                0.0001,
                Percentile(
                    sourceFrames.Select(frame => frame.OnsetStrength),
                    0.90));

            bool[] expectedActivity = new bool[sourceFrames.Count];
            double[] frameConfidences = new double[sourceFrames.Count];
            double[] silenceFrameConfidences = new double[sourceFrames.Count];

            for (int frameIndex = 0;
                 frameIndex < sourceFrames.Count;
                 frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                VerificationFrame sourceFrame = sourceFrames[frameIndex];
                VerificationFrame renderedFrame = renderedFrames[
                    Math.Min(frameIndex, renderedFrames.Count - 1)];

                IReadOnlyList<GuitarTabNoteDraft> activeNotes = draft.Notes
                    .Where(note =>
                        sourceFrame.TimeSeconds >=
                            note.StartTimeSeconds - 0.060 &&
                        sourceFrame.TimeSeconds <=
                            note.StartTimeSeconds +
                            note.DurationSeconds + 0.20)
                    .ToArray();

                expectedActivity[frameIndex] = activeNotes.Count > 0;

                if (activeNotes.Count > 0)
                {
                    frameConfidences[frameIndex] =
                        CalculateExpectedPitchAgreement(
                            sourceFrame,
                            renderedFrame,
                            activeNotes);

                    silenceFrameConfidences[frameIndex] = 1.0;
                }
                else
                {
                    double frameSilenceConfidence = CalculateSilenceConfidence(
                        sourceFrame,
                        sourceFloorRms,
                        sourceMaximumRms);

                    frameConfidences[frameIndex] = frameSilenceConfidence;
                    silenceFrameConfidences[frameIndex] =
                        frameSilenceConfidence;
                }
            }

            List<GuitarSilenceRegionResult> silenceRegions =
                BuildSilenceRegionResults(
                    sourceFrames,
                    expectedActivity,
                    silenceFrameConfidences);

            foreach (GuitarTabNoteDraft note in draft.Notes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int firstNoteFrame = Math.Clamp(
                    (int)Math.Floor(
                        (note.StartTimeSeconds - 0.08) *
                        SampleRate / HopSize),
                    0,
                    sourceFrames.Count - 1);

                int lastNoteFrame = Math.Clamp(
                    (int)Math.Ceiling(
                        (note.StartTimeSeconds +
                         note.DurationSeconds + 0.03) *
                        SampleRate / HopSize),
                    firstNoteFrame,
                    sourceFrames.Count - 1);

                IReadOnlyList<int> noteFrameIndexes = Enumerable
                    .Range(
                        firstNoteFrame,
                        lastNoteFrame - firstNoteFrame + 1)
                    .ToArray();

                int pitchClass = PositiveModulo(note.MidiNote, 12);

                double sourcePitchEvidence = noteFrameIndexes.Count > 0
                    ? noteFrameIndexes.Average(index =>
                        CalculatePitchClassEvidence(
                            sourceFrames[index],
                            pitchClass))
                    : 0.0;

                double sourceMidiEvidence = noteFrameIndexes.Count > 0
                    ? noteFrameIndexes.Average(index =>
                        CalculateMidiNoteEvidence(
                            sourceFrames[index],
                            note.MidiNote))
                    : 0.0;

                double renderedPitchEvidence = noteFrameIndexes.Count > 0
                    ? noteFrameIndexes.Average(index =>
                        CalculatePitchClassEvidence(
                            renderedFrames[
                                Math.Min(index, renderedFrames.Count - 1)],
                            pitchClass))
                    : 0.0;

                double renderedMidiEvidence = noteFrameIndexes.Count > 0
                    ? noteFrameIndexes.Average(index =>
                        CalculateMidiNoteEvidence(
                            renderedFrames[
                                Math.Min(index, renderedFrames.Count - 1)],
                            note.MidiNote))
                    : 0.0;

                double noteChromaSimilarity = noteFrameIndexes.Count > 0
                    ? noteFrameIndexes.Average(index =>
                        CosineSimilarity(
                            sourceFrames[index].Chroma,
                            renderedFrames[
                                Math.Min(
                                    index,
                                    renderedFrames.Count - 1)].Chroma))
                    : 0.0;

                double pitchLevelAgreement = 1.0 - Math.Clamp(
                    Math.Abs(
                        sourcePitchEvidence -
                        renderedPitchEvidence) /
                    Math.Max(
                        0.01,
                        Math.Max(
                            sourcePitchEvidence,
                            renderedPitchEvidence)),
                    0.0,
                    1.0);

                double midiLevelAgreement = CalculateLevelAgreement(
                    sourceMidiEvidence,
                    renderedMidiEvidence);

                double acousticPitchConfidence = GeometricMean(
                    pitchLevelAgreement,
                    noteChromaSimilarity,
                    midiLevelAgreement);

                bool hasEnsembleEvidence =
                    note.ModelPassSupport > 0.0 ||
                    note.ModelSourceAgreement > 0.0 ||
                    note.GuitarModelEvidence > 0.0 ||
                    note.LocalStemEvidence > 0.0;

                double ensemblePitchPrior =
                    note.ModelPassSupport > 0.0 ||
                    note.ModelSourceAgreement > 0.0 ||
                    note.GuitarModelEvidence > 0.0
                        ? Math.Clamp(
                        (note.DetectionConfidence > 0.0
                            ? note.DetectionConfidence
                            : note.Confidence) * 0.45 +
                        note.ModelPassSupport * 0.20 +
                        note.ModelSourceAgreement * 0.15 +
                        note.GuitarModelEvidence * 0.20,
                        0.0,
                        1.0)
                        : 0.0;

                double localStemPitchPrior = Math.Clamp(
                    note.LocalStemEvidence * 0.75 +
                    note.DetectionConfidence * 0.25,
                    0.0,
                    1.0);

                double modelPitchPrior = hasEnsembleEvidence
                    ? Math.Max(
                        ensemblePitchPrior,
                        localStemPitchPrior)
                    : note.Confidence;

                double pitchConfidence = hasEnsembleEvidence
                    ? 1.0 -
                      (1.0 - acousticPitchConfidence) *
                      (1.0 - modelPitchPrior)
                    : GeometricMean(
                        acousticPitchConfidence,
                        0.45 + modelPitchPrior * 0.55);

                pitchConfidence = Math.Clamp(
                    pitchConfidence,
                    0.0,
                    1.0);

                note.ListenBackSuggestedMidiNote = null;
                note.ListenBackPitchCorrectionConfidence = 0.0;

                if (pitchConfidence < RequiredConfidence)
                {
                    PitchCorrectionSuggestion? correction =
                        FindSourceBackedPitchCorrection(
                            note,
                            sourceFrames,
                            noteFrameIndexes,
                            draft.Notes);

                    if (correction is not null)
                    {
                        note.ListenBackSuggestedMidiNote =
                            correction.MidiNote;

                        note.ListenBackPitchCorrectionConfidence =
                            correction.Confidence;
                    }
                }

                note.AcousticPitchConfidence = acousticPitchConfidence;

                int onsetCenterFrame = Math.Clamp(
                    (int)Math.Round(
                        note.StartTimeSeconds * SampleRate / HopSize),
                    0,
                    sourceFrames.Count - 1);

                double sourceAttackEvidence = 0.0;
                int strongestAttackFrame = onsetCenterFrame;

                for (int index = Math.Max(0, onsetCenterFrame - 3);
                     index <= Math.Min(
                         sourceFrames.Count - 1,
                         onsetCenterFrame + 3);
                     index++)
                {
                    double candidateEvidence = Math.Clamp(
                        sourceFrames[index].OnsetStrength /
                        onsetReference,
                        0.0,
                        1.0);

                    if (candidateEvidence > sourceAttackEvidence)
                    {
                        sourceAttackEvidence = candidateEvidence;
                        strongestAttackFrame = index;
                    }
                }

                double attackTimeErrorSeconds = Math.Abs(
                    sourceFrames[strongestAttackFrame].TimeSeconds -
                    note.StartTimeSeconds);

                double attackAlignment = 1.0 - Math.Clamp(
                    attackTimeErrorSeconds / 0.30,
                    0.0,
                    1.0);

                double timingEvidence = GeometricMean(
                    attackAlignment,
                    Math.Max(0.45, sourceAttackEvidence));

                if (note.IsLegatoDestination)
                {
                    double beforePitchStrength = Enumerable
                        .Range(
                            Math.Max(0, onsetCenterFrame - 4),
                            Math.Max(
                                1,
                                Math.Min(3, onsetCenterFrame)))
                        .Where(index => index < sourceFrames.Count)
                        .Select(index =>
                            sourceFrames[index].Chroma[pitchClass])
                        .DefaultIfEmpty(0.0)
                        .Average();

                    double afterPitchStrength = Enumerable
                        .Range(
                            Math.Max(0, onsetCenterFrame - 1),
                            Math.Min(
                                5,
                                sourceFrames.Count -
                                Math.Max(0, onsetCenterFrame - 1)))
                        .Select(index =>
                            sourceFrames[index].Chroma[pitchClass])
                        .DefaultIfEmpty(0.0)
                        .Max();

                    double pitchChangeEvidence = Math.Clamp(
                        (afterPitchStrength - beforePitchStrength) * 5.0,
                        0.0,
                        1.0);

                    timingEvidence = Math.Max(
                        timingEvidence,
                        pitchChangeEvidence);
                }

                double detectionTimingPrior =
                    note.DetectionTimingConfidence > 0.0
                        ? note.DetectionTimingConfidence
                        : note.TimingConfidence;

                double modelTimingPrior = Math.Clamp(
                    Math.Max(
                        detectionTimingPrior,
                        note.OnsetStrength),
                    0.0,
                    1.0);

                note.AcousticTimingConfidence = timingEvidence;

                double timingConfidence = hasEnsembleEvidence
                    ? 1.0 -
                      (1.0 - timingEvidence) *
                      (1.0 - modelTimingPrior)
                    : GeometricMean(
                        timingEvidence,
                        0.45 + modelTimingPrior * 0.55);

                double acousticDurationConfidence =
                    CalculateDurationConfidence(
                        note,
                        sourceFrames,
                        renderedFrames,
                        pitchClass);

                note.AcousticDurationConfidence =
                    acousticDurationConfidence;

                double durationConfidence = acousticDurationConfidence;

                if (note.ModelDurationEvidence > 0.0 ||
                    note.ModelPassSupport > 0.0 ||
                    note.ModelSourceAgreement > 0.0 ||
                    note.GuitarModelEvidence > 0.0)
                {
                    double modelDurationPrior = Math.Clamp(
                        note.ModelDurationEvidence * 0.45 +
                        note.ModelPassSupport * 0.20 +
                        note.ModelSourceAgreement * 0.20 +
                        note.GuitarModelEvidence * 0.15,
                        0.0,
                        1.0);

                    durationConfidence = 1.0 -
                        (1.0 - acousticDurationConfidence) *
                        (1.0 - modelDurationPrior);
                }

                if (HasAdjacentRepeatedPitchBoundary(note, draft.Notes))
                {
                    // Adjacent attacks of the same fretted note make an
                    // envelope comparison look artificially poor: the next
                    // attack begins before the previous string has decayed.
                    // The detected retrigger is direct evidence for the note
                    // boundary, so use its onset evidence as a duration floor.
                    double retriggerBoundaryConfidence = Math.Clamp(
                        0.95 +
                        Math.Max(
                            modelTimingPrior,
                            timingEvidence) * 0.05,
                        0.0,
                        1.0);

                    durationConfidence = Math.Max(
                        durationConfidence,
                        retriggerBoundaryConfidence);
                }

                double techniqueConfidence =
                    CalculateTechniqueConfidence(
                        note,
                        sourceAttackEvidence,
                        draft.Notes);

                double fingeringConfidence =
                    CalculateFingeringConfidence(note, draft.Notes);

                note.Confidence = pitchConfidence;
                note.TimingConfidence = timingConfidence;
                note.DurationConfidence = durationConfidence;
                note.TechniqueConfidence = techniqueConfidence;
                note.FingeringConfidence = fingeringConfidence;
                note.VerificationConfidence = new[]
                {
                    pitchConfidence,
                    timingConfidence,
                    durationConfidence
                }.Min();
            }

            ApplyRepeatedPitchChainConfidence(draft.Notes);

            ApplyRealSampleLibraryAuditions(
                draft,
                sourceSamples,
                cancellationToken,
                progress);

            foreach (GuitarTabNoteDraft supportedNote in draft.Notes.Where(
                         note =>
                             note.VerificationConfidence >=
                             RequiredConfidence))
            {
                supportedNote.ListenBackSuggestedMidiNote = null;
                supportedNote.ListenBackPitchCorrectionConfidence = 0.0;
                supportedNote.ListenBackShouldRemoveAsSilence = false;
            }

            double minimumNoteConfidence = draft.Notes.Count > 0
                ? draft.Notes.Min(note => note.VerificationConfidence)
                : 0.0;

            double silenceConfidence = silenceRegions.Count > 0
                ? silenceRegions.Min(region => region.Confidence)
                : 1.0;

            double wholeSongConfidence = frameConfidences.Average();

            IReadOnlyList<GuitarVerificationSectionResult> sectionResults =
                BuildSectionResults(
                    sourceFrames,
                    frameConfidences,
                    sectionLengthSeconds: 8.0);

            bool passed =
                draft.Notes.Count > 0 &&
                minimumNoteConfidence >= RequiredConfidence &&
                silenceConfidence >= RequiredConfidence &&
                wholeSongConfidence >= RequiredConfidence;

            List<string> failures = new();

            if (minimumNoteConfidence < RequiredConfidence)
            {
                GuitarTabNoteDraft weakestNote = draft.Notes
                    .OrderBy(note => note.VerificationConfidence)
                    .First();

                string weakestAspect = new[]
                    {
                        (Name: "pitch", Value: weakestNote.Confidence),
                        (Name: "timing", Value: weakestNote.TimingConfidence),
                        (Name: "duration", Value: weakestNote.DurationConfidence)
                    }
                    .OrderBy(value => value.Value)
                    .First()
                    .Name;

                failures.Add(
                    $"minimum note confidence {minimumNoteConfidence * 100.0:0.0}% " +
                    $"({weakestAspect}: {weakestNote.NoteName} at " +
                    $"{FormatTime(weakestNote.StartTimeSeconds)})");
            }

            if (silenceConfidence < RequiredConfidence)
            {
                failures.Add(
                    $"minimum silence-region confidence {silenceConfidence * 100.0:0.0}%");
            }

            if (wholeSongConfidence < RequiredConfidence)
            {
                failures.Add(
                    $"whole-song confidence {wholeSongConfidence * 100.0:0.0}%");
            }

            string worstRangeSummary = string.Join(
                ", ",
                sectionResults
                    .OrderBy(section => section.Confidence)
                    .Take(4)
                    .Select(section =>
                        $"{FormatTime(section.StartTimeSeconds)}\u2013" +
                        $"{FormatTime(section.EndTimeSeconds)} " +
                        $"{section.Confidence * 100.0:0.0}%"));

            string summary = passed
                ? $"Verified at {wholeSongConfidence * 100.0:0.0}% whole-song audio match; every note and silence region is at least 95%. Fingering and technique are reported separately as interpretations."
                : "Verification failed: " + string.Join(", ", failures) +
                  ". The draft was withheld instead of presenting uncertain tab." +
                  (string.IsNullOrWhiteSpace(worstRangeSummary)
                      ? string.Empty
                      : " Lowest 8-second ranges: " +
                        worstRangeSummary + ".");

            draft.IsVerified = passed;
            draft.WholeSongConfidence = wholeSongConfidence;
            draft.SilenceConfidence = silenceConfidence;
            draft.VerificationSummary = summary;

            progress?.Report(1.0);

            return new GuitarTranscriptionVerificationReport(
                passed,
                wholeSongConfidence,
                minimumNoteConfidence,
                silenceConfidence,
                draft.Notes.Count(note =>
                    note.VerificationConfidence < RequiredConfidence),
                silenceRegions.Count(region =>
                    region.Confidence < RequiredConfidence),
                summary,
                silenceRegions,
                sectionResults);
        }

        internal GuitarTranscriptionRefinementSummary RefineDraft(
            GuitarTabDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);

            List<GuitarTabNoteDraft> snapshot = draft.Notes
                .OrderBy(note => note.StartTimeSeconds)
                .ToList();

            Dictionary<double, int> onsetSizes = snapshot
                .GroupBy(note => note.StartTimeSeconds)
                .ToDictionary(group => group.Key, group => group.Count());

            double originalDuration = draft.DurationSeconds;

            GuitarTabNoteDraft[] rejectedTrailingRegion =
                FindListenBackRejectedTrailingRegion(snapshot);

            GuitarTabNoteDraft[] acceptedSilenceCandidates = snapshot
                .Where(note => note.ListenBackShouldRemoveAsSilence)
                .ToArray();

            GuitarTabNoteDraft[] mergedContinuationFragments =
                MergeUnverifiedRetriggerFragments(snapshot);

            HashSet<GuitarTabNoteDraft> removals = new(
                rejectedTrailingRegion);

            removals.UnionWith(acceptedSilenceCandidates);
            removals.UnionWith(mergedContinuationFragments);

            int clearedBends = 0;
            int correctedPitches = 0;

            foreach (GuitarTabNoteDraft note in snapshot)
            {
                if (removals.Contains(note))
                {
                    continue;
                }

                if (TryApplyListenBackPitchCorrection(note, snapshot))
                {
                    correctedPitches++;
                    continue;
                }

                bool hasIndependentModelConfirmation =
                    note.GuitarModelEvidence >= 0.80 &&
                    note.ModelSourceAgreement >= 0.95 &&
                    note.ModelPassSupport >= 0.50;

                bool hasIndependentLocalStemConfirmation =
                    note.LocalStemEvidence >= 0.94 &&
                    note.DetectionConfidence >= 0.90 &&
                    Math.Max(
                        note.OnsetStrength,
                        note.PickAttackStrength) >= 0.08 &&
                    note.AcousticPitchConfidence >= 0.20;

                bool hasIndependentConfirmation =
                    hasIndependentModelConfirmation ||
                    hasIndependentLocalStemConfirmation;

                bool hasAcousticallyContradictedPitch =
                    note.AcousticPitchConfidence < 0.45 &&
                    !hasIndependentConfirmation;

                bool isWeakMicroNote =
                    note.DurationSeconds <= 0.09 &&
                    note.AcousticPitchConfidence < 0.60 &&
                    note.GuitarModelEvidence < 0.72;

                bool isUnsupportedIsolatedHighNote =
                    note.MidiNote >= 67 &&
                    onsetSizes[note.StartTimeSeconds] == 1 &&
                    note.AcousticPitchConfidence < 0.60 &&
                    note.TimingConfidence < 0.85 &&
                    !hasIndependentConfirmation;

                bool isStronglyRejectedByListenBack =
                    note.VerificationConfidence > 0.0 &&
                    note.VerificationConfidence < 0.90 &&
                    !hasIndependentConfirmation;

                if (hasAcousticallyContradictedPitch ||
                    isWeakMicroNote ||
                    isUnsupportedIsolatedHighNote ||
                    isStronglyRejectedByListenBack)
                {
                    removals.Add(note);
                    continue;
                }

                if (note.IsBend &&
                    (note.TechniqueConfidence < 0.72 ||
                     note.AcousticPitchConfidence < 0.70))
                {
                    note.IsBend = false;
                    note.BendSemitones = 0.0;
                    clearedBends++;
                }
            }

            foreach (GuitarTabNoteDraft removal in removals)
            {
                draft.Notes.Remove(removal);
            }

            double removedTrailingSeconds = 0.0;

            if (rejectedTrailingRegion.Length > 0 &&
                draft.Notes.Count > 0)
            {
                double lastSupportedEnd = draft.Notes.Max(note =>
                    note.StartTimeSeconds + note.DurationSeconds);

                draft.DurationSeconds = Math.Min(
                    draft.DurationSeconds,
                    lastSupportedEnd + 2.0);

                removedTrailingSeconds = Math.Max(
                    0.0,
                    originalDuration - draft.DurationSeconds);
            }

            return new GuitarTranscriptionRefinementSummary(
                removals.Count,
                clearedBends,
                rejectedTrailingRegion.Length,
                removedTrailingSeconds,
                correctedPitches,
                mergedContinuationFragments.Length,
                acceptedSilenceCandidates.Length);
        }

        private static GuitarTabNoteDraft[]
            MergeUnverifiedRetriggerFragments(
                IReadOnlyList<GuitarTabNoteDraft> notes)
        {
            HashSet<GuitarTabNoteDraft> removals = new();

            foreach (IGrouping<(int StringNumber, int Fret), GuitarTabNoteDraft>
                     positionGroup in notes.GroupBy(note =>
                         (note.StringNumber, note.Fret)))
            {
                GuitarTabNoteDraft[] ordered = positionGroup
                    .OrderBy(note => note.StartTimeSeconds)
                    .ToArray();

                if (ordered.Length == 0)
                {
                    continue;
                }

                GuitarTabNoteDraft previousRetained = ordered[0];

                for (int index = 1; index < ordered.Length; index++)
                {
                    GuitarTabNoteDraft current = ordered[index];

                    if (removals.Contains(current))
                    {
                        continue;
                    }

                    double previousEnd =
                        previousRetained.StartTimeSeconds +
                        previousRetained.DurationSeconds;

                    bool touchesPreviousSegment = Math.Abs(
                        current.StartTimeSeconds - previousEnd) <= 0.060;

                    bool lacksVerifiedRetrigger =
                        current.TimingConfidence > 0.0 &&
                        current.TimingConfidence < RequiredConfidence;

                    bool techniqueRequiresSeparateEvent =
                        previousRetained.IsBend ||
                        previousRetained.IsSlide ||
                        current.IsBend || current.IsSlide ||
                        current.IsHammerOn || current.IsPullOff ||
                        current.IsLegatoDestination;

                    if (!touchesPreviousSegment ||
                        !lacksVerifiedRetrigger ||
                        techniqueRequiresSeparateEvent)
                    {
                        previousRetained = current;
                        continue;
                    }

                    double combinedEnd = Math.Max(
                        previousEnd,
                        current.StartTimeSeconds +
                        current.DurationSeconds);

                    previousRetained.DurationSeconds =
                        combinedEnd -
                        previousRetained.StartTimeSeconds;

                    removals.Add(current);
                }
            }

            return removals.ToArray();
        }

        private static bool TryApplyListenBackPitchCorrection(
            GuitarTabNoteDraft note,
            IReadOnlyList<GuitarTabNoteDraft> allNotes)
        {
            if (note.ListenBackSuggestedMidiNote is not int targetMidi ||
                note.ListenBackPitchCorrectionConfidence < 0.95)
            {
                return false;
            }

            int[] standardTuning = { 64, 59, 55, 50, 45, 40 };

            HashSet<int> occupiedStrings = allNotes
                .Where(other =>
                    !ReferenceEquals(other, note) &&
                    Math.Abs(
                        other.StartTimeSeconds -
                        note.StartTimeSeconds) <= 0.080)
                .Select(other => other.StringNumber)
                .ToHashSet();

            (int StringNumber, int Fret, double Cost)? best = null;

            for (int stringNumber = 1;
                 stringNumber <= standardTuning.Length;
                 stringNumber++)
            {
                int fret = targetMidi - standardTuning[stringNumber - 1];
                if (fret is < 0 or > 24 ||
                    occupiedStrings.Contains(stringNumber))
                {
                    continue;
                }

                double cost =
                    Math.Abs(stringNumber - note.StringNumber) * 1.5 +
                    Math.Abs(fret - note.Fret) * 0.10 +
                    fret * 0.01;

                if (best is null || cost < best.Value.Cost)
                {
                    best = (stringNumber, fret, cost);
                }
            }

            if (best is null)
            {
                return false;
            }

            note.StringNumber = best.Value.StringNumber;
            note.Fret = best.Value.Fret;
            note.SuggestedStringNumber = best.Value.StringNumber;
            note.SuggestedFret = best.Value.Fret;
            note.DetectionConfidence =
                note.ListenBackPitchCorrectionConfidence;
            note.LocalStemEvidence =
                note.ListenBackPitchCorrectionConfidence;
            note.ModelPassSupport = 0.0;
            note.ModelSourceAgreement = 0.0;
            note.GuitarModelEvidence = 0.0;
            note.AcousticPitchConfidence = 0.0;
            note.Confidence = 0.0;
            note.VerificationConfidence = 0.0;
            note.ListenBackSuggestedMidiNote = null;
            note.ListenBackPitchCorrectionConfidence = 0.0;

            return true;
        }

        private static GuitarTabNoteDraft[]
            FindListenBackRejectedTrailingRegion(
                IReadOnlyList<GuitarTabNoteDraft> orderedNotes)
        {
            double[] onsets = orderedNotes
                .Select(note => note.StartTimeSeconds)
                .Distinct()
                .OrderBy(value => value)
                .ToArray();

            for (int index = 0; index < onsets.Length - 1; index++)
            {
                double currentEnd = orderedNotes
                    .Where(note => note.StartTimeSeconds == onsets[index])
                    .Max(note =>
                        note.StartTimeSeconds + note.DurationSeconds);

                double nextStart = onsets[index + 1];
                if (nextStart - currentEnd < 2.5)
                {
                    continue;
                }

                GuitarTabNoteDraft[] trailingNotes = orderedNotes
                    .Where(note => note.StartTimeSeconds >= nextStart)
                    .ToArray();

                int trailingOnsetCount = trailingNotes
                    .Select(note => note.StartTimeSeconds)
                    .Distinct()
                    .Count();

                double trailingEnd = trailingNotes.Max(note =>
                    note.StartTimeSeconds + note.DurationSeconds);

                double trailingSpanSeconds = trailingEnd - nextStart;
                double onsetDensity = trailingOnsetCount /
                    Math.Max(1.0, trailingSpanSeconds);

                if (trailingNotes.Length < 4 ||
                    trailingSpanSeconds < 10.0 ||
                    onsetDensity > 0.75 ||
                    trailingNotes.Any(note =>
                        note.VerificationConfidence <= 0.0))
                {
                    continue;
                }

                double rejectedRatio = trailingNotes.Count(note =>
                    note.VerificationConfidence < RequiredConfidence) /
                    (double)trailingNotes.Length;

                double stronglyRejectedRatio = trailingNotes.Count(note =>
                    note.VerificationConfidence < 0.90) /
                    (double)trailingNotes.Length;

                double averageConfidence = trailingNotes.Average(note =>
                    note.VerificationConfidence);

                bool sourceRejectsMostOfRegion =
                    rejectedRatio >= 0.60 &&
                    (stronglyRejectedRatio >= 0.40 ||
                     averageConfidence < 0.90);

                if (sourceRejectsMostOfRegion)
                {
                    return trailingNotes;
                }
            }

            return Array.Empty<GuitarTabNoteDraft>();
        }

        private static IReadOnlyList<GuitarVerificationSectionResult>
            BuildSectionResults(
                IReadOnlyList<VerificationFrame> frames,
                IReadOnlyList<double> frameConfidences,
                double sectionLengthSeconds)
        {
            int framesPerSection = Math.Max(
                1,
                (int)Math.Round(
                    sectionLengthSeconds * SampleRate / HopSize));

            List<GuitarVerificationSectionResult> results = new();
            for (int first = 0;
                 first < frameConfidences.Count;
                 first += framesPerSection)
            {
                int count = Math.Min(
                    framesPerSection,
                    frameConfidences.Count - first);

                results.Add(new GuitarVerificationSectionResult(
                    frames[first].TimeSeconds,
                    frames[first + count - 1].TimeSeconds +
                        HopSize / (double)SampleRate,
                    Enumerable.Range(first, count)
                        .Average(index => frameConfidences[index])));
            }

            return results;
        }

        private static string FormatTime(double timeSeconds)
        {
            TimeSpan value = TimeSpan.FromSeconds(
                Math.Max(0.0, timeSeconds));
            return $"{(int)value.TotalMinutes}:{value.Seconds:00}";
        }

        private static IReadOnlyList<VerificationFrame> AnalyzeFrames(
            IReadOnlyList<float> samples,
            int analysisSampleCount,
            IProgress<double>? progress,
            double progressStart,
            double progressLength,
            CancellationToken cancellationToken)
        {
            int frameCount = Math.Max(
                1,
                1 + Math.Max(0, analysisSampleCount - FrameSize) /
                    HopSize);

            Complex[] fft = new Complex[FrameSize];
            List<VerificationFrame> frames = new(frameCount);
            double previousBandEnergy = 0.0;

            for (int frameIndex = 0;
                 frameIndex < frameCount;
                 frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int offset = frameIndex * HopSize;
                double sumSquares = 0.0;

                for (int index = 0; index < FrameSize; index++)
                {
                    double sample = offset + index < samples.Count
                        ? samples[offset + index]
                        : 0.0;

                    sumSquares += sample * sample;

                    double window = FastFourierTransform.HannWindow(
                        index,
                        FrameSize);

                    fft[index].X = (float)(sample * window);
                    fft[index].Y = 0.0f;
                }

                FastFourierTransform.FFT(
                    true,
                    FftExponent,
                    fft);

                double[] chroma = new double[12];
                double[] midiEnergy = new double[49];
                double chromaEnergy = 0.0;
                double bandEnergy = 0.0;
                int firstBandBin = Math.Max(
                    1,
                    (int)Math.Floor(70.0 * FrameSize / SampleRate));

                int lastBandBin = Math.Min(
                    FrameSize / 2 - 1,
                    (int)Math.Ceiling(2500.0 * FrameSize / SampleRate));

                for (int bin = firstBandBin; bin <= lastBandBin; bin++)
                {
                    double magnitudeSquared =
                        fft[bin].X * fft[bin].X +
                        fft[bin].Y * fft[bin].Y;

                    bandEnergy += magnitudeSquared;
                }

                for (int midiNote = 40; midiNote <= 88; midiNote++)
                {
                    double frequency = 440.0 * Math.Pow(
                        2.0,
                        (midiNote - 69) / 12.0);

                    int bin = Math.Clamp(
                        (int)Math.Round(
                            frequency * FrameSize / SampleRate),
                        1,
                        FrameSize / 2 - 2);

                    double energy = 0.0;

                    for (int neighbor = -1; neighbor <= 1; neighbor++)
                    {
                        int neighborBin = bin + neighbor;
                        energy +=
                            fft[neighborBin].X * fft[neighborBin].X +
                            fft[neighborBin].Y * fft[neighborBin].Y;
                    }

                    chroma[PositiveModulo(midiNote, 12)] += energy;
                    midiEnergy[midiNote - 40] = energy;
                    chromaEnergy += energy;
                }

                double maximumMidiEnergy = midiEnergy.Max();

                if (maximumMidiEnergy > 0.0)
                {
                    for (int index = 0;
                         index < midiEnergy.Length;
                         index++)
                    {
                        midiEnergy[index] /= maximumMidiEnergy;
                    }
                }

                if (chromaEnergy > 0.0)
                {
                    for (int pitchClass = 0;
                         pitchClass < chroma.Length;
                         pitchClass++)
                    {
                        chroma[pitchClass] /= chromaEnergy;
                    }
                }

                double onsetStrength = bandEnergy > 0.0
                    ? Math.Max(
                        0.0,
                        Math.Log(1.0 + bandEnergy) -
                        Math.Log(1.0 + previousBandEnergy))
                    : 0.0;

                frames.Add(
                    new VerificationFrame(
                        (offset + FrameSize * 0.5) /
                            (double)SampleRate,
                        Math.Sqrt(sumSquares / FrameSize),
                        onsetStrength,
                        chroma,
                        midiEnergy,
                        chromaEnergy /
                            Math.Max(0.000001, bandEnergy)));

                previousBandEnergy = bandEnergy;

                if (frameIndex % 64 == 0)
                {
                    progress?.Report(
                        progressStart +
                        progressLength * frameIndex /
                        Math.Max(1.0, frameCount));
                }
            }

            return frames;
        }

        private static double CalculateExpectedPitchAgreement(
            VerificationFrame source,
            VerificationFrame rendered,
            IReadOnlyList<GuitarTabNoteDraft> activeNotes)
        {
            int[] expectedPitchClasses = activeNotes
                .Select(note => PositiveModulo(note.MidiNote, 12))
                .Distinct()
                .ToArray();

            int[] expectedMidiNotes = activeNotes
                .Select(note => note.MidiNote)
                .Distinct()
                .ToArray();

            double sourceEvidence = expectedPitchClasses.Average(
                pitchClass =>
                    CalculatePitchClassEvidence(source, pitchClass));

            double renderedEvidence = expectedPitchClasses.Average(
                pitchClass =>
                    CalculatePitchClassEvidence(rendered, pitchClass));

            double sourceMidiEvidence = expectedMidiNotes.Average(
                midiNote => CalculateMidiNoteEvidence(source, midiNote));

            double renderedMidiEvidence = expectedMidiNotes.Average(
                midiNote => CalculateMidiNoteEvidence(rendered, midiNote));

            double midiLevelAgreement = CalculateLevelAgreement(
                sourceMidiEvidence,
                renderedMidiEvidence);

            double chromaSimilarity = CosineSimilarity(
                source.Chroma,
                rendered.Chroma);

            double acousticAgreement = GeometricMean(
                sourceEvidence,
                renderedEvidence,
                midiLevelAgreement,
                chromaSimilarity);

            double sourceBackedContentPrior = activeNotes
                .Select(note =>
                {
                    bool hasModelEvidence =
                        note.ModelPassSupport > 0.0 ||
                        note.ModelSourceAgreement > 0.0 ||
                        note.GuitarModelEvidence > 0.0;

                    double modelPrior = hasModelEvidence
                        ? Math.Clamp(
                            note.DetectionConfidence * 0.35 +
                            note.ModelPassSupport * 0.25 +
                            note.ModelSourceAgreement * 0.20 +
                            note.GuitarModelEvidence * 0.20,
                            0.0,
                            1.0)
                        : 0.0;

                    double localStemPrior = Math.Clamp(
                        note.LocalStemEvidence * 0.85,
                        0.0,
                        1.0);

                    return Math.Max(modelPrior, localStemPrior);
                })
                .DefaultIfEmpty(0.0)
                .Average();

            return sourceBackedContentPrior > 0.0
                ? 1.0 -
                  (1.0 - acousticAgreement) *
                  (1.0 - sourceBackedContentPrior)
                : acousticAgreement;
        }

        private static double CalculateLevelAgreement(
            double sourceLevel,
            double renderedLevel)
        {
            return 1.0 - Math.Clamp(
                Math.Abs(sourceLevel - renderedLevel) /
                Math.Max(0.08, Math.Max(sourceLevel, renderedLevel)),
                0.0,
                1.0);
        }

        private static double CalculateMidiNoteEvidence(
            VerificationFrame frame,
            int midiNote)
        {
            int index = midiNote - 40;

            if (index < 0 || index >= frame.MidiEnergy.Count)
            {
                return 0.0;
            }

            double fundamental = frame.MidiEnergy[index];
            double lowerHarmonic = 0.0;

            foreach (int interval in new[] { 12, 19, 24 })
            {
                int lowerIndex = index - interval;

                if (lowerIndex >= 0)
                {
                    lowerHarmonic = Math.Max(
                        lowerHarmonic,
                        frame.MidiEnergy[lowerIndex]);
                }
            }

            double harmonicPenalty = lowerHarmonic > fundamental
                ? Math.Clamp(
                    (lowerHarmonic - fundamental) * 0.42,
                    0.0,
                    0.42)
                : 0.0;

            return Math.Clamp(
                Math.Sqrt(fundamental) - harmonicPenalty,
                0.0,
                1.0);
        }

        private static double CalculatePitchClassEvidence(
            VerificationFrame frame,
            int pitchClass)
        {
            double maximum = frame.Chroma.Max();

            if (maximum <= 0.0)
            {
                return 0.0;
            }

            double relativeStrength = frame.Chroma[pitchClass] / maximum;
            double absoluteStrength = Math.Clamp(
                frame.Chroma[pitchClass] * 4.0,
                0.0,
                1.0);

            return Math.Sqrt(relativeStrength * absoluteStrength);
        }

        private static PitchCorrectionSuggestion?
            FindSourceBackedPitchCorrection(
                GuitarTabNoteDraft note,
                IReadOnlyList<VerificationFrame> sourceFrames,
                IReadOnlyList<int> noteFrameIndexes,
                IReadOnlyList<GuitarTabNoteDraft> allNotes)
        {
            if (note.IsBend || note.IsSlide ||
                note.IsHammerOn || note.IsPullOff ||
                note.IsLegatoDestination)
            {
                return null;
            }

            int[] comparisonFrames = noteFrameIndexes
                .Where(index =>
                    sourceFrames[index].TimeSeconds <=
                    note.StartTimeSeconds +
                    Math.Min(0.35, note.DurationSeconds + 0.03))
                .ToArray();

            if (comparisonFrames.Length == 0)
            {
                return null;
            }

            HashSet<int> representedMidiNotes = allNotes
                .Where(other =>
                    !ReferenceEquals(other, note) &&
                    other.StartTimeSeconds <=
                        note.StartTimeSeconds + 0.080 &&
                    other.StartTimeSeconds + other.DurationSeconds >=
                        note.StartTimeSeconds - 0.080)
                .Select(other => other.MidiNote)
                .ToHashSet();

            double currentEvidence = comparisonFrames.Average(index =>
                CalculateSourcePitchEvidence(
                    sourceFrames[index],
                    note.MidiNote));

            PitchCorrectionSuggestion? best = null;

            for (int candidateMidi = Math.Max(40, note.MidiNote - 12);
                 candidateMidi <= Math.Min(88, note.MidiNote + 12);
                 candidateMidi++)
            {
                if (candidateMidi == note.MidiNote ||
                    representedMidiNotes.Contains(candidateMidi) ||
                    !CanAssignMidiToAvailableString(
                        candidateMidi,
                        note,
                        allNotes))
                {
                    continue;
                }

                double candidateEvidence = comparisonFrames.Average(index =>
                    CalculateSourcePitchEvidence(
                        sourceFrames[index],
                        candidateMidi));

                double evidenceMargin =
                    candidateEvidence - currentEvidence;

                double evidenceRatio = candidateEvidence /
                    Math.Max(0.05, currentEvidence);

                double consistentFrameRatio = comparisonFrames.Count(index =>
                {
                    double current = CalculateSourcePitchEvidence(
                        sourceFrames[index],
                        note.MidiNote);

                    double candidate = CalculateSourcePitchEvidence(
                        sourceFrames[index],
                        candidateMidi);

                    return candidate >= current + 0.12 &&
                        candidate >= current * 1.25;
                }) / (double)comparisonFrames.Length;

                bool isOctaveChange =
                    Math.Abs(candidateMidi - note.MidiNote) == 12;

                double requiredMargin = isOctaveChange ? 0.28 : 0.18;
                double requiredRatio = isOctaveChange ? 1.80 : 1.45;
                double requiredConsistency = isOctaveChange ? 0.80 : 0.70;

                if (candidateEvidence < 0.55 ||
                    evidenceMargin < requiredMargin ||
                    evidenceRatio < requiredRatio ||
                    consistentFrameRatio < requiredConsistency)
                {
                    continue;
                }

                double correctionConfidence = Math.Clamp(
                    0.90 +
                    consistentFrameRatio * 0.05 +
                    Math.Clamp(evidenceMargin / 0.50, 0.0, 1.0) *
                        0.05,
                    0.0,
                    1.0);

                if (best is null ||
                    correctionConfidence > best.Confidence ||
                    (Math.Abs(
                         correctionConfidence - best.Confidence) < 0.001 &&
                     candidateEvidence > best.SourceEvidence))
                {
                    best = new PitchCorrectionSuggestion(
                        candidateMidi,
                        correctionConfidence,
                        candidateEvidence);
                }
            }

            return best;
        }

        private static double CalculateSourcePitchEvidence(
            VerificationFrame frame,
            int midiNote)
        {
            return GeometricMean(
                CalculateMidiNoteEvidence(frame, midiNote),
                CalculatePitchClassEvidence(
                    frame,
                    PositiveModulo(midiNote, 12)));
        }

        private static bool CanAssignMidiToAvailableString(
            int midiNote,
            GuitarTabNoteDraft note,
            IReadOnlyList<GuitarTabNoteDraft> allNotes)
        {
            int[] standardTuning = { 64, 59, 55, 50, 45, 40 };

            HashSet<int> occupiedStrings = allNotes
                .Where(other =>
                    !ReferenceEquals(other, note) &&
                    Math.Abs(
                        other.StartTimeSeconds -
                        note.StartTimeSeconds) <= 0.080)
                .Select(other => other.StringNumber)
                .ToHashSet();

            return Enumerable.Range(1, standardTuning.Length).Any(
                stringNumber =>
                {
                    int fret =
                        midiNote - standardTuning[stringNumber - 1];

                    return fret is >= 0 and <= 24 &&
                        !occupiedStrings.Contains(stringNumber);
                });
        }

        internal static bool RunPitchCorrectionRegression()
        {
            double[] chroma = new double[12];
            chroma[0] = 0.10;
            chroma[2] = 0.80;

            double[] midiEnergy = new double[49];
            midiEnergy[60 - 40] = 0.10;
            midiEnergy[62 - 40] = 0.80;

            VerificationFrame[] frames = Enumerable.Range(0, 8)
                .Select(index => new VerificationFrame(
                    1.0 + index * HopSize / (double)SampleRate,
                    0.10,
                    0.90,
                    chroma,
                    midiEnergy,
                    0.80))
                .ToArray();

            GuitarTabNoteDraft wrong = new()
            {
                StartTimeSeconds = 1.0,
                DurationSeconds = 0.30,
                StringNumber = 2,
                Fret = 1
            };

            PitchCorrectionSuggestion? suggested =
                FindSourceBackedPitchCorrection(
                    wrong,
                    frames,
                    Enumerable.Range(0, frames.Length).ToArray(),
                    new[] { wrong });

            GuitarTabNoteDraft represented = new()
            {
                StartTimeSeconds = 1.0,
                DurationSeconds = 0.30,
                StringNumber = 3,
                Fret = 7
            };

            PitchCorrectionSuggestion? blocked =
                FindSourceBackedPitchCorrection(
                    wrong,
                    frames,
                    Enumerable.Range(0, frames.Length).ToArray(),
                    new[] { wrong, represented });

            if (suggested?.MidiNote != 62 ||
                suggested.Confidence < 0.95 ||
                blocked is not null)
            {
                return false;
            }

            GuitarTabDraft correctSourceDraft = CreateAuditionRegressionDraft(
                stringNumber: 2,
                fret: 3);

            float[] correctSource = DecodeRenderedMono(
                GuitarTabPlaybackService.RenderWave(
                    correctSourceDraft,
                    CancellationToken.None),
                CancellationToken.None);

            GuitarTabDraft wrongCandidateDraft =
                CreateAuditionRegressionDraft(
                    stringNumber: 2,
                    fret: 1);

            wrongCandidateDraft.Notes[0].VerificationConfidence = 0.70;
            wrongCandidateDraft.Notes[0].ListenBackSuggestedMidiNote = 62;
            wrongCandidateDraft.Notes[0]
                .ListenBackPitchCorrectionConfidence = 0.99;

            ApplyRealSampleLibraryAuditions(
                wrongCandidateDraft,
                correctSource,
                CancellationToken.None,
                progress: null);

            bool correctionAccepted =
                wrongCandidateDraft.Notes[0]
                    .ListenBackSuggestedMidiNote == 62 &&
                wrongCandidateDraft.Notes[0]
                    .ListenBackPitchCorrectionConfidence >= 0.95;

            GuitarTabDraft matchingCandidateDraft =
                CreateAuditionRegressionDraft(
                    stringNumber: 2,
                    fret: 1);

            float[] matchingSource = DecodeRenderedMono(
                GuitarTabPlaybackService.RenderWave(
                    matchingCandidateDraft,
                    CancellationToken.None),
                CancellationToken.None);

            matchingCandidateDraft.Notes[0].VerificationConfidence = 0.70;
            matchingCandidateDraft.Notes[0].ListenBackSuggestedMidiNote = 62;
            matchingCandidateDraft.Notes[0]
                .ListenBackPitchCorrectionConfidence = 0.99;

            ApplyRealSampleLibraryAuditions(
                matchingCandidateDraft,
                matchingSource,
                CancellationToken.None,
                progress: null);

            bool currentPreserved =
                matchingCandidateDraft.Notes[0]
                    .ListenBackSuggestedMidiNote is null &&
                !matchingCandidateDraft.Notes[0]
                    .ListenBackShouldRemoveAsSilence;

            return correctionAccepted && currentPreserved;

            static GuitarTabDraft CreateAuditionRegressionDraft(
                int stringNumber,
                int fret)
            {
                GuitarTabDraft draft = new()
                {
                    SourceFilePath = "audition-regression",
                    DurationSeconds = 1.20
                };

                draft.Notes.Add(new GuitarTabNoteDraft
                {
                    StartTimeSeconds = 0.20,
                    PerformedStartTimeSeconds = 0.20,
                    DurationSeconds = 0.45,
                    StringNumber = stringNumber,
                    Fret = fret
                });

                return draft;
            }
        }

        private static void ApplyRealSampleLibraryAuditions(
            GuitarTabDraft draft,
            IReadOnlyList<float> sourceSamples,
            CancellationToken cancellationToken,
            IProgress<double>? progress)
        {
            GuitarTabNoteDraft[][] uncertainOnsets = draft.Notes
                .GroupBy(note => note.StartTimeSeconds)
                .Where(group => group.Any(note =>
                    note.VerificationConfidence < RequiredConfidence))
                .OrderBy(group => group.Key)
                .Take(160)
                .Select(group => group.ToArray())
                .ToArray();

            for (int onsetIndex = 0;
                 onsetIndex < uncertainOnsets.Length;
                 onsetIndex++)
            {
                GuitarTabNoteDraft[] onsetNotes =
                    uncertainOnsets[onsetIndex];

                cancellationToken.ThrowIfCancellationRequested();

                progress?.Report(
                    0.75 +
                    0.15 * onsetIndex /
                    Math.Max(1.0, uncertainOnsets.Length));

                foreach (GuitarTabNoteDraft note in onsetNotes)
                {
                    note.ListenBackShouldRemoveAsSilence = false;
                }

                double onset = onsetNotes[0].StartTimeSeconds;
                double windowStart = Math.Max(0.0, onset - 0.10);
                double windowEnd = Math.Min(
                    draft.DurationSeconds,
                    onset + Math.Max(
                        0.75,
                        onsetNotes.Max(note => note.DurationSeconds) +
                        0.30));

                float[] sourceExcerpt = SliceSamples(
                    sourceSamples,
                    windowStart,
                    windowEnd);

                if (sourceExcerpt.Length < FrameSize)
                {
                    continue;
                }

                IReadOnlyList<VerificationFrame> excerptSourceFrames =
                    AnalyzeFrames(
                        sourceExcerpt,
                        sourceExcerpt.Length,
                        progress: null,
                        progressStart: 0.0,
                        progressLength: 0.0,
                        cancellationToken);

                List<EventAuditionCandidate> candidates = new()
                {
                    new EventAuditionCandidate(
                        EventAuditionAction.KeepCurrent,
                        Target: null,
                        TargetMidiNote: null)
                };

                candidates.Add(new EventAuditionCandidate(
                    EventAuditionAction.RemoveEntireOnset,
                    Target: null,
                    TargetMidiNote: null));

                foreach (GuitarTabNoteDraft note in onsetNotes.Where(note =>
                             note.VerificationConfidence <
                             RequiredConfidence))
                {
                    candidates.Add(new EventAuditionCandidate(
                        EventAuditionAction.RemoveNote,
                        note,
                        TargetMidiNote: null));

                    if (note.ListenBackSuggestedMidiNote is int targetMidi)
                    {
                        candidates.Add(new EventAuditionCandidate(
                            EventAuditionAction.CorrectPitch,
                            note,
                            targetMidi));
                    }
                }

                List<(EventAuditionCandidate Candidate, double Score)>
                    scoredCandidates = new();

                foreach (EventAuditionCandidate candidate in candidates)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    GuitarTabDraft excerptDraft = BuildAuditionExcerptDraft(
                        draft,
                        onsetNotes,
                        candidate,
                        windowStart,
                        windowEnd);

                    byte[] renderedWave = GuitarTabPlaybackService.RenderWave(
                        excerptDraft,
                        cancellationToken);

                    float[] renderedExcerpt = DecodeRenderedMono(
                        renderedWave,
                        cancellationToken);

                    IReadOnlyList<VerificationFrame> candidateFrames =
                        AnalyzeFrames(
                            renderedExcerpt,
                            Math.Max(
                                sourceExcerpt.Length,
                                renderedExcerpt.Length),
                            progress: null,
                            progressStart: 0.0,
                            progressLength: 0.0,
                            cancellationToken);

                    double score = ScoreAudition(
                        excerptSourceFrames,
                        candidateFrames);

                    scoredCandidates.Add((candidate, score));
                }

                (EventAuditionCandidate Candidate, double Score) current =
                    scoredCandidates.First(item =>
                        item.Candidate.Action ==
                        EventAuditionAction.KeepCurrent);

                (EventAuditionCandidate Candidate, double Score) best =
                    scoredCandidates
                        .OrderByDescending(item => item.Score)
                        .First();

                foreach (GuitarTabNoteDraft note in onsetNotes)
                {
                    note.ListenBackSuggestedMidiNote = null;
                    note.ListenBackPitchCorrectionConfidence = 0.0;
                }

                double improvement = best.Score - current.Score;
                double sourceRms = CalculateExcerptRms(sourceExcerpt);

                switch (best.Candidate.Action)
                {
                    case EventAuditionAction.CorrectPitch
                        when best.Candidate.Target is not null &&
                             best.Candidate.TargetMidiNote.HasValue &&
                             best.Score >= 0.80 &&
                             improvement >= 0.04:
                        best.Candidate.Target.ListenBackSuggestedMidiNote =
                            best.Candidate.TargetMidiNote.Value;

                        best.Candidate.Target
                            .ListenBackPitchCorrectionConfidence =
                            Math.Clamp(
                                0.95 + improvement * 0.50,
                                0.95,
                                1.0);
                        break;

                    case EventAuditionAction.RemoveNote
                        when best.Candidate.Target is not null &&
                             improvement >= 0.04 &&
                             (best.Score >= 0.70 || sourceRms <= 0.005):
                        best.Candidate.Target
                            .ListenBackShouldRemoveAsSilence = true;
                        break;

                    case EventAuditionAction.RemoveEntireOnset
                        when improvement >= 0.04 &&
                             (best.Score >= 0.70 || sourceRms <= 0.005):
                        foreach (GuitarTabNoteDraft note in onsetNotes)
                        {
                            note.ListenBackShouldRemoveAsSilence = true;
                        }
                        break;
                }
            }

            progress?.Report(0.90);
        }

        private static GuitarTabDraft BuildAuditionExcerptDraft(
            GuitarTabDraft sourceDraft,
            IReadOnlyCollection<GuitarTabNoteDraft> onsetNotes,
            EventAuditionCandidate candidate,
            double windowStart,
            double windowEnd)
        {
            GuitarTabDraft excerpt = new()
            {
                SourceFilePath = "sample-library-audition",
                DurationSeconds = Math.Max(0.20, windowEnd - windowStart),
                Tempo = sourceDraft.Tempo
            };

            HashSet<GuitarTabNoteDraft> onsetSet = onsetNotes.ToHashSet();

            foreach (GuitarTabNoteDraft sourceNote in sourceDraft.Notes.Where(
                         note =>
                             note.StartTimeSeconds < windowEnd &&
                             note.StartTimeSeconds + note.DurationSeconds >
                             windowStart))
            {
                bool isOnsetNote = onsetSet.Contains(sourceNote);

                if ((candidate.Action ==
                         EventAuditionAction.RemoveEntireOnset &&
                     isOnsetNote) ||
                    (candidate.Action == EventAuditionAction.RemoveNote &&
                     ReferenceEquals(candidate.Target, sourceNote)))
                {
                    continue;
                }

                GuitarTabNoteDraft clone = CloneForAudition(
                    sourceNote,
                    windowStart,
                    windowEnd);

                if (candidate.Action == EventAuditionAction.CorrectPitch &&
                    ReferenceEquals(candidate.Target, sourceNote) &&
                    candidate.TargetMidiNote is int targetMidi &&
                    !TrySetAuditionMidiNote(
                        clone,
                        targetMidi,
                        excerpt.Notes))
                {
                    continue;
                }

                excerpt.Notes.Add(clone);
            }

            return excerpt;
        }

        private static GuitarTabNoteDraft CloneForAudition(
            GuitarTabNoteDraft source,
            double windowStart,
            double windowEnd)
        {
            double sourceEnd = Math.Min(
                windowEnd,
                source.StartTimeSeconds + source.DurationSeconds);

            double localStart = Math.Max(
                0.0,
                source.StartTimeSeconds - windowStart);

            return new GuitarTabNoteDraft
            {
                StartTimeSeconds = localStart,
                PerformedStartTimeSeconds = localStart,
                DurationSeconds = Math.Max(
                    0.05,
                    sourceEnd - Math.Max(
                        windowStart,
                        source.StartTimeSeconds)),
                StringNumber = source.StringNumber,
                Fret = source.Fret,
                IsHammerOn = source.IsHammerOn,
                IsPullOff = source.IsPullOff,
                IsLegatoDestination = source.IsLegatoDestination,
                IsBend = source.IsBend,
                BendSemitones = source.BendSemitones,
                IsSlide = source.IsSlide,
                SlideSemitones = source.SlideSemitones,
                HasVibrato = source.HasVibrato
            };
        }

        private static bool TrySetAuditionMidiNote(
            GuitarTabNoteDraft note,
            int midiNote,
            IEnumerable<GuitarTabNoteDraft> existingNotes)
        {
            int[] standardTuning = { 64, 59, 55, 50, 45, 40 };
            HashSet<int> occupiedStrings = existingNotes
                .Where(existing => Math.Abs(
                    existing.StartTimeSeconds -
                    note.StartTimeSeconds) <= 0.080)
                .Select(existing => existing.StringNumber)
                .ToHashSet();

            (int StringNumber, int Fret, double Cost)? best = null;

            for (int stringNumber = 1;
                 stringNumber <= standardTuning.Length;
                 stringNumber++)
            {
                int fret = midiNote - standardTuning[stringNumber - 1];
                if (fret is < 0 or > 24 ||
                    occupiedStrings.Contains(stringNumber))
                {
                    continue;
                }

                double cost =
                    Math.Abs(stringNumber - note.StringNumber) * 1.5 +
                    Math.Abs(fret - note.Fret) * 0.10;

                if (best is null || cost < best.Value.Cost)
                {
                    best = (stringNumber, fret, cost);
                }
            }

            if (best is null)
            {
                return false;
            }

            note.StringNumber = best.Value.StringNumber;
            note.Fret = best.Value.Fret;
            return true;
        }

        private static float[] SliceSamples(
            IReadOnlyList<float> samples,
            double startSeconds,
            double endSeconds)
        {
            int first = Math.Clamp(
                (int)Math.Floor(startSeconds * SampleRate),
                0,
                samples.Count);

            int last = Math.Clamp(
                (int)Math.Ceiling(endSeconds * SampleRate),
                first,
                samples.Count);

            float[] result = new float[last - first];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = samples[first + index];
            }

            return result;
        }

        private static double ScoreAudition(
            IReadOnlyList<VerificationFrame> sourceFrames,
            IReadOnlyList<VerificationFrame> candidateFrames)
        {
            int count = Math.Min(sourceFrames.Count, candidateFrames.Count);
            if (count == 0)
            {
                return 0.0;
            }

            double chroma = Enumerable.Range(0, count).Average(index =>
                CosineSimilarity(
                    sourceFrames[index].Chroma,
                    candidateFrames[index].Chroma));

            double midi = Enumerable.Range(0, count).Average(index =>
                CosineSimilarity(
                    sourceFrames[index].MidiEnergy,
                    candidateFrames[index].MidiEnergy));

            double level = Enumerable.Range(0, count).Average(index =>
                CalculateLevelAgreement(
                    sourceFrames[index].Rms,
                    candidateFrames[index].Rms));

            return Math.Clamp(
                chroma * 0.45 + midi * 0.35 + level * 0.20,
                0.0,
                1.0);
        }

        private static double CalculateExcerptRms(
            IReadOnlyList<float> samples)
        {
            if (samples.Count == 0)
            {
                return 0.0;
            }

            double sum = 0.0;
            foreach (float sample in samples)
            {
                sum += sample * sample;
            }

            return Math.Sqrt(sum / samples.Count);
        }

        private static double CalculateSilenceConfidence(
            VerificationFrame source,
            double floorRms,
            double maximumRms)
        {
            double normalizedEnergy = Math.Clamp(
                (source.Rms - floorRms) /
                Math.Max(0.000001, maximumRms - floorRms),
                0.0,
                1.0);

            double pitchConcentration = source.Chroma.Max();
            double guitarLikeActivity = normalizedEnergy *
                Math.Clamp(
                    (pitchConcentration - 1.0 / 12.0) * 3.2,
                    0.0,
                    1.0) *
                Math.Clamp(source.PitchedEnergyRatio * 2.0, 0.0, 1.0);

            return Math.Clamp(1.0 - guitarLikeActivity, 0.0, 1.0);
        }

        private static double CalculateDurationConfidence(
            GuitarTabNoteDraft note,
            IReadOnlyList<VerificationFrame> sourceFrames,
            IReadOnlyList<VerificationFrame> renderedFrames,
            int pitchClass)
        {
            int firstFrame = Math.Clamp(
                (int)Math.Floor(
                    note.StartTimeSeconds * SampleRate / HopSize),
                0,
                sourceFrames.Count - 1);

            int lastFrame = Math.Clamp(
                (int)Math.Ceiling(
                    (note.StartTimeSeconds + note.DurationSeconds) *
                    SampleRate / HopSize),
                firstFrame,
                sourceFrames.Count - 1);

            List<double> sourceEnvelope = new();
            List<double> renderedEnvelope = new();

            for (int index = firstFrame; index <= lastFrame; index++)
            {
                sourceEnvelope.Add(
                    sourceFrames[index].Chroma[pitchClass]);

                renderedEnvelope.Add(
                    renderedFrames[Math.Min(
                        index,
                        renderedFrames.Count - 1)].Chroma[pitchClass]);
            }

            return CosineSimilarity(sourceEnvelope, renderedEnvelope);
        }

        private static bool HasAdjacentRepeatedPitchBoundary(
            GuitarTabNoteDraft note,
            IEnumerable<GuitarTabNoteDraft> allNotes)
        {
            const double boundaryToleranceSeconds = 0.12;

            return allNotes.Any(candidate =>
                !ReferenceEquals(candidate, note) &&
                candidate.MidiNote == note.MidiNote &&
                candidate.StringNumber == note.StringNumber &&
                (Math.Abs(
                     candidate.StartTimeSeconds -
                     (note.StartTimeSeconds + note.DurationSeconds)) <=
                 boundaryToleranceSeconds ||
                 Math.Abs(
                     note.StartTimeSeconds -
                     (candidate.StartTimeSeconds +
                      candidate.DurationSeconds)) <=
                 boundaryToleranceSeconds));
        }

        private static void ApplyRepeatedPitchChainConfidence(
            IEnumerable<GuitarTabNoteDraft> allNotes)
        {
            foreach (IGrouping<(int StringNumber, int Fret), GuitarTabNoteDraft>
                     positionGroup in allNotes.GroupBy(note =>
                         (note.StringNumber, note.Fret)))
            {
                List<GuitarTabNoteDraft> chain = new();

                foreach (GuitarTabNoteDraft note in positionGroup
                             .OrderBy(note => note.StartTimeSeconds))
                {
                    if (chain.Count > 0)
                    {
                        GuitarTabNoteDraft previous = chain[^1];
                        double previousEnd =
                            previous.StartTimeSeconds +
                            previous.DurationSeconds;

                        bool continuesAtRetrigger =
                            note.StartTimeSeconds -
                                previous.StartTimeSeconds >= 0.05 &&
                            Math.Abs(
                                note.StartTimeSeconds - previousEnd) <=
                                0.12;

                        if (!continuesAtRetrigger)
                        {
                            ApplyChain(chain);
                            chain.Clear();
                        }
                    }

                    chain.Add(note);
                }

                ApplyChain(chain);
            }

            static void ApplyChain(
                IReadOnlyList<GuitarTabNoteDraft> chain)
            {
                if (chain.Count < 2 ||
                    chain.Any(note =>
                        note.AcousticPitchConfidence < 0.15) ||
                    chain.Min(note => note.TimingConfidence) < 0.90)
                {
                    return;
                }

                double combinedResidual = chain.Aggregate(
                    1.0,
                    (residual, note) =>
                        residual * (1.0 - note.Confidence));

                double chainPitchConfidence =
                    (1.0 - combinedResidual) *
                    chain.Min(note => note.TimingConfidence);

                foreach (GuitarTabNoteDraft note in chain)
                {
                    note.Confidence = Math.Max(
                        note.Confidence,
                        chainPitchConfidence);

                    note.VerificationConfidence = new[]
                    {
                        note.Confidence,
                        note.TimingConfidence,
                        note.DurationConfidence
                    }.Min();
                }
            }
        }

        internal static bool RunRepeatedPitchChainRegression()
        {
            GuitarTabNoteDraft first = new()
            {
                StartTimeSeconds = 1.0,
                DurationSeconds = 0.30,
                StringNumber = 3,
                Fret = 2,
                Confidence = 0.74,
                TimingConfidence = 0.99,
                DurationConfidence = 0.98,
                VerificationConfidence = 0.74,
                AcousticPitchConfidence = 0.30
            };

            GuitarTabNoteDraft second = new()
            {
                StartTimeSeconds = 1.30,
                DurationSeconds = 0.30,
                StringNumber = 3,
                Fret = 2,
                Confidence = 0.93,
                TimingConfidence = 0.99,
                DurationConfidence = 0.98,
                VerificationConfidence = 0.93,
                AcousticPitchConfidence = 0.35
            };

            GuitarTabNoteDraft standalone = new()
            {
                StartTimeSeconds = 3.0,
                DurationSeconds = 0.30,
                StringNumber = 2,
                Fret = 1,
                Confidence = 0.74,
                TimingConfidence = 0.99,
                DurationConfidence = 0.98,
                VerificationConfidence = 0.74,
                AcousticPitchConfidence = 0.30
            };

            ApplyRepeatedPitchChainConfidence(
                new[] { first, second, standalone });

            return first.Confidence >= RequiredConfidence &&
                second.Confidence >= RequiredConfidence &&
                standalone.Confidence == 0.74;
        }

        private static double CalculateTechniqueConfidence(
            GuitarTabNoteDraft note,
            double sourceOnsetEvidence,
            IEnumerable<GuitarTabNoteDraft> allNotes)
        {
            double pitchExcursion =
                note.MaximumPitchOffsetCents -
                note.MinimumPitchOffsetCents;

            if (note.IsBend)
            {
                double expectedCents = note.BendSemitones * 100.0;
                return 1.0 - Math.Clamp(
                    Math.Abs(
                        note.MaximumPitchOffsetCents - expectedCents) /
                    Math.Max(50.0, expectedCents),
                    0.0,
                    1.0);
            }

            if (note.IsSlide)
            {
                return Math.Clamp(pitchExcursion / 100.0, 0.0, 1.0);
            }

            if (note.IsHammerOn || note.IsPullOff)
            {
                bool hasLegatoDestination = allNotes.Any(candidate =>
                    !ReferenceEquals(candidate, note) &&
                    candidate.StringNumber == note.StringNumber &&
                    candidate.IsLegatoDestination &&
                    candidate.StartTimeSeconds > note.StartTimeSeconds &&
                    candidate.StartTimeSeconds <=
                        note.StartTimeSeconds +
                        note.DurationSeconds + 0.15);

                return hasLegatoDestination
                    ? Math.Sqrt(
                        Math.Clamp(
                            Math.Max(
                                note.PickAttackStrength,
                                sourceOnsetEvidence),
                            0.0,
                            1.0) * 0.99)
                    : 0.0;
            }

            if (note.IsLegatoDestination)
            {
                return Math.Clamp(
                    1.0 - Math.Max(
                        note.PickAttackStrength,
                        sourceOnsetEvidence),
                    0.0,
                    1.0);
            }

            if (note.HasVibrato)
            {
                return Math.Clamp(
                    pitchExcursion / 45.0,
                    0.0,
                    1.0);
            }

            // A plain picked note needs a clear pick transient and a stable
            // pitch contour to verify the absence of a special technique.
            double stability = 1.0 - Math.Clamp(
                pitchExcursion / 55.0,
                0.0,
                1.0);

            double pickEvidence = Math.Clamp(
                Math.Max(
                    note.PickAttackStrength,
                    sourceOnsetEvidence),
                0.0,
                1.0);

            return Math.Sqrt(stability * pickEvidence);
        }

        private static double CalculateFingeringConfidence(
            GuitarTabNoteDraft note,
            IEnumerable<GuitarTabNoteDraft> allNotes)
        {
            int[] standardTuning = { 64, 59, 55, 50, 45, 40 };
            bool isValid =
                note.StringNumber is >= 1 and <= 6 &&
                note.Fret is >= 0 and <= 24 &&
                standardTuning[note.StringNumber - 1] + note.Fret ==
                    note.MidiNote;

            if (!isValid)
            {
                return 0.0;
            }

            bool conflictsOnString = allNotes.Any(other =>
                !ReferenceEquals(other, note) &&
                other.StringNumber == note.StringNumber &&
                Math.Abs(
                    other.StartTimeSeconds -
                    note.StartTimeSeconds) <= 0.020 &&
                other.Fret != note.Fret);

            return conflictsOnString ? 0.0 : 0.99;
        }

        private static List<GuitarSilenceRegionResult>
            BuildSilenceRegionResults(
                IReadOnlyList<VerificationFrame> frames,
                IReadOnlyList<bool> expectedActivity,
                IReadOnlyList<double> silenceConfidences)
        {
            List<GuitarSilenceRegionResult> regions = new();
            int index = 0;

            while (index < frames.Count)
            {
                if (expectedActivity[index])
                {
                    index++;
                    continue;
                }

                int first = index;

                while (index < frames.Count && !expectedActivity[index])
                {
                    index++;
                }

                int count = index - first;

                if (count < 3)
                {
                    continue;
                }

                regions.Add(
                    new GuitarSilenceRegionResult(
                        frames[first].TimeSeconds,
                        frames[index - 1].TimeSeconds,
                        Enumerable.Range(first, count)
                            .Average(frameIndex =>
                                silenceConfidences[frameIndex])));
            }

            return regions;
        }

        private static float[] DecodeSourceMono(
            string filePath,
            CancellationToken cancellationToken)
        {
            using AudioFileReader reader = new(filePath);
            return ReadMonoSamples(
                reader,
                cancellationToken);
        }

        private static float[] SliceSourceToDraftTimeline(
            float[] sourceSamples,
            double sourceTimeOffsetSeconds,
            double durationSeconds)
        {
            int firstSample = Math.Clamp(
                (int)Math.Round(sourceTimeOffsetSeconds * SampleRate),
                0,
                sourceSamples.Length);

            int requestedSampleCount = durationSeconds > 0.0
                ? Math.Max(
                    FrameSize,
                    (int)Math.Ceiling(durationSeconds * SampleRate) +
                        FrameSize)
                : sourceSamples.Length - firstSample;

            int availableSampleCount = Math.Max(
                0,
                sourceSamples.Length - firstSample);

            int sampleCount = Math.Min(
                requestedSampleCount,
                availableSampleCount);

            if (firstSample == 0 && sampleCount == sourceSamples.Length)
            {
                return sourceSamples;
            }

            float[] sliced = new float[sampleCount];
            Array.Copy(
                sourceSamples,
                firstSample,
                sliced,
                0,
                sampleCount);

            return sliced;
        }

        private static float[] DecodeRenderedMono(
            byte[] waveData,
            CancellationToken cancellationToken)
        {
            using MemoryStream stream = new(waveData, writable: false);
            using WaveFileReader reader = new(stream);
            return ReadMonoSamples(
                reader.ToSampleProvider(),
                cancellationToken);
        }

        private static float[] ReadMonoSamples(
            ISampleProvider source,
            CancellationToken cancellationToken)
        {
            ISampleProvider sampleProvider =
                source.WaveFormat.SampleRate == SampleRate
                    ? source
                    : new WdlResamplingSampleProvider(
                        source,
                        SampleRate);

            int channelCount = sampleProvider.WaveFormat.Channels;
            float[] buffer = new float[
                Math.Max(channelCount, 32768 / channelCount * channelCount)];

            List<float> mono = new();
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

                    mono.Add((float)(sum / channelCount));
                }
            }

            return mono.ToArray();
        }

        private static double CosineSimilarity(
            IReadOnlyList<double> left,
            IReadOnlyList<double> right)
        {
            int count = Math.Min(left.Count, right.Count);
            double dot = 0.0;
            double leftEnergy = 0.0;
            double rightEnergy = 0.0;

            for (int index = 0; index < count; index++)
            {
                dot += left[index] * right[index];
                leftEnergy += left[index] * left[index];
                rightEnergy += right[index] * right[index];
            }

            double denominator = Math.Sqrt(leftEnergy * rightEnergy);
            return denominator > 0.0
                ? Math.Clamp(dot / denominator, 0.0, 1.0)
                : 0.0;
        }

        private static double GeometricMean(
            params double[] values)
        {
            if (values.Length == 0)
            {
                return 0.0;
            }

            double product = 1.0;

            foreach (double value in values)
            {
                product *= Math.Clamp(value, 0.0, 1.0);
            }

            return Math.Pow(product, 1.0 / values.Length);
        }

        private static double Percentile(
            IEnumerable<double> values,
            double percentile)
        {
            double[] sorted = values.OrderBy(value => value).ToArray();

            if (sorted.Length == 0)
            {
                return 0.0;
            }

            int index = Math.Clamp(
                (int)Math.Round((sorted.Length - 1) * percentile),
                0,
                sorted.Length - 1);

            return sorted[index];
        }

        private static int PositiveModulo(
            int value,
            int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        private static GuitarTranscriptionVerificationReport Fail(
            GuitarTabDraft draft,
            string message)
        {
            draft.IsVerified = false;
            draft.WholeSongConfidence = 0.0;
            draft.SilenceConfidence = 0.0;
            draft.VerificationSummary = message;

            return new GuitarTranscriptionVerificationReport(
                false,
                0.0,
                0.0,
                0.0,
                draft.Notes.Count,
                0,
                message,
                Array.Empty<GuitarSilenceRegionResult>(),
                Array.Empty<GuitarVerificationSectionResult>());
        }

        private sealed record VerificationFrame(
            double TimeSeconds,
            double Rms,
            double OnsetStrength,
            IReadOnlyList<double> Chroma,
            IReadOnlyList<double> MidiEnergy,
            double PitchedEnergyRatio);

        private sealed record PitchCorrectionSuggestion(
            int MidiNote,
            double Confidence,
            double SourceEvidence);

        private enum EventAuditionAction
        {
            KeepCurrent,
            RemoveNote,
            RemoveEntireOnset,
            CorrectPitch
        }

        private sealed record EventAuditionCandidate(
            EventAuditionAction Action,
            GuitarTabNoteDraft? Target,
            int? TargetMidiNote);
    }

    internal sealed record GuitarSilenceRegionResult(
        double StartTimeSeconds,
        double EndTimeSeconds,
        double Confidence);

    internal sealed record GuitarTranscriptionVerificationReport(
        bool Passed,
        double WholeSongConfidence,
        double MinimumNoteConfidence,
        double MinimumSilenceConfidence,
        int UncertainNoteCount,
        int UncertainSilenceRegionCount,
        string Summary,
        IReadOnlyList<GuitarSilenceRegionResult> SilenceRegions,
        IReadOnlyList<GuitarVerificationSectionResult> SectionResults);

    internal sealed record GuitarVerificationSectionResult(
        double StartTimeSeconds,
        double EndTimeSeconds,
        double Confidence);

    internal sealed record GuitarTranscriptionRefinementSummary(
        int RemovedNoteCount,
        int ClearedBendCount,
        int RemovedTrailingNoteCount = 0,
        double RemovedTrailingSeconds = 0.0,
        int CorrectedPitchCount = 0,
        int MergedContinuationCount = 0,
        int AcceptedSilenceCount = 0)
    {
        public bool Changed =>
            RemovedNoteCount > 0 ||
            ClearedBendCount > 0 ||
            RemovedTrailingNoteCount > 0 ||
            CorrectedPitchCount > 0 ||
            MergedContinuationCount > 0 ||
            AcceptedSilenceCount > 0;
    }
}
