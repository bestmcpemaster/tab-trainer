using System;

namespace tab_trainer.Services.Pitch
{
    /// <summary>
    /// Mathematical helpers for musical pitch.
    /// </summary>
    public static class PitchMath
    {
        /// <summary>
        /// MIDI note number for A4.
        /// </summary>
        public const int A4Midi = 69;

        /// <summary>
        /// Frequency of A4.
        /// </summary>
        public const double A4Frequency = 440.0;

        /// <summary>
        /// Converts a MIDI note number to its equal-tempered frequency.
        /// </summary>
        public static double MidiToFrequency(int midi)
        {
            return A4Frequency *
                   Math.Pow(
                       2.0,
                       (midi - A4Midi) / 12.0);
        }

        /// <summary>
        /// Converts a frequency to the nearest MIDI note.
        /// </summary>
        public static int FrequencyToMidi(double frequency)
        {
            if (frequency <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(frequency));
            }

            return (int)Math.Round(
                A4Midi +
                (12.0 *
                 Math.Log2(
                     frequency / A4Frequency)));
        }

        /// <summary>
        /// Calculates the cents difference between
        /// two frequencies.
        /// Positive = sharp.
        /// Negative = flat.
        /// </summary>
        public static double FrequencyToCents(
            double detectedFrequency,
            double referenceFrequency)
        {
            if (detectedFrequency <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(detectedFrequency));
            }

            if (referenceFrequency <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(referenceFrequency));
            }

            return
                1200.0 *
                Math.Log2(
                    detectedFrequency /
                    referenceFrequency);
        }

        /// <summary>
        /// Returns the equal-tempered frequency
        /// nearest to the supplied frequency.
        /// </summary>
        public static double NearestFrequency(
            double frequency)
        {
            return MidiToFrequency(
                FrequencyToMidi(
                    frequency));
        }

        /// <summary>
        /// Returns the semitone difference between
        /// two MIDI notes.
        /// </summary>
        public static int SemitoneDifference(
            int expectedMidi,
            int detectedMidi)
        {
            return detectedMidi -
                   expectedMidi;
        }
    }
}