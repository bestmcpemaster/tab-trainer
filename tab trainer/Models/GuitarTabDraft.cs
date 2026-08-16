using System.Collections.ObjectModel;

namespace tab_trainer.Models
{
    /// <summary>
    /// Editable output of the local guitar-transcription stage.
    /// </summary>
    public sealed class GuitarTabDraft
    {
        public string Title { get; set; } = "Untitled extraction";

        public string SourceFilePath { get; set; } = string.Empty;

        public int Tempo { get; set; } = 120;

        public double DurationSeconds { get; set; }

        public double AverageConfidence { get; set; }

        public double AverageTimingConfidence { get; set; }

        public double TempoConfidence { get; set; }

        public string AnalysisDescription { get; set; } =
            "Local guitar analysis";

        public string RhythmDescription { get; set; } =
            "Adaptive rhythm";

        public string AnalysisWarning { get; set; } = string.Empty;

        public bool UsedModelBackedAnalysis { get; set; }

        public bool IsVerified { get; set; }

        public double WholeSongConfidence { get; set; }

        public double SilenceConfidence { get; set; }

        public string VerificationSummary { get; set; } =
            "Not verified";

        internal byte[]? VerificationSourceWaveData { get; set; }

        internal double SourceTimeOffsetSeconds { get; set; }

        internal string VerificationSourceDescription { get; set; } =
            "Original audio";

        public ObservableCollection<GuitarTabNoteDraft> Notes { get; } =
            new();
    }
}
