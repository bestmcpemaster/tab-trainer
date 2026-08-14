using System;
using System.Collections.Generic;
using tab_trainer.Models;

namespace tab_trainer.Playback
{
    /// <summary>
    /// Owns Practice Mode's wait-for-the-correct-note policy.
    /// Simultaneous notes are skipped while detection is monophonic.
    /// </summary>
    public sealed class PracticeModeController
    {
        private const double SimultaneousNoteToleranceSeconds =
            0.001;

        private int _nextNoteIndex;
        private int _waitingGroupEndIndex;
        private double _activationSongTimeSeconds;

        public bool IsEnabled { get; private set; }

        public SongNote? WaitingNote { get; private set; }

        public void Enable(
            double activationSongTimeSeconds)
        {
            IsEnabled = true;

            Reset(
                activationSongTimeSeconds);
        }

        public void Disable()
        {
            IsEnabled = false;
            WaitingNote = null;
            _waitingGroupEndIndex = 0;
        }

        public void Reset(
            double activationSongTimeSeconds)
        {
            _nextNoteIndex = 0;
            _waitingGroupEndIndex = 0;
            _activationSongTimeSeconds =
                activationSongTimeSeconds;
            WaitingNote = null;
        }

        public bool ShouldWait(
            PlaybackTimeline timeline,
            double songTimeSeconds)
        {
            ArgumentNullException.ThrowIfNull(
                timeline);

            if (!IsEnabled)
            {
                return false;
            }

            if (WaitingNote is not null)
            {
                return WaitingNote.EvaluationState !=
                       NoteEvaluationState.Correct;
            }

            IReadOnlyList<SongNote> notes =
                timeline.Notes;

            while (_nextNoteIndex < notes.Count)
            {
                int groupStartIndex =
                    _nextNoteIndex;

                double groupStartTime =
                    notes[groupStartIndex]
                        .StartTimeSeconds;

                int groupEndIndex =
                    FindSimultaneousGroupEnd(
                        notes,
                        groupStartIndex);

                if (groupStartTime <
                    _activationSongTimeSeconds -
                    SimultaneousNoteToleranceSeconds)
                {
                    _nextNoteIndex = groupEndIndex;
                    continue;
                }

                if (groupStartTime > songTimeSeconds)
                {
                    return false;
                }

                bool isIsolatedNote =
                    groupEndIndex -
                    groupStartIndex == 1;

                if (!isIsolatedNote)
                {
                    _nextNoteIndex = groupEndIndex;
                    continue;
                }

                SongNote note =
                    notes[groupStartIndex];

                if (note.EvaluationState ==
                    NoteEvaluationState.Correct)
                {
                    _nextNoteIndex = groupEndIndex;
                    continue;
                }

                WaitingNote = note;
                _waitingGroupEndIndex =
                    groupEndIndex;

                return true;
            }

            return false;
        }

        public bool TryCompleteWaitingNote()
        {
            if (WaitingNote?.EvaluationState !=
                NoteEvaluationState.Correct)
            {
                return false;
            }

            WaitingNote = null;
            _nextNoteIndex =
                _waitingGroupEndIndex;
            _waitingGroupEndIndex = 0;

            return true;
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
    }
}
