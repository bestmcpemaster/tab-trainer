namespace tab_trainer.Models
{
    public sealed class DetectedNote
    {
        /// <summary>
        /// Frequency in Hz.
        /// </summary>
        public double Frequency { get; init; }

        /// <summary>
        /// MIDI note number.
        /// Example: 40 = E2.
        /// </summary>
        public int MidiNote { get; init; }

        /// <summary>
        /// Display name.
        /// Example: E2.
        /// </summary>
        public string NoteName { get; init; } = string.Empty;

        /// <summary>
        /// Difference from perfect tuning.
        /// Negative = flat.
        /// Positive = sharp.
        /// </summary>
        public double CentsOff { get; init; }

        /// <summary>
        /// Detection confidence.
        /// 0.0 - 1.0
        /// </summary>
        public double Confidence { get; init; }

        /// <summary>
        /// Relative signal level.
        /// 0 - 100.
        /// </summary>
        public double Volume { get; init; }
    }
}
