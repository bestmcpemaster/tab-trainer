namespace tab_trainer.Models
{
    /// <summary>
    /// Represents one fretted or open-string guitar note.
    /// </summary>
    public sealed class SongNote
    {
        /// <summary>
        /// Guitar string number, where 1 is the highest-pitched string.
        /// </summary>
        public int StringNumber { get; set; }

        public int Fret { get; set; }

        public int MidiNote { get; set; }

        public int Velocity { get; set; } = 100;

        /// <summary>
        /// Absolute start time measured from the beginning of the song.
        /// </summary>
        public double StartTimeSeconds { get; set; }

        public double DurationSeconds { get; set; }

        public bool IsTie { get; set; }

        public bool IsHammerOn { get; set; }

        public bool IsPullOff { get; set; }

        public bool IsSlide { get; set; }

        public double SlideSemitones { get; set; }

        public bool IsBend { get; set; }

        public double BendSemitones { get; set; }

        public bool IsPalmMuted { get; set; }

        public bool IsHarmonic { get; set; }

        public bool HasVibrato { get; set; }

        public NoteEvaluationState EvaluationState
        {
            get;
            set;
        } = NoteEvaluationState.Upcoming;
    }
}
