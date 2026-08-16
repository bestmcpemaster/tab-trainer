namespace tab_trainer.Models
{
    /// <summary>
    /// Describes one exact, live progress event from the transcription
    /// pipeline, including the external worker that is doing the work.
    /// </summary>
    public sealed record GuitarTranscriptionProgress(
        double Fraction,
        string Stage,
        string Detail,
        int? CompletedUnits = null,
        int? TotalUnits = null,
        int? ProcessId = null,
        double CpuTimeSeconds = 0.0,
        long WorkingSetBytes = 0,
        double WorkerElapsedSeconds = 0.0);
}
