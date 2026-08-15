using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Renders editable tab notes from real, direct-input electric-guitar
    /// recordings. Pitch anchors, velocity layers, and round robins follow the
    /// Emilyguitar SFZ mapping, but rendering stays local and deterministic.
    /// </summary>
    internal static class GuitarSampleLibrary
    {
        public const int SampleRate = 44100;
        public const int ChannelCount = 2;

        private const string SampleDirectoryRelativePath =
            @"Assets\GuitarSamples\Emily\notes";

        private const double ReleaseDurationSeconds = 0.25;
        private const double ChordStringDelaySeconds = 0.006;

        private static readonly SampleAnchor[] Anchors =
        {
            new(40, "e2"),
            new(42, "gb2"),
            new(45, "a2"),
            new(48, "c3"),
            new(51, "eb3"),
            new(54, "gb3"),
            new(57, "a3"),
            new(60, "c4"),
            new(63, "eb4"),
            new(66, "gb4"),
            new(69, "a4"),
            new(72, "c5"),
            new(75, "eb5"),
            new(78, "gb5"),
            new(81, "a5"),
            new(84, "c6"),
            new(86, "d6")
        };

        public static float[] RenderStereo(
            GuitarTabDraft draft,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(draft);

            string sampleDirectory = Path.Combine(
                AppContext.BaseDirectory,
                SampleDirectoryRelativePath);

            if (!Directory.Exists(sampleDirectory))
            {
                throw new DirectoryNotFoundException(
                    "The recorded electric-guitar samples are missing. " +
                    "Rebuild or reinstall Tab Trainer to restore them.");
            }

            double lastNoteEndSeconds = draft.Notes.Count == 0
                ? 0.0
                : draft.Notes.Max(
                    note =>
                        note.StartTimeSeconds +
                        Math.Max(0.08, note.DurationSeconds) +
                        ReleaseDurationSeconds);

            double durationSeconds = Math.Max(
                1.0,
                Math.Max(
                    draft.DurationSeconds,
                    lastNoteEndSeconds) + 0.15);

            int frameCount = checked(
                (int)Math.Ceiling(
                    durationSeconds * SampleRate));

            float[] output = new float[checked(frameCount * ChannelCount)];
            Dictionary<string, float[]> sampleCache =
                new(StringComparer.OrdinalIgnoreCase);

            Dictionary<(int MidiNote, string Layer), int> roundRobinCounters =
                new();

            foreach (IGrouping<double, GuitarTabNoteDraft> noteGroup in
                     draft.Notes
                         .OrderBy(note => note.StartTimeSeconds)
                         .ThenByDescending(note => note.StringNumber)
                         .GroupBy(note => note.StartTimeSeconds))
            {
                cancellationToken.ThrowIfCancellationRequested();

                GuitarTabNoteDraft[] groupNotes = noteGroup
                    .OrderByDescending(note => note.StringNumber)
                    .ToArray();

                bool isChord = groupNotes.Length > 1;

                for (int noteIndex = 0;
                     noteIndex < groupNotes.Length;
                     noteIndex++)
                {
                    GuitarTabNoteDraft note = groupNotes[noteIndex];
                    string velocityLayer = GetVelocityLayer();
                    (int MidiNote, string Layer) roundRobinKey =
                        (note.MidiNote, velocityLayer);

                    roundRobinCounters.TryGetValue(
                        roundRobinKey,
                        out int previousRoundRobin);

                    int roundRobin = previousRoundRobin % 3 + 1;
                    roundRobinCounters[roundRobinKey] = roundRobin;

                    SampleAnchor anchor = GetNearestAnchor(note.MidiNote);
                    string fileName =
                        $"{anchor.FileStem}_{velocityLayer}_rr{roundRobin}.wav";

                    if (!sampleCache.TryGetValue(
                            fileName,
                            out float[]? sourceSamples))
                    {
                        sourceSamples = LoadMonoSample(
                            Path.Combine(
                                sampleDirectory,
                                fileName));

                        sampleCache.Add(
                            fileName,
                            sourceSamples);
                    }

                    double stringDelaySeconds = isChord
                        ? noteIndex * ChordStringDelaySeconds
                        : 0.0;

                    MixNote(
                        output,
                        sourceSamples,
                        anchor.MidiNote,
                        note,
                        stringDelaySeconds,
                        cancellationToken);
                }
            }

            return output;
        }

        private static void MixNote(
            float[] output,
            float[] sourceSamples,
            int sourceMidiNote,
            GuitarTabNoteDraft note,
            double stringDelaySeconds,
            CancellationToken cancellationToken)
        {
            double basePlaybackRatio = Math.Pow(
                2.0,
                (note.MidiNote - sourceMidiNote) / 12.0);

            int outputStartFrame = Math.Max(
                0,
                (int)Math.Round(
                    (note.StartTimeSeconds + stringDelaySeconds) *
                    SampleRate));

            double heldDurationSeconds = Math.Max(
                0.10,
                note.DurationSeconds);

            int heldFrameCount = Math.Max(
                1,
                (int)Math.Round(
                    heldDurationSeconds * SampleRate));

            int releaseFrameCount = Math.Max(
                1,
                (int)Math.Round(
                    ReleaseDurationSeconds * SampleRate));

            int maximumOutputFrames = Math.Min(
                heldFrameCount + releaseFrameCount,
                output.Length / ChannelCount - outputStartFrame);

            double pan = Math.Clamp(
                (3.5 - note.StringNumber) / 2.5 * 0.16,
                -0.16,
                0.16);

            double leftGain = Math.Cos(
                (pan + 1.0) * Math.PI * 0.25);

            double rightGain = Math.Sin(
                (pan + 1.0) * Math.PI * 0.25);

            double noteGain = note.IsLegatoDestination
                ? 0.72
                : 0.92;

            double sourcePosition = note.IsLegatoDestination
                ? 0.040 * SampleRate
                : 0.0;

            int legatoAttackFrames = Math.Max(
                1,
                (int)Math.Round(0.012 * SampleRate));

            for (int outputFrame = 0;
                 outputFrame < maximumOutputFrames;
                 outputFrame++)
            {
                if (outputFrame % 8192 == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                int sourceFrame = (int)sourcePosition;

                if (sourceFrame >= sourceSamples.Length - 1)
                {
                    break;
                }

                double fraction = sourcePosition - sourceFrame;
                double sample =
                    sourceSamples[sourceFrame] * (1.0 - fraction) +
                    sourceSamples[sourceFrame + 1] * fraction;

                double envelope = 1.0;

                if (note.IsLegatoDestination &&
                    outputFrame < legatoAttackFrames)
                {
                    envelope *=
                        outputFrame /
                        (double)legatoAttackFrames;
                }

                if (outputFrame >= heldFrameCount)
                {
                    double releasePhase =
                        (outputFrame - heldFrameCount) /
                        (double)releaseFrameCount;

                    envelope = Math.Cos(
                        Math.Clamp(releasePhase, 0.0, 1.0) *
                        Math.PI * 0.5);
                }

                sample *= envelope * noteGain;

                int destinationFrame = outputStartFrame + outputFrame;
                int destinationSample = destinationFrame * ChannelCount;

                output[destinationSample] +=
                    (float)(sample * leftGain);

                output[destinationSample + 1] +=
                    (float)(sample * rightGain);

                double bendProgress = note.IsBend
                    ? Math.Clamp(
                        outputFrame /
                        Math.Max(1.0, heldFrameCount * 0.65),
                        0.0,
                        1.0)
                    : 0.0;

                double smoothedBendProgress =
                    bendProgress * bendProgress *
                    (3.0 - 2.0 * bendProgress);

                double bendRatio = Math.Pow(
                    2.0,
                    note.BendSemitones *
                    smoothedBendProgress /
                    12.0);

                sourcePosition +=
                    basePlaybackRatio * bendRatio;
            }
        }

        private static float[] LoadMonoSample(
            string filePath)
        {
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    "A recorded electric-guitar sample is missing.",
                    filePath);
            }

            using WaveFileReader reader = new(filePath);

            if (reader.WaveFormat.SampleRate != SampleRate ||
                reader.WaveFormat.Channels != 1)
            {
                throw new InvalidDataException(
                    $"Unexpected guitar sample format: {reader.WaveFormat}");
            }

            ISampleProvider sampleProvider =
                reader.ToSampleProvider();

            int estimatedSampleCount = checked(
                (int)(reader.Length / reader.WaveFormat.BlockAlign));

            float[] samples = new float[estimatedSampleCount];
            int writeOffset = 0;

            while (writeOffset < samples.Length)
            {
                int read = sampleProvider.Read(
                    samples,
                    writeOffset,
                    samples.Length - writeOffset);

                if (read == 0)
                {
                    break;
                }

                writeOffset += read;
            }

            if (writeOffset == samples.Length)
            {
                return samples;
            }

            Array.Resize(
                ref samples,
                writeOffset);

            return samples;
        }

        private static SampleAnchor GetNearestAnchor(
            int midiNote)
        {
            SampleAnchor nearest = Anchors[0];
            int nearestDistance = Math.Abs(
                midiNote - nearest.MidiNote);

            foreach (SampleAnchor candidate in Anchors)
            {
                int distance = Math.Abs(
                    midiNote - candidate.MidiNote);

                if (distance < nearestDistance)
                {
                    nearest = candidate;
                    nearestDistance = distance;
                }
            }

            return nearest;
        }

        private static string GetVelocityLayer()
        {
            // Transcription confidence measures how certain the pitch detector
            // is; it is not musical velocity. Mapping it to sample layers made
            // decoded songs jump randomly between soft and hard pick attacks.
            // Until the extractor estimates real note velocity, use the most
            // natural general-purpose layer consistently.
            return "mf";
        }

        private readonly record struct SampleAnchor(
            int MidiNote,
            string FileStem);
    }
}
