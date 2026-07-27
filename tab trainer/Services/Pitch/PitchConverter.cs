using System;

namespace tab_trainer.Services.Pitch
{
    /// <summary>
    /// Converts between frequencies, MIDI notes,
    /// and MusicalNote objects.
    /// </summary>
    public static class PitchConverter
    {
        private static readonly string[] NoteNames =
        {
            "C",
            "C#",
            "D",
            "D#",
            "E",
            "F",
            "F#",
            "G",
            "G#",
            "A",
            "A#",
            "B"
        };

        public static MusicalNote
            FromMidi(int midiNumber)
        {
            if (midiNumber < 0 ||
                midiNumber > 127)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(midiNumber));
            }

            string name =
                NoteNames[midiNumber % 12];

            int octave =
                (midiNumber / 12) - 1;

            double frequency =
                PitchMath.MidiToFrequency(
                    midiNumber);

            return new MusicalNote(
                midiNumber,
                name,
                octave,
                frequency);
        }

        public static MusicalNote
            FromFrequency(double frequency)
        {
            int midi =
                PitchMath.FrequencyToMidi(
                    frequency);

            return FromMidi(midi);
        }

        public static string
            GetNoteName(int midiNumber)
        {
            return FromMidi(
                midiNumber).DisplayName;
        }
    }
}