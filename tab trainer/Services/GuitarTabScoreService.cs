using AlphaTab;
using AlphaTab.Exporter;
using AlphaTab.Importer;
using AlphaTab.Model;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using tab_trainer.Models;

namespace tab_trainer.Services
{
    /// <summary>
    /// Converts one editable extraction draft into both Tab Trainer's Song
    /// model and AlphaTab's score model, then exports Guitar Pro 7+ .gp data.
    /// </summary>
    public sealed class GuitarTabScoreService
    {
        private const int SixteenthNotesPerMeasure = 16;

        public Song BuildSong(
            GuitarTabDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);

            Song song = new()
            {
                Title = draft.Title,
                Artist = "Tab Trainer extraction",
                Tempo = Math.Clamp(draft.Tempo, 30, 300),
                TimeSignatureNumerator = 4,
                TimeSignatureDenominator = 4
            };

            SongTrack track = new()
            {
                Name = "Extracted Guitar",
                Instrument = "Electric Guitar"
            };

            song.Tracks.Add(track);

            double measureDurationSeconds =
                4.0 * 60.0 / song.Tempo;

            foreach (IGrouping<double, GuitarTabNoteDraft> beatGroup in
                     draft.Notes
                         .OrderBy(note => note.StartTimeSeconds)
                         .ThenBy(note => note.StringNumber)
                         .GroupBy(note => note.StartTimeSeconds))
            {
                double startTimeSeconds = beatGroup.Key;
                int measureIndex = Math.Max(
                    0,
                    (int)Math.Floor(
                        startTimeSeconds /
                        measureDurationSeconds));

                while (track.Measures.Count <= measureIndex)
                {
                    track.Measures.Add(
                        new SongMeasure
                        {
                            Number = track.Measures.Count + 1,
                            TimeSignatureNumerator = 4,
                            TimeSignatureDenominator = 4
                        });
                }

                SongBeat beat = new()
                {
                    StartTimeSeconds = startTimeSeconds,
                    DurationSeconds = beatGroup.Max(
                        note => note.DurationSeconds)
                };

                foreach (GuitarTabNoteDraft draftNote in beatGroup)
                {
                    beat.Notes.Add(
                        new SongNote
                        {
                            StringNumber = draftNote.StringNumber,
                            Fret = draftNote.Fret,
                            MidiNote = draftNote.MidiNote,
                            Velocity = GetVelocity(draftNote.Confidence),
                            StartTimeSeconds = draftNote.StartTimeSeconds,
                            DurationSeconds = draftNote.DurationSeconds,
                            IsHammerOn = draftNote.IsHammerOn,
                            IsPullOff = draftNote.IsPullOff,
                            IsBend = draftNote.IsBend,
                            BendSemitones = draftNote.BendSemitones
                        });
                }

                track.Measures[measureIndex].Beats.Add(beat);
            }

            return song;
        }

        public Score BuildAlphaTabScore(
            GuitarTabDraft draft)
        {
            string alphaTex = BuildAlphaTex(draft);

            return ScoreLoader.LoadAlphaTex(
                alphaTex,
                new Settings());
        }

        public string BuildAlphaTex(
            GuitarTabDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);

            int tempo = Math.Clamp(draft.Tempo, 30, 300);
            double slotDurationSeconds = 60.0 / tempo / 4.0;

            int lastOccupiedSlot = draft.Notes.Count > 0
                ? draft.Notes.Max(
                    note =>
                        Math.Max(
                            0,
                            (int)Math.Ceiling(
                                (note.StartTimeSeconds +
                                 note.DurationSeconds) /
                                slotDurationSeconds)))
                : 0;

            int slotCount = Math.Max(
                SixteenthNotesPerMeasure,
                RoundUpToMeasure(lastOccupiedSlot));

