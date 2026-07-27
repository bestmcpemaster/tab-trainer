namespace tab_trainer.Services.Pitch
{
    /// <summary>
    /// Represents a musical note.
    /// </summary>
    public sealed class MusicalNote
    {
        public MusicalNote(
            int midiNumber,
            string name,
            int octave,
            double frequency)
        {
            MidiNumber = midiNumber;
            Name = name;
            Octave = octave;
            Frequency = frequency;
        }

        /// <summary>
        /// MIDI note number.
        /// Example:
        /// 40 = E2
        /// 69 = A4
        /// </summary>
        public int MidiNumber { get; }

        /// <summary>
        /// Note name without octave.
        /// Example:
        /// E
        /// F#
        /// Bb
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Musical octave.
        /// </summary>
        public int Octave { get; }

        /// <summary>
        /// Equal-tempered frequency.
        /// </summary>
        public double Frequency { get; }

        /// <summary>
        /// Example:
        /// E2
        /// F#4
        /// </summary>
        public string DisplayName =>
            $"{Name}{Octave}";

        public override string ToString() =>
            DisplayName;
    }
}