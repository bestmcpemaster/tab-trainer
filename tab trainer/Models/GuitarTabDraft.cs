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

        public ObservableCollection<GuitarTabNoteDraft> Notes { get; } =
            new();
    }
}
