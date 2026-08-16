using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Owns local, user-approved transcription correction records and the
    /// objective error measurements derived from those corrections. Audio is
    /// never copied into the feedback store.
    /// </summary>
    internal sealed class GuitarTranscriptionFeedbackService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true
        };

        public GuitarTranscriptionBaseline CaptureBaseline(
            GuitarTabDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);

            return new GuitarTranscriptionBaseline(
                draft.Tempo,
                draft.AnalysisDescription,
                draft.RhythmDescription,
                draft.Notes
                    .OrderBy(note => note.StartTimeSeconds)
                    .ThenBy(note => note.StringNumber)
                    .Select(GuitarFeedbackNote.FromDraft)
                    .ToArray());
        }

        public GuitarTranscriptionFeedbackSummary SaveCorrections(
            GuitarTabDraft correctedDraft,
            GuitarTranscriptionBaseline baseline)
        {
            ArgumentNullException.ThrowIfNull(correctedDraft);
            ArgumentNullException.ThrowIfNull(baseline);

            GuitarFeedbackNote[] correctedNotes = correctedDraft.Notes
                .OrderBy(note => note.StartTimeSeconds)
                .ThenBy(note => note.StringNumber)
                .Select(GuitarFeedbackNote.FromDraft)
                .ToArray();

            GuitarTranscriptionFeedbackSummary summary = Compare(
                baseline.Notes,
                correctedNotes);

            string sourceIdentity = CreateSourceIdentity(
                correctedDraft.SourceFilePath);

            GuitarFeedbackDocument document = new()
            {
                SchemaVersion = 1,
                CreatedUtc = DateTimeOffset.UtcNow,
                SourceIdentity = sourceIdentity,
                SourceFileName = Path.GetFileName(
                    correctedDraft.SourceFilePath),
                OriginalTempo = baseline.Tempo,
                CorrectedTempo = correctedDraft.Tempo,
                AnalysisDescription = baseline.AnalysisDescription,
                RhythmDescription = baseline.RhythmDescription,
                Summary = summary,
                OriginalNotes = baseline.Notes.ToArray(),
                CorrectedNotes = correctedNotes
            };

            string feedbackDirectory = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "TabTrainer",
                "TranscriptionFeedback");

            Directory.CreateDirectory(feedbackDirectory);

            string filePath = Path.Combine(
                feedbackDirectory,
                $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{sourceIdentity[..12]}.json");

            File.WriteAllText(
                filePath,
                JsonSerializer.Serialize(document, JsonOptions),
                Encoding.UTF8);

            return summary with { FilePath = filePath };
        }

        public GuitarTranscriptionCalibrationProfile LoadCalibrationProfile()
        {
            string feedbackDirectory = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "TabTrainer",
                "TranscriptionFeedback");

            if (!Directory.Exists(feedbackDirectory))
            {
                return GuitarTranscriptionCalibrationProfile.Empty;
            }

            List<GuitarFeedbackDocument> documents = new();

            foreach (string filePath in Directory.EnumerateFiles(
                         feedbackDirectory,
                         "*.json"))
            {
                try
                {
                    GuitarFeedbackDocument? document = JsonSerializer
                        .Deserialize<GuitarFeedbackDocument>(
                            File.ReadAllText(filePath),
                            JsonOptions);

                    if (document is not null)
                    {
                        documents.Add(document);
                    }
                }
                catch (JsonException)
                {
                    // A damaged feedback record is ignored independently.
                }
                catch (IOException)
                {
                    // Another process may be writing the newest record.
                }
            }

            if (documents.Count == 0)
            {
                return GuitarTranscriptionCalibrationProfile.Empty;
            }

            int originalCount = documents.Sum(document =>
                document.OriginalNotes.Length);

            int correctedCount = documents.Sum(document =>
                document.CorrectedNotes.Length);

            int removedCount = documents.Sum(document =>
                document.Summary?.RemovedNoteCount ?? 0);

            int addedCount = documents.Sum(document =>
                document.Summary?.AddedNoteCount ?? 0);

            List<double> timingOffsets = new();

            foreach (GuitarFeedbackDocument document in documents)
            {
                foreach (GuitarFeedbackNote original in
                         document.OriginalNotes)
                {
                    GuitarFeedbackNote? corrected = document.CorrectedNotes
                        .Where(candidate =>
                            candidate.MidiNote == original.MidiNote)
                        .OrderBy(candidate => Math.Abs(
                            candidate.StartTimeSeconds -
                            original.StartTimeSeconds))
                        .FirstOrDefault();

                    if (corrected is not null &&
                        Math.Abs(
                            corrected.StartTimeSeconds -
                            original.StartTimeSeconds) <= 0.30)
                    {
                        timingOffsets.Add(
                            corrected.StartTimeSeconds -
                            original.StartTimeSeconds);
                    }
                }
            }

            double[] correctedFrets = documents
                .SelectMany(document => document.CorrectedNotes)
                .Select(note => (double)note.Fret)
                .ToArray();

            return new GuitarTranscriptionCalibrationProfile(
                documents.Count,
                originalCount > 0
                    ? (double)removedCount / originalCount
                    : 0.0,
                correctedCount > 0
                    ? (double)addedCount / correctedCount
                    : 0.0,
                timingOffsets.Count > 0
                    ? Math.Clamp(timingOffsets.Average(), -0.12, 0.12)
                    : 0.0,
                correctedFrets.Length > 0
                    ? correctedFrets.Average()
                    : 0.0);
        }

        private static GuitarTranscriptionFeedbackSummary Compare(
            IReadOnlyList<GuitarFeedbackNote> originalNotes,
            IReadOnlyList<GuitarFeedbackNote> correctedNotes)
        {
            HashSet<int> usedCorrectedIndexes = new();
            List<(GuitarFeedbackNote Original, GuitarFeedbackNote Corrected)>
                pairs = new();

            foreach (GuitarFeedbackNote original in originalNotes)
            {
                int bestIndex = -1;
                double bestCost = double.PositiveInfinity;

                for (int index = 0; index < correctedNotes.Count; index++)
                {
                    if (usedCorrectedIndexes.Contains(index))
                    {
                        continue;
                    }

                    GuitarFeedbackNote corrected = correctedNotes[index];
                    double cost =
                        Math.Abs(
                            corrected.StartTimeSeconds -
                            original.StartTimeSeconds) * 4.0 +
                        Math.Abs(corrected.MidiNote - original.MidiNote) *
                            0.45;

                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestIndex = index;
                    }
                }

                if (bestIndex >= 0 && bestCost <= 4.0)
                {
                    usedCorrectedIndexes.Add(bestIndex);
                    pairs.Add((original, correctedNotes[bestIndex]));
                }
            }

            double timingMeanAbsoluteErrorMilliseconds = pairs.Count > 0
                ? pairs.Average(pair => Math.Abs(
                    pair.Corrected.StartTimeSeconds -
                    pair.Original.StartTimeSeconds)) * 1000.0
                : 0.0;

            int pitchCorrections = pairs.Count(pair =>
                pair.Original.MidiNote != pair.Corrected.MidiNote);

            int fingeringCorrections = pairs.Count(pair =>
                pair.Original.StringNumber != pair.Corrected.StringNumber ||
                pair.Original.Fret != pair.Corrected.Fret);

            int techniqueCorrections = pairs.Count(pair =>
                pair.Original.Technique != pair.Corrected.Technique);

            return new GuitarTranscriptionFeedbackSummary(
                pairs.Count,
                originalNotes.Count - pairs.Count,
                correctedNotes.Count - pairs.Count,
                pitchCorrections,
                fingeringCorrections,
                techniqueCorrections,
                timingMeanAbsoluteErrorMilliseconds,
                string.Empty);
        }

        private static string CreateSourceIdentity(
            string sourceFilePath)
        {
            string normalized = string.IsNullOrWhiteSpace(sourceFilePath)
                ? "unknown-source"
                : Path.GetFullPath(sourceFilePath).ToUpperInvariant();

            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(normalized));

            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private sealed class GuitarFeedbackDocument
        {
            public int SchemaVersion { get; set; }

            public DateTimeOffset CreatedUtc { get; set; }

            public string SourceIdentity { get; set; } = string.Empty;

            public string SourceFileName { get; set; } = string.Empty;

            public int OriginalTempo { get; set; }

            public int CorrectedTempo { get; set; }

            public string AnalysisDescription { get; set; } = string.Empty;

            public string RhythmDescription { get; set; } = string.Empty;

            public GuitarTranscriptionFeedbackSummary? Summary { get; set; }

            public GuitarFeedbackNote[] OriginalNotes { get; set; } =
                Array.Empty<GuitarFeedbackNote>();

            public GuitarFeedbackNote[] CorrectedNotes { get; set; } =
                Array.Empty<GuitarFeedbackNote>();
        }
    }

    internal sealed record GuitarTranscriptionBaseline(
        int Tempo,
        string AnalysisDescription,
        string RhythmDescription,
        IReadOnlyList<GuitarFeedbackNote> Notes);

    internal sealed record GuitarFeedbackNote(
        double StartTimeSeconds,
        double DurationSeconds,
        int MidiNote,
        int StringNumber,
        int Fret,
        string Technique,
        double PitchConfidence,
        double TimingConfidence,
        double DurationConfidence,
        double TechniqueConfidence,
        double FingeringConfidence,
        double VerificationConfidence)
    {
        public static GuitarFeedbackNote FromDraft(
            GuitarTabNoteDraft note)
        {
            return new GuitarFeedbackNote(
                note.StartTimeSeconds,
                note.DurationSeconds,
                note.MidiNote,
                note.StringNumber,
                note.Fret,
                note.TechniqueLabel,
                note.Confidence,
                note.TimingConfidence,
                note.DurationConfidence,
                note.TechniqueConfidence,
                note.FingeringConfidence,
                note.VerificationConfidence);
        }
    }

    internal sealed record GuitarTranscriptionFeedbackSummary(
        int PairedNoteCount,
        int RemovedNoteCount,
        int AddedNoteCount,
        int PitchCorrectionCount,
        int FingeringCorrectionCount,
        int TechniqueCorrectionCount,
        double TimingMeanAbsoluteErrorMilliseconds,
        string FilePath);

    internal sealed record GuitarTranscriptionCalibrationProfile(
        int RecordingCount,
        double FalsePositiveRate,
        double MissedNoteRate,
        double TimingBiasSeconds,
        double PreferredFret)
    {
        public static GuitarTranscriptionCalibrationProfile Empty { get; } =
            new(0, 0.0, 0.0, 0.0, 0.0);
    }
}
