using System;
using System.Collections.Generic;
using tab_trainer.Models;

namespace tab_trainer.Playback
{
    /// <summary>
    /// Owns Practice Mode's wait-for-the-correct-note-or-chord policy.
    /// A simultaneous group is complete only when every expected pitch is
    /// correct.
    /// </summary>
    public sealed class PracticeModeController
    {
        private const double SimultaneousNoteToleranceSeconds =
            0.001;

        private int _nextNoteIndex;
        private int _waitingGroupEndIndex;
        private double _activationSongTimeSeconds;
        private IReadOnlyList<SongNote> _waitingNotes =
            Array.Empty<SongNote>();

        public bool IsEnabled { get; private set; }

        public IReadOnlyList<SongNote> WaitingNotes =>
            _waitingNotes;

        public SongNote? WaitingNote
        {
            get
            {
                foreach (SongNote note in
                         _waitingNotes)
                {
                    if (note.EvaluationState !=
                        NoteEvaluationState.Correct)
                    {
                        return note;
                    }
                }

                return _waitingNotes.Count > 0
                    ? _waitingNotes[0]
                    : null;
            }
        }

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
            _waitingNotes =
                Array.Empty<SongNote>();
            _waitingGroupEndIndex = 0;
        }

        public void Reset(
            double activationSongTimeSeconds)
        {
            _nextNoteIndex = 0;
            _waitingGroupEndIndex = 0;
            _activationSongTimeSeconds =
                activationSongTimeSeconds;
            _waitingNotes =
                Array.Empty<SongNote>();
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

            if (_waitingNotes.Count > 0)
            {
                return !AreAllCorrect(
                    _waitingNotes);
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

                List<SongNote> groupNotes =
                    new();

                for (int noteIndex = groupStartIndex;
                     noteIndex < groupEndIndex;
                     noteIndex++)
                {
                    groupNotes.Add(
                        notes[noteIndex]);
                }

                if (AreAllCorrect(
                        groupNotes))
                {
                    _nextNoteIndex = groupEndIndex;
                    continue;
                }

                _waitingNotes = groupNotes;
                _waitingGroupEndIndex =
                    groupEndIndex;

                return true;
            }

            return false;
        }

        public bool TryCompleteWaitingNote()
        {
            if (_waitingNotes.Count == 0 ||
                !AreAllCorrect(
                    _waitingNotes))
            {
                return false;
            }

            _waitingNotes =
                Array.Empty<SongNote>();
            _nextNoteIndex =
                _waitingGroupEndIndex;
            _waitingGroupEndIndex = 0;

            return true;
        }

        private static bool AreAllCorrect(
            IReadOnlyList<SongNote> notes)
        {
            foreach (SongNote note in notes)
            {
                if (note.EvaluationState !=
                    NoteEvaluationState.Correct)
                {
                    return false;
                }
            }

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
