using System;
using System.Collections.Generic;
using System.Linq;
using tab_trainer.Models;
using tab_trainer.Playback;
using tab_trainer.Services.Pitch;

namespace tab_trainer.Services
{
    /// <summary>
    /// Judges each expected pitch in a simultaneous guitar-note group against
    /// the stabilized pitches detected from the player's current gesture.
    /// </summary>
    public sealed class PerformanceEvaluator
    {
        private const double SimultaneousNoteToleranceSeconds =
            0.001;

        private int _nextReachedNoteIndex;
        private string? _completedGestureSignature;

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
            _completedGestureSignature = null;
        }

        public void ObserveNoDetection()
        {
            _completedGestureSignature = null;
        }

        public void EvaluateDetection(
            PlaybackTimeline timeline,
            DetectedNote detectedNote,
            double songTimeSeconds)
        {
            ArgumentNullException.ThrowIfNull(
                detectedNote);

            EvaluateDetection(
                timeline,
                new[] { detectedNote },
                songTimeSeconds);
        }

        public void EvaluateDetection(
            PlaybackTimeline timeline,
            IReadOnlyList<DetectedNote> detectedNotes,
            double songTimeSeconds)
        {
            ArgumentNullException.ThrowIfNull(
                timeline);
            ArgumentNullException.ThrowIfNull(
                detectedNotes);

            if (detectedNotes.Count == 0)
            {
                ObserveNoDetection();
                return;
            }

            ExpectedNoteGroup? expectedGroup =
                FindClosestIncompleteGroup(
                    timeline.Notes,
                    songTimeSeconds);

            if (expectedGroup is null)
            {
                return;
            }

            string expectedSignature =
                CreateExpectedSignature(
                    timeline.Notes,
                    expectedGroup.Value);

            if (string.Equals(
                    _completedGestureSignature,
                    expectedSignature,
                    StringComparison.Ordinal))
            {
                return;
            }

            EvaluateGroup(
                timeline.Notes,
                expectedGroup.Value,
                detectedNotes);

            if (IsGroupCorrect(
                    timeline.Notes,
                    expectedGroup.Value))
            {
                _completedGestureSignature =
                    expectedSignature;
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

                for (int noteIndex = groupStartIndex;
                     noteIndex < groupEndIndex;
                     noteIndex++)
                {
                    SongNote note =
                        notes[noteIndex];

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

        private static void EvaluateGroup(
            IReadOnlyList<SongNote> expectedNotes,
            ExpectedNoteGroup expectedGroup,
            IReadOnlyList<DetectedNote> detectedNotes)
        {
            bool[] usedDetectedNotes =
                new bool[detectedNotes.Count];

            for (int expectedIndex =
                     expectedGroup.StartIndex;
                 expectedIndex <
                     expectedGroup.EndIndex;
                 expectedIndex++)
            {
                SongNote expectedNote =
                    expectedNotes[expectedIndex];

                int exactMatchIndex =
                    FindBestUnusedMatch(
                        detectedNotes,
                        usedDetectedNotes,
                        expectedNote.MidiNote,
                        maximumSemitoneDifference: 0);

                if (exactMatchIndex >= 0)
                {
                    usedDetectedNotes[exactMatchIndex] =
                        true;

                    ImproveEvaluation(
                        expectedNote,
                        NoteEvaluationState.Correct);
                }
            }

            for (int expectedIndex =
                     expectedGroup.StartIndex;
                 expectedIndex <
                     expectedGroup.EndIndex;
                 expectedIndex++)
            {
                SongNote expectedNote =
                    expectedNotes[expectedIndex];

                if (expectedNote.EvaluationState ==
                    NoteEvaluationState.Correct)
                {
                    continue;
                }

                int almostMatchIndex =
                    FindBestUnusedMatch(
                        detectedNotes,
                        usedDetectedNotes,
                        expectedNote.MidiNote,
                        maximumSemitoneDifference: 1);

                if (almostMatchIndex >= 0)
                {
                    usedDetectedNotes[almostMatchIndex] =
                        true;

                    ImproveEvaluation(
                        expectedNote,
                        NoteEvaluationState.Almost);
                    continue;
                }

                ImproveEvaluation(
                    expectedNote,
                    NoteEvaluationState.Wrong);
            }
        }

        private static int FindBestUnusedMatch(
            IReadOnlyList<DetectedNote> detectedNotes,
            IReadOnlyList<bool> usedDetectedNotes,
            int expectedMidiNote,
            int maximumSemitoneDifference)
        {
            int bestMatchIndex = -1;
            int bestDifference =
                int.MaxValue;
            double bestConfidence =
                double.MinValue;

            for (int detectedIndex = 0;
                 detectedIndex < detectedNotes.Count;
                 detectedIndex++)
            {
                if (usedDetectedNotes[detectedIndex])
                {
                    continue;
                }

                DetectedNote detectedNote =
                    detectedNotes[detectedIndex];

                int difference =
                    Math.Abs(
                        PitchMath.SemitoneDifference(
                            expectedMidiNote,
                            detectedNote.MidiNote));

                if (difference >
                    maximumSemitoneDifference)
                {
                    continue;
                }

                if (difference < bestDifference ||
                    (difference == bestDifference &&
                     detectedNote.Confidence >
                     bestConfidence))
                {
                    bestMatchIndex =
                        detectedIndex;
                    bestDifference =
                        difference;
                    bestConfidence =
                        detectedNote.Confidence;
                }
            }

            return bestMatchIndex;
        }

        private ExpectedNoteGroup?
            FindClosestIncompleteGroup(
                IReadOnlyList<SongNote> notes,
                double songTimeSeconds)
        {
            double timingTolerance =
                Math.Max(
                    0.0,
                    TimingToleranceSeconds);

            ExpectedNoteGroup? closestGroup =
                null;

            double closestDistance =
                double.MaxValue;

            int groupStartIndex = 0;

            while (groupStartIndex < notes.Count)
            {
                int groupEndIndex =
                    FindSimultaneousGroupEnd(
                        notes,
                        groupStartIndex);

                double groupStartTime =
                    notes[groupStartIndex]
                        .StartTimeSeconds;

                double distance =
                    Math.Abs(
                        groupStartTime -
                        songTimeSeconds);

                if (distance > timingTolerance &&
                    groupStartTime > songTimeSeconds)
                {
                    break;
                }

                ExpectedNoteGroup group =
                    new(
                        groupStartIndex,
                        groupEndIndex);

                if (distance <= timingTolerance &&
                    !IsGroupCorrect(
                        notes,
                        group) &&
                    distance < closestDistance)
                {
                    closestGroup = group;
                    closestDistance = distance;
                }

                groupStartIndex =
                    groupEndIndex;
            }

            return closestGroup;
        }

        private static bool IsGroupCorrect(
            IReadOnlyList<SongNote> notes,
            ExpectedNoteGroup group)
        {
            for (int noteIndex = group.StartIndex;
                 noteIndex < group.EndIndex;
                 noteIndex++)
            {
                if (notes[noteIndex].EvaluationState !=
                    NoteEvaluationState.Correct)
                {
                    return false;
                }
            }

            return true;
        }

        private static string CreateExpectedSignature(
            IReadOnlyList<SongNote> notes,
            ExpectedNoteGroup group)
        {
            return string.Join(
                ",",
                notes
                    .Skip(
                        group.StartIndex)
                    .Take(
                        group.EndIndex -
                        group.StartIndex)
                    .Select(
                        note => note.MidiNote)
                    .OrderBy(
                        midiNote => midiNote));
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

        private static void ImproveEvaluation(
            SongNote note,
            NoteEvaluationState evaluationState)
        {
            if (GetQuality(evaluationState) >
                GetQuality(note.EvaluationState))
            {
                note.EvaluationState =
                    evaluationState;
            }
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

        private readonly record struct ExpectedNoteGroup(
            int StartIndex,
            int EndIndex);
    }
}
