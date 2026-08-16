namespace tab_trainer.Models
{
    public enum GuitarAnalysisMode
    {
        FastLocal,
        HighAccuracy
    }

    public enum GuitarRhythmQuantization
    {
        Adaptive,
        PreservePerformance,
        StrictSixteenth
    }

    /// <summary>
    /// User-selected analysis behavior for six-string guitar transcription.
    /// </summary>
    public sealed class GuitarTranscriptionOptions
    {
        public GuitarAnalysisMode AnalysisMode { get; init; } =
            GuitarAnalysisMode.HighAccuracy;

        public GuitarRhythmQuantization Quantization { get; init; } =
            GuitarRhythmQuantization.Adaptive;

        public bool PreferModelBackedAnalysis { get; init; } = true;
    }
}