            Dictionary<int, List<GuitarTabNoteDraft>> notesByStartSlot =
                draft.Notes
                    .GroupBy(
                        note => Math.Max(
                            0,
                            (int)Math.Round(
                                note.StartTimeSeconds /
                                slotDurationSeconds)))
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .OrderBy(note => note.StringNumber)
                            .ToList());

            Dictionary<int, ActiveExportNote> activeByString = new();
            StringBuilder builder = new();

            builder.Append("\\title \"");
            builder.Append(EscapeAlphaTexString(draft.Title));
            builder.AppendLine("\"");
            builder.AppendLine("\\artist \"Tab Trainer extraction\"");
            builder.Append("\\tempo ");
            builder.AppendLine(tempo.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("\\track \"Extracted Guitar\" \"Gtr\"");
            builder.AppendLine("\\instrument \"Electric Guitar Clean\"");
            builder.AppendLine("\\staff {score tabs}");
            builder.AppendLine("\\tuning (E4 B3 G3 D3 A2 E2)");
            builder.AppendLine(".");
            builder.AppendLine("\\ts (4 4)");
            builder.AppendLine(":16");

            for (int slot = 0; slot < slotCount; slot++)
            {
                if (notesByStartSlot.TryGetValue(
                        slot,
                        out List<GuitarTabNoteDraft>? startingNotes))
                {
                    foreach (GuitarTabNoteDraft note in startingNotes)
                    {
                        int endSlot = Math.Max(
                            slot + 1,
                            slot +
                            (int)Math.Round(
                                note.DurationSeconds /
                                slotDurationSeconds));

                        activeByString[note.StringNumber] =
                            new ActiveExportNote(
                                note,
                                slot,
                                endSlot);
                    }
                }

                List<string> tokens = new();

                foreach (int stringNumber in activeByString.Keys
                             .OrderBy(number => number)
                             .ToArray())
                {
                    ActiveExportNote activeNote =
                        activeByString[stringNumber];

                    if (slot >= activeNote.EndSlot)
                    {
                        activeByString.Remove(stringNumber);
                        continue;
                    }

                    tokens.Add(
                        slot == activeNote.StartSlot
                            ? BuildAlphaTexNoteToken(activeNote.Note)
                            : $"-.{activeNote.Note.StringNumber}");
                }

                if (tokens.Count == 0)
                {
                    builder.Append("r");
                }
                else if (tokens.Count == 1)
                {
                    builder.Append(tokens[0]);
                }
                else
                {
                    builder.Append('(');
                    builder.AppendJoin(' ', tokens);
                    builder.Append(')');
                }

                builder.Append(' ');

                if ((slot + 1) % SixteenthNotesPerMeasure == 0)
                {
                    builder.AppendLine("|");
                }
            }

            return builder.ToString();
        }

        public void ExportGuitarPro(
            GuitarTabDraft draft,
            string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException(
                    "An export file path is required.",
                    nameof(filePath));
            }

            Score score = BuildAlphaTabScore(draft);
            Gp7Exporter exporter = new();

            AlphaTab.Core.EcmaScript.Uint8Array exportedData =
                exporter.Export(
                    score,
                    new Settings());

            byte[] fileBytes =
                Enumerable.ToArray<byte>(exportedData);

            File.WriteAllBytes(
                filePath,
                fileBytes);
        }

        private static int GetVelocity(
            double confidence)
        {
            return (int)Math.Round(
                70.0 +
                Math.Clamp(confidence, 0.0, 1.0) * 45.0);
        }

        private static string BuildAlphaTexNoteToken(
            GuitarTabNoteDraft note)
        {
            string token =
                $"{note.Fret.ToString(CultureInfo.InvariantCulture)}." +
                note.StringNumber.ToString(CultureInfo.InvariantCulture);

            List<string> effects = new();

            if (note.IsHammerOn || note.IsPullOff)
            {
                effects.Add("h");
            }

            if (note.IsBend && note.BendSemitones > 0.0)
            {
                string quarterTones =
                    (note.BendSemitones * 2.0)
                    .ToString("0.#", CultureInfo.InvariantCulture);

                effects.Add($"b (0 {quarterTones})");
            }

            return effects.Count == 0
                ? token
                : $"{token} {{{string.Join(' ', effects)}}}";
        }

        private static int RoundUpToMeasure(
            int slotCount)
        {
            return (int)Math.Ceiling(
                       slotCount /
                       (double)SixteenthNotesPerMeasure) *
                   SixteenthNotesPerMeasure;
        }

        private static string EscapeAlphaTexString(
            string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal)
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);
        }

        private sealed record ActiveExportNote(
            GuitarTabNoteDraft Note,
            int StartSlot,
            int EndSlot);
    }
}
