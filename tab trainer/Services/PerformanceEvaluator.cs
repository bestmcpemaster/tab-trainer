using System;
using System.Collections.Generic;
using tab_trainer.Models;
using tab_trainer.Playback;
using tab_trainer.Services.Pitch;

namespace tab_trainer.Services
{
    /// <summary>
    /// Judges isolated expected guitar notes against stable detected pitches.
    /// Simultaneous notes remain unevaluated because the current detector is
    /// monophonic.
    /// </summary>
    public sealed class PerformanceEvaluator
    {
        private const double SimultaneousNoteToleranceSeconds =
            0.001;

        private int _nextReachedNoteIndex;
        private int? _consumedDetectedMidiNote;

        public double TimingToleranceSeconds { get; set; } =
            0.20;

        public void Reset(
            PlaybackTimeline timeline)
        {
            ArgumentNullException.ThrowIfNull(
                timeline);

            foreach (SongNote note in timeline.Notes)
            {
                note.EvaluationState =
                    NoteEvaluationState.Upcoming;
            }

            _nextReachedNoteIndex = 0;
            _consumedDetectedMidiNote = null;
        }

        public void ObserveNoDetection()
        {
            _consumedDetectedMidiNote = null;
        }

        public void EvaluateDetection(
            PlaybackTimeline timeline,
            DetectedNote detectedNote,
            double songTimeSeconds)
        {
            ArgumentNullException.ThrowIfNull(
                timeline);
            ArgumentNullException.ThrowIfNull(
                detectedNote);

            if (_consumedDetectedMidiNote ==
                detectedNote.MidiNote)
            {
                return;
            }

            SongNote? expectedNote =
                FindClosestIsolatedNote(
                    timeline.Notes,
                    songTimeSeconds);

            if (expectedNote is null)
            {
                return;
            }

            _consumedDetectedMidiNote =
                detectedNote.MidiNote;

            int semitoneDifference =
                Math.Abs(
                    PitchMath.SemitoneDifference(
                        expectedNote.MidiNote,
                        detectedNote.MidiNote));

            NoteEvaluationState evaluationState =
                semitoneDifference switch
                {
                    0 => NoteEvaluationState.Correct,
                    1 => NoteEvaluationState.Almost,
                    _ => NoteEvaluationState.Wrong
                };

            if (GetQuality(evaluationState) >
                GetQuality(expectedNote.EvaluationState))
            {
                expectedNote.EvaluationState =
                    evaluationState;
            }
        }

        public void MarkReachedNotes(
            PlaybackTimeline timeline,
            double songTimeSeconds)
        {
            ArgumentNullException.ThrowIfNull(
                timeline);

            IReadOnlyList<SongNote> notes =
                timeline.Notes;

            while (_nextReachedNoteIndex <
                   notes.Count)
            {
                int groupStartIndex =
                    _nextReachedNoteIndex;

                double groupStartTime =
                    notes[groupStartIndex]
                        .StartTimeSeconds;

                if (groupStartTime >
                    songTimeSeconds)
                {
                    return;
                }

                int groupEndIndex =
                    FindSimultaneousGroupEnd(
                        notes,
                        groupStartIndex);

                bool isIsolatedNote =
                    groupEndIndex -
                    groupStartIndex == 1;

                if (isIsolatedNote)
                {
                    SongNote note =
                        notes[groupStartIndex];

                    if (note.EvaluationState ==
                        NoteEvaluationState.Upcoming)
                    {
                        note.EvaluationState =
                            NoteEvaluationState.Wrong;
                    }
                }

                _nextReachedNoteIndex =
                    groupEndIndex;
            }
        }

        private SongNote? FindClosestIsolatedNote(
            IReadOnlyList<SongNote> notes,
            double songTimeSeconds)
        {
            double timingTolerance =
                Math.Max(
                    0.0,
                    TimingToleranceSeconds);

            SongNote? closestNote = null;
            double closestDistance =
                double.MaxValue;

            for (int noteIndex = 0;
                 noteIndex < notes.Count;
                 noteIndex++)
            {
                SongNote note =
                    notes[noteIndex];

                double distance =
                    Math.Abs(
                        note.StartTimeSeconds -
                        songTimeSeconds);

                if (distance > timingTolerance)
                {
                    if (note.StartTimeSeconds >
                        songTimeSeconds)
                    {
                        break;
                    }

                    continue;
                }

                if (note.EvaluationState ==
                    NoteEvaluationState.Correct ||
                    !IsIsolatedNote(
                        notes,
                        noteIndex))
                {
                    continue;
                }

                if (distance < closestDistance)
                {
                    closestNote = note;
                    closestDistance = distance;
                }
            }

            return closestNote;
        }

        private static bool IsIsolatedNote(
            IReadOnlyList<SongNote> notes,
            int noteIndex)
        {
            double startTime =
                notes[noteIndex]
                    .StartTimeSeconds;

            bool hasPreviousSimultaneousNote =
                noteIndex > 0 &&
                Math.Abs(
                    notes[noteIndex - 1]
                        .StartTimeSeconds -
                    startTime) <=
                SimultaneousNoteToleranceSeconds;

            bool hasNextSimultaneousNote =
                noteIndex + 1 < notes.Count &&
                Math.Abs(
                    notes[noteIndex + 1]
                        .StartTimeSeconds -
                    startTime) <=
                SimultaneousNoteToleranceSeconds;

            return !hasPreviousSimultaneousNote &&
                   !hasNextSimultaneousNote;
        }

        private static int FindSimultaneousGroupEnd(
            IReadOnlyList<SongNote> notes,
            int groupStartIndex)
        {
            double groupStartTime =
                notes[groupStartIndex]
                    .StartTimeSeconds;

            int groupEndIndex =
                groupStartIndex + 1;

            while (groupEndIndex < notes.Count &&
                   Math.Abs(
                       notes[groupEndIndex]
                           .StartTimeSeconds -
                       groupStartTime) <=
                   SimultaneousNoteToleranceSeconds)
            {
                groupEndIndex++;
            }

            return groupEndIndex;
        }

        private static int GetQuality(
            NoteEvaluationState evaluationState)
        {
            return evaluationState switch
            {
                NoteEvaluationState.Correct => 3,
                NoteEvaluationState.Almost => 2,
                NoteEvaluationState.Wrong => 1,
                _ => 0
            };
        }
    }
}
