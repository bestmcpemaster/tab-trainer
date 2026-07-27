namespace tab_trainer.Services.Pitch
{
    /// <summary>
    /// Represents the outcome of a pitch detection operation.
    /// </summary>
    public sealed class PitchDetectionResult
    {
        public static readonly PitchDetectionResult NoPitch =
            new(
                false,
                0.0,
                0.0,
                0.0);

        public PitchDetectionResult(
            bool isDetected,
            double frequency,
            double confidence,
            double period)
        {
            IsDetected = isDetected;
            Frequency = frequency;
            Confidence = confidence;
            Period = period;
        }

        /// <summary>
        /// True when a reliable pitch was found.
        /// </summary>
        public bool IsDetected { get; }

        /// <summary>
        /// Detected frequency in Hz.
        /// </summary>
        public double Frequency { get; }

        /// <summary>
        /// Confidence from 0.0 to 1.0.
        /// </summary>
        public double Confidence { get; }

        /// <summary>
        /// Detected period (tau).
        /// Useful for debugging and analysis.
        /// </summary>
        public double Period { get; }
    }
}