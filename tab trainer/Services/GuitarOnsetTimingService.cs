using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Owns high-resolution guitar attack timing, tempo-map estimation, and
    /// confidence-aware rhythm quantization. Pitch detection deliberately uses
    /// a separate, longer analysis window.
    /// </summary>
    internal sealed class GuitarOnsetTimingService
    {
        private const int ShortWindowSize = 2048;
        private const int ShortHopSize = 256;
        private const double MinimumOnsetSpacingSeconds = 0.050;

        public GuitarTimingAnalysis Analyze(
            IReadOnlyList<float> samples,
            int sampleRate,
            CancellationToken cancellationToken)
        {
            if (samples.Count == 0 || sampleRate <= 0)
            {
                return GuitarTimingAnalysis.CreateDefault();
            }

            int frameCount = Math.Max(
                1,
                1 + Math.Max(0, samples.Count - ShortWindowSize) /
                    ShortHopSize);

            double[] novelty = new double[frameCount];
            double[] frameEnergy = new double[frameCount];
            double previousLogEnergy = 0.0;
            double previousLogTransientEnergy = 0.0;

            for (int frameIndex = 0;
                 frameIndex < frameCount;
                 frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int offset = frameIndex * ShortHopSize;
                double energy = 0.0;
                double transientEnergy = 0.0;
                float previousSample = offset > 0
                    ? samples[offset - 1]
                    : 0.0f;

                int available = Math.Min(
                    ShortWindowSize,
                    samples.Count - offset);

                for (int index = 0; index < available; index++)
                {
                    float sample = samples[offset + index];
                    double derivative = sample - previousSample;

                    energy += sample * sample;
                    transientEnergy += derivative * derivative;
                    previousSample = sample;
                }

                double rms = Math.Sqrt(energy / Math.Max(1, available));
                double transientRms = Math.Sqrt(
                    transientEnergy / Math.Max(1, available));

                frameEnergy[frameIndex] = rms;

                double logEnergy = Math.Log(1.0 + rms * 400.0);
                double logTransientEnergy =
                    Math.Log(1.0 + transientRms * 900.0);

                novelty[frameIndex] =
                    Math.Max(0.0, logEnergy - previousLogEnergy) +
                    Math.Max(
                        0.0,
                        logTransientEnergy -
                            previousLogTransientEnergy) * 0.75;

                previousLogEnergy = logEnergy;
                previousLogTransientEnergy = logTransientEnergy;
            }

            double[] sortedEnergy = frameEnergy
                .OrderBy(value => value)
                .ToArray();

            double energyFloor = Percentile(sortedEnergy, 0.10);
            double energyReference = Percentile(sortedEnergy, 0.90);
            double minimumActiveEnergy = Math.Max(
                0.00035,
                energyFloor +
                (energyReference - energyFloor) * 0.06);

            List<GuitarOnset> onsets = FindOnsets(
                novelty,
                frameEnergy,
                minimumActiveEnergy,
                sampleRate);

            GuitarTempoEstimate globalTempo = EstimateTempo(
                onsets,
                minimumTempo: 55,
                maximumTempo: 200,
                preferredTempo: null);

            IReadOnlyList<GuitarTempoSegment> tempoMap = BuildTempoMap(
                onsets,
                samples.Count / (double)sampleRate,
                globalTempo);

            return new GuitarTimingAnalysis(
                onsets,
                tempoMap,
                globalTempo.Tempo,
                globalTempo.Confidence);

            static double Percentile(
                IReadOnlyList<double> sortedValues,
                double percentile)
            {
                int index = Math.Clamp(
                    (int)Math.Round(
                        (sortedValues.Count - 1) * percentile),
                    0,
                    sortedValues.Count - 1);

                return sortedValues[index];
            }
        }

        private static List<GuitarOnset> FindOnsets(
            IReadOnlyList<double> novelty,
            IReadOnlyList<double> frameEnergy,
            double minimumActiveEnergy,
            int sampleRate)
        {
            List<GuitarOnset> onsets = new();
            int minimumFrameSpacing = Math.Max(
                1,
                (int)Math.Round(
                    MinimumOnsetSpacingSeconds * sampleRate /
                    ShortHopSize));

            for (int index = 2; index < novelty.Count - 2; index++)
            {
                if (frameEnergy[index] < minimumActiveEnergy ||
                    novelty[index] < novelty[index - 1] ||
                    novelty[index] < novelty[index + 1])
                {
                    continue;
                }

                int firstContextIndex = Math.Max(0, index - 96);
                double[] context = novelty
                    .Skip(firstContextIndex)
                    .Take(index - firstContextIndex)
                    .OrderBy(value => value)
                    .ToArray();

                if (context.Length < 4)
                {
                    continue;
                }

                double median = context[context.Length / 2];
                double[] deviations = context
                    .Select(value => Math.Abs(value - median))
                    .OrderBy(value => value)
                    .ToArray();

                double medianDeviation =
                    deviations[deviations.Length / 2];

                double threshold = Math.Max(
                    0.018,
                    median + medianDeviation * 3.2);

                if (novelty[index] < threshold)
                {
                    continue;
                }

                double normalizedStrength =
                    (novelty[index] - threshold) /
                    Math.Max(0.025, threshold + medianDeviation * 2.0);

                double confidence = Math.Clamp(
                    0.38 + normalizedStrength * 0.45,
                    0.0,
                    1.0);

                double timeSeconds =
                    (index * ShortHopSize + ShortWindowSize * 0.5) /
                    sampleRate;

                if (onsets.Count > 0 &&
                    index - onsets[^1].FrameIndex < minimumFrameSpacing)
                {
                    if (novelty[index] > onsets[^1].Strength)
                    {
                        onsets[^1] = new GuitarOnset(
                            timeSeconds,
                            confidence,
                            novelty[index],
                            index);
                    }

                    continue;
                }

                onsets.Add(
                    new GuitarOnset(
                        timeSeconds,
                        confidence,
                        novelty[index],
                        index));
            }

            return onsets;
        }

        private static GuitarTempoEstimate EstimateTempo(
            IReadOnlyList<GuitarOnset> onsets,
            int minimumTempo,
            int maximumTempo,
            double? preferredTempo)
        {
            GuitarOnset[] reliableOnsets = onsets
                .Where(onset => onset.Confidence >= 0.35)
                .OrderBy(onset => onset.TimeSeconds)
                .ToArray();

            if (reliableOnsets.Length < 4)
            {
                return new GuitarTempoEstimate(120, 0.0, 0.0);
            }

            double[] intervals = reliableOnsets
                .Zip(
                    reliableOnsets.Skip(1),
                    (left, right) =>
                        right.TimeSeconds - left.TimeSeconds)
                .Where(interval => interval >= 0.055 && interval <= 2.0)
                .OrderBy(interval => interval)
                .ToArray();

            if (intervals.Length == 0)
            {
                return new GuitarTempoEstimate(120, 0.0, 0.0);
            }

            double medianInterval = intervals[intervals.Length / 2];
            double foldedMedianTempo = 15.0 / medianInterval;

            while (foldedMedianTempo < minimumTempo)
            {
                foldedMedianTempo *= 2.0;
            }

            while (foldedMedianTempo > maximumTempo)
            {
                foldedMedianTempo *= 0.5;
            }

            double bestScore = double.NegativeInfinity;
            int bestTempo = 120;
            double secondBestScore = double.NegativeInfinity;

            for (int tempo = minimumTempo;
                 tempo <= maximumTempo;
                 tempo++)
            {
                double beatSeconds = 60.0 / tempo;
                double intervalScore = 0.0;
                double weightSum = 0.0;

                for (int index = 0; index < intervals.Length; index++)
                {
                    double beatCount = intervals[index] / beatSeconds;
                    double straightDistance = DistanceToSubdivision(
                        beatCount,
                        0.25);

                    double tripletDistance = DistanceToSubdivision(
                        beatCount,
                        1.0 / 3.0);

                    bool usesTriplet = tripletDistance < straightDistance;
                    double distance = usesTriplet
                        ? tripletDistance
                        : straightDistance;

                    double weight = 1.0 /
                        (1.0 + intervals[index] * 0.35);

                    double subdivisionScore =
                        Math.Exp(-distance * distance / 0.0018);

                    // Prefer a straight interpretation when straight and
                    // triplet tempo hypotheses fit equally well. A clearly
                    // better triplet fit still wins.
                    if (usesTriplet)
                    {
                        subdivisionScore = Math.Max(
                            0.0,
                            subdivisionScore - 0.08);
                    }

                    intervalScore += subdivisionScore * weight;

                    weightSum += weight;
                }

                double score = intervalScore / Math.Max(0.001, weightSum);

                score -= Math.Abs(tempo - foldedMedianTempo) * 0.0018;

                if (preferredTempo.HasValue)
                {
                    score -= Math.Abs(tempo - preferredTempo.Value) *
                        0.0012;
                }

                if (score > bestScore)
                {
                    secondBestScore = bestScore;
                    bestScore = score;
                    bestTempo = tempo;
                }
                else if (score > secondBestScore)
                {
                    secondBestScore = score;
                }
            }

            double confidence = Math.Clamp(
                bestScore * 0.72 +
                Math.Max(0.0, bestScore - secondBestScore) * 3.0,
                0.0,
                1.0);

            if (confidence < 0.60 &&
                bestTempo > 170 &&
                bestTempo / 2 >= minimumTempo)
            {
                bestTempo = (int)Math.Round(bestTempo / 2.0);
                confidence = Math.Clamp(
                    confidence * 0.94,
                    0.0,
                    1.0);
            }

            double phase = EstimateBeatPhase(
                reliableOnsets,
                bestTempo);

            return new GuitarTempoEstimate(
                bestTempo,
                confidence,
                phase);
        }

        private static double DistanceToSubdivision(
            double beatCount,
            double subdivision)
        {
            double nearest = Math.Round(beatCount / subdivision) *
                subdivision;

            return Math.Abs(beatCount - nearest);
        }

        private static double EstimateBeatPhase(
            IReadOnlyList<GuitarOnset> onsets,
            int tempo)
        {
            double beatSeconds = 60.0 / tempo;
            double bestPhase = 0.0;
            double bestScore = double.NegativeInfinity;

            for (int phaseIndex = 0; phaseIndex < 96; phaseIndex++)
            {
                double phase = beatSeconds * phaseIndex / 96.0;
                double score = 0.0;

                foreach (GuitarOnset onset in onsets)
                {
                    double normalized = PositiveModulo(
                        onset.TimeSeconds - phase,
                        beatSeconds) / beatSeconds;

                    double straightDistance = DistanceToAllowedFraction(
                        normalized,
                        0.0,
                        0.25,
                        0.5,
                        0.75,
                        1.0);

                    double tripletDistance = DistanceToAllowedFraction(
                        normalized,
                        0.0,
                        1.0 / 3.0,
                        2.0 / 3.0,
                        1.0);

                    double distance = Math.Min(
                        straightDistance,
                        tripletDistance * 1.08);

                    score += onset.Confidence *
                        Math.Exp(-distance * distance / 0.0016);
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPhase = phase;
                }
            }

            return bestPhase;
        }

        private static double DistanceToAllowedFraction(
            double value,
            params double[] fractions)
        {
            return fractions.Min(fraction => Math.Abs(value - fraction));
        }

        private static IReadOnlyList<GuitarTempoSegment> BuildTempoMap(
            IReadOnlyList<GuitarOnset> onsets,
            double durationSeconds,
            GuitarTempoEstimate globalTempo)
        {
            const double segmentLengthSeconds = 18.0;
            List<GuitarTempoSegment> segments = new();

            if (durationSeconds <= segmentLengthSeconds || onsets.Count < 12)
            {
                segments.Add(
                    new GuitarTempoSegment(
                        0.0,
                        Math.Max(0.1, durationSeconds),
                        globalTempo.Tempo,
                        globalTempo.Confidence,
                        globalTempo.PhaseSeconds));

                return segments;
            }

            for (double start = 0.0;
                 start < durationSeconds;
                 start += segmentLengthSeconds)
            {
                double end = Math.Min(
                    durationSeconds,
                    start + segmentLengthSeconds);

                GuitarOnset[] localOnsets = onsets
                    .Where(onset =>
                        onset.TimeSeconds >= start &&
                        onset.TimeSeconds < end)
                    .ToArray();

                GuitarTempoEstimate localTempo = localOnsets.Length >= 6
                    ? EstimateTempo(
                        localOnsets,
                        Math.Max(45, (int)(globalTempo.Tempo * 0.72)),
                        Math.Min(220, (int)(globalTempo.Tempo * 1.38)),
                        globalTempo.Tempo)
                    : globalTempo;

                if (localTempo.Confidence < 0.48)
                {
                    localTempo = globalTempo;
                }

                segments.Add(
                    new GuitarTempoSegment(
                        start,
                        end,
                        localTempo.Tempo,
                        localTempo.Confidence,
                        localTempo.PhaseSeconds));
            }

            return segments;
        }

        private static double PositiveModulo(
            double value,
            double modulus)
        {
            double remainder = value % modulus;
            return remainder < 0.0
                ? remainder + modulus
                : remainder;
        }
    }

    internal sealed class GuitarTimingAnalysis
    {
        private const double MinimumAdaptiveTempoConfidence = 0.60;

        private readonly IReadOnlyList<GuitarOnset> _onsets;
        private readonly IReadOnlyList<GuitarTempoSegment> _tempoMap;

        public GuitarTimingAnalysis(
            IReadOnlyList<GuitarOnset> onsets,
            IReadOnlyList<GuitarTempoSegment> tempoMap,
            int tempo,
            double tempoConfidence)
        {
            _onsets = onsets;
            _tempoMap = tempoMap;
            Tempo = tempo;
            TempoConfidence = tempoConfidence;
        }

        public int Tempo { get; }

        public double TempoConfidence { get; }

        public int OnsetCount => _onsets.Count;

        public double? FirstOnsetTimeSeconds =>
            _onsets.Count > 0 ? _onsets[0].TimeSeconds : null;

        public double? LastOnsetTimeSeconds =>
            _onsets.Count > 0 ? _onsets[^1].TimeSeconds : null;

        public IReadOnlyList<GuitarTempoSegment> TempoMap => _tempoMap;

        public static GuitarTimingAnalysis CreateDefault()
        {
            return new GuitarTimingAnalysis(
                Array.Empty<GuitarOnset>(),
                new[]
                {
                    new GuitarTempoSegment(
                        0.0,
                        double.MaxValue,
                        120,
                        0.0,
                        0.0)
                },
                120,
                0.0);
        }

        public GuitarAlignedOnset AlignToAttack(
            double pitchStartTimeSeconds,
            bool compensateCenteredPitchWindow = true)
        {
            GuitarOnset? best = null;
            double bestScore = double.NegativeInfinity;

            foreach (GuitarOnset onset in _onsets)
            {
                double offset =
                    onset.TimeSeconds - pitchStartTimeSeconds;

                double minimumOffset = compensateCenteredPitchWindow
                    ? -0.25
                    : -0.08;

                double maximumOffset = compensateCenteredPitchWindow
                    ? 0.025
                    : 0.08;

                if (offset < minimumOffset || offset > maximumOffset)
                {
                    continue;
                }

                double timingDistance = compensateCenteredPitchWindow
                    ? Math.Abs(offset + 0.139)
                    : Math.Abs(offset);

                double score = onset.Confidence * Math.Exp(
                    -timingDistance /
                    (compensateCenteredPitchWindow ? 0.075 : 0.045));

                if (score > bestScore)
                {
                    bestScore = score;
                    best = onset;
                }
            }

            if (best is null || bestScore < 0.11)
            {
                return new GuitarAlignedOnset(
                    pitchStartTimeSeconds,
                    0.22,
                    false);
            }

            return new GuitarAlignedOnset(
                best.TimeSeconds,
                Math.Clamp(best.Confidence, 0.0, 1.0),
                true);
        }

        public GuitarQuantizedTime QuantizeTime(
            double timeSeconds,
            GuitarRhythmQuantization quantization)
        {
            if (quantization == GuitarRhythmQuantization.PreservePerformance)
            {
                return new GuitarQuantizedTime(
                    Math.Max(0.0, timeSeconds),
                    1.0,
                    false,
                    "Performed timing");
            }

            GuitarTempoSegment segment = GetSegment(timeSeconds);

            if (quantization == GuitarRhythmQuantization.Adaptive &&
                segment.Confidence < MinimumAdaptiveTempoConfidence)
            {
                return new GuitarQuantizedTime(
                    Math.Max(0.0, timeSeconds),
                    1.0,
                    false,
                    "Performed timing (low tempo confidence)");
            }

            double beatSeconds = 60.0 / segment.Tempo;

            if (quantization == GuitarRhythmQuantization.StrictSixteenth)
            {
                double gridSeconds = beatSeconds / 4.0;
                double snapped = segment.PhaseSeconds +
                    Math.Round(
                        (timeSeconds - segment.PhaseSeconds) /
                        gridSeconds) * gridSeconds;

                return new GuitarQuantizedTime(
                    Math.Max(0.0, snapped),
                    segment.Confidence,
                    true,
                    "Strict sixteenth");
            }

            double beatIndex = Math.Floor(
                (timeSeconds - segment.PhaseSeconds) / beatSeconds);

            double bestTime = timeSeconds;
            double bestDistance = double.PositiveInfinity;
            string bestGrid = "Performed timing";

            for (int neighboringBeat = -1;
                 neighboringBeat <= 1;
                 neighboringBeat++)
            {
                double beatStart = segment.PhaseSeconds +
                    (beatIndex + neighboringBeat) * beatSeconds;

                EvaluateFractions(
                    beatStart,
                    beatSeconds,
                    new[] { 0.0, 0.25, 0.5, 0.75, 1.0 },
                    "Straight");

                EvaluateFractions(
                    beatStart,
                    beatSeconds,
                    new[] { 0.0, 1.0 / 3.0, 2.0 / 3.0, 1.0 },
                    "Triplet / swing");
            }

            double toleranceSeconds = Math.Min(
                0.055,
                beatSeconds * 0.11);

            double confidence = Math.Clamp(
                segment.Confidence *
                Math.Exp(
                    -bestDistance * bestDistance /
                    Math.Max(0.00005, toleranceSeconds * toleranceSeconds)),
                0.0,
                1.0);

            bool shouldSnap =
                bestDistance <= toleranceSeconds &&
                confidence >= 0.30;

            return new GuitarQuantizedTime(
                Math.Max(0.0, shouldSnap ? bestTime : timeSeconds),
                confidence,
                shouldSnap,
                shouldSnap ? bestGrid : "Performed timing");

            void EvaluateFractions(
                double beatStart,
                double duration,
                IReadOnlyList<double> fractions,
                string gridName)
            {
                foreach (double fraction in fractions)
                {
                    double candidate = beatStart + fraction * duration;
                    double distance = Math.Abs(candidate - timeSeconds);

                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestTime = candidate;
                        bestGrid = gridName;
                    }
                }
            }
        }

        public double QuantizeDuration(
            double durationSeconds,
            double startTimeSeconds,
            GuitarRhythmQuantization quantization)
        {
            if (quantization == GuitarRhythmQuantization.PreservePerformance)
            {
                return Math.Max(0.04, durationSeconds);
            }

            GuitarTempoSegment segment = GetSegment(startTimeSeconds);

            if (quantization == GuitarRhythmQuantization.Adaptive &&
                segment.Confidence < MinimumAdaptiveTempoConfidence)
            {
                return Math.Max(0.04, durationSeconds);
            }

            double beatSeconds = 60.0 / segment.Tempo;
            double straight = Math.Max(
                beatSeconds / 4.0,
                Math.Round(durationSeconds / (beatSeconds / 4.0)) *
                    beatSeconds / 4.0);

            if (quantization == GuitarRhythmQuantization.StrictSixteenth)
            {
                return straight;
            }

            double triplet = Math.Max(
                beatSeconds / 3.0,
                Math.Round(durationSeconds / (beatSeconds / 3.0)) *
                    beatSeconds / 3.0);

            double candidate =
                Math.Abs(straight - durationSeconds) <=
                Math.Abs(triplet - durationSeconds)
                    ? straight
                    : triplet;

            return Math.Abs(candidate - durationSeconds) <=
                Math.Min(0.07, beatSeconds * 0.14)
                    ? candidate
                    : Math.Max(0.04, durationSeconds);
        }

        private GuitarTempoSegment GetSegment(
            double timeSeconds)
        {
            return _tempoMap.FirstOrDefault(segment =>
                       timeSeconds >= segment.StartTimeSeconds &&
                       timeSeconds < segment.EndTimeSeconds) ??
                   _tempoMap[^1];
        }
    }

    internal sealed record GuitarOnset(
        double TimeSeconds,
        double Confidence,
        double Strength,
        int FrameIndex);

    internal sealed record GuitarTempoEstimate(
        int Tempo,
        double Confidence,
        double PhaseSeconds);

    internal sealed record GuitarTempoSegment(
        double StartTimeSeconds,
        double EndTimeSeconds,
        int Tempo,
        double Confidence,
        double PhaseSeconds);

    internal sealed record GuitarAlignedOnset(
        double TimeSeconds,
        double Confidence,
        bool WasAligned);

    internal sealed record GuitarQuantizedTime(
        double TimeSeconds,
        double Confidence,
        bool WasQuantized,
        string GridName);
}
